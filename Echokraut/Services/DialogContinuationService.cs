using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Dalamud.Game;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;

namespace Echokraut.Services;

/// <inheritdoc cref="IDialogContinuationService"/>
/// <remarks>
/// Appending is stateless (the index says which boxes end open and how their sentence ends).
/// Stripping is stateful on purpose: the next box only loses its start when the previous box really
/// got it appended. A stateless "strip whenever the previous row was open" would silence that start
/// whenever the previous box could not be matched (macro near its end, too short, ambiguous).
/// </remarks>
public sealed class DialogContinuationService : IDialogContinuationService
{
    private readonly IDialogSheetSource _sheets;
    private readonly IGameObjectService _gameObjects;
    private readonly Configuration _config;
    private readonly ILogService _log;

    private readonly ConcurrentDictionary<ClientLanguage, SentenceContinuationIndex> _indexes = new();
    private readonly ConcurrentDictionary<ClientLanguage, Task> _building = new();
    private readonly object _pendingLock = new();
    private string? _pendingHead;

    public DialogContinuationService(IDialogSheetSource sheets, IGameObjectService gameObjects,
        Configuration config, ILogService log)
    {
        _sheets = sheets ?? throw new ArgumentNullException(nameof(sheets));
        _gameObjects = gameObjects ?? throw new ArgumentNullException(nameof(gameObjects));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public Task Prepare(ClientLanguage language)
    {
        if (_indexes.ContainsKey(language)) return Task.CompletedTask;
        return _building.GetOrAdd(language, lang => Task.Run(() => Build(lang)));
    }

    private void Build(ClientLanguage language)
    {
        var started = DateTime.UtcNow;
        try
        {
            var index = SentenceContinuationIndex.Build(_sheets.ReadDialogueSheets(language));
            _indexes[language] = index;
            _log.Info(nameof(DialogContinuationService),
                $"Sentence continuations ({language}): {index.Count} box(es) end mid-sentence, built in {(DateTime.UtcNow - started).TotalSeconds:0.0} s.", Event);
        }
        catch (Exception ex)
        {
            _indexes[language] = SentenceContinuationIndex.Empty;
            _log.Warning(nameof(DialogContinuationService), $"Dialogue sheets unreadable, sentences are not joined: {ex.Message}", Event);
        }
    }

    public ContinuationResult Apply(string text, TextSource source, ClientLanguage language)
    {
        if (source != TextSource.AddonTalk) return new ContinuationResult(text, null, false);
        try
        {
            return ApplyTalk(text ?? "", language);
        }
        catch (Exception ex)
        {
            _log.Warning(nameof(Apply), $"Sentence continuation failed, box spoken as is: {ex.Message}", Event);
            return new ContinuationResult(text ?? "", null, false);
        }
    }

    public int? JoinableBoxCount(ClientLanguage language) =>
        _indexes.TryGetValue(language, out var index) ? index.Count : null;

    public ContinuationPair? SamplePair(ClientLanguage language) =>
        _indexes.TryGetValue(language, out var index) ? index.Sample : null;

    private ContinuationResult ApplyTalk(string text, ClientLanguage language)
    {
        lock (_pendingLock)
        {
            var pending = _pendingHead;
            _pendingHead = null;
            if (!_config.JoinSplitSentences) return new ContinuationResult(text, null, false);

            var stripped = false;
            if (pending != null && SentenceContinuation.StripHead(text, pending) is { } rest)
            {
                text = rest;
                stripped = true;
            }

            if (!_indexes.TryGetValue(language, out var index))
            {
                _ = Prepare(language);
                return new ContinuationResult(text, null, stripped);
            }
            if (text.Length == 0) return new ContinuationResult(text, null, stripped);

            var playerName = _gameObjects.LocalPlayerName ?? "";
            if (index.HeadFor(PlayerNameTokenizer.Tokenize(text, playerName)) is not { } head)
                return new ContinuationResult(text, null, stripped);

            var spoken = TalkTextHelper.SubstitutePlaceholders(head, playerName, _gameObjects.LocalPlayerIsMale);
            // Name not known yet: a placeholder must never reach the backend.
            if (TalkTextHelper.ContainsPlayerPlaceholder(spoken)) return new ContinuationResult(text, null, stripped);

            _pendingHead = SentenceContinuation.Normalize(spoken);
            return new ContinuationResult(SentenceContinuation.Join(text, spoken), spoken, stripped);
        }
    }

    private static readonly EKEventId Event = new(0, TextSource.None);
}
