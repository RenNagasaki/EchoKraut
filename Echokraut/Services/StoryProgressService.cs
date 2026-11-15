using System;
using System.Linq;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional.GameVoice;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using Lumina.Excel.Sheets;

namespace Echokraut.Services;

/// <inheritdoc cref="IStoryProgressService"/>
/// <remarks>
/// Dalamud adapter around the pure <see cref="StoryProgressTable"/> (research
/// <c>docs/research/quest-progress-and-clip-patch.md</c> §3): <c>ScenarioTree</c> → first quest of
/// each patch, <c>IUnlockState.IsQuestCompleted</c> → highest reached patch (binary search, a
/// handful of bit lookups). Polled on the framework thread every <see cref="PollInterval"/> and on
/// <see cref="IUnlockState.Unlock"/>. The highest value seen per character is kept in the
/// configuration and never lowered — New Game+ replays old chapters, the voice should not go back.
/// </remarks>
public sealed class StoryProgressService : IStoryProgressService
{
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    private readonly IFramework _framework;
    private readonly IUnlockState _unlock;
    private readonly IPlayerState _player;
    private readonly IDataManager _data;
    private readonly Configuration _config;
    private readonly ILogService _log;

    private StoryProgressTable? _table;
    private bool _tableFailed;
    private volatile string? _reached;
    private DateTime _nextPoll = DateTime.MinValue;
    private bool _disposed;

    public event System.Action? ProgressChanged;

    public StoryProgressService(IFramework framework, IUnlockState unlock, IPlayerState player,
        IDataManager data, Configuration config, ILogService log)
    {
        _framework = framework ?? throw new ArgumentNullException(nameof(framework));
        _unlock = unlock ?? throw new ArgumentNullException(nameof(unlock));
        _player = player ?? throw new ArgumentNullException(nameof(player));
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _framework.Update += OnUpdate;
        _unlock.Unlock += OnUnlock;
    }

    public string? ReachedPatchKey => _reached;

    public bool? IsReached(string boundaryToken)
    {
        var reached = _reached;
        var table = _table;
        if (reached == null || table == null) return null;
        return table.IsReached(boundaryToken, reached);
    }

    private void OnUnlock(Lumina.Excel.RowRef rowRef) => _nextPoll = DateTime.MinValue;

    private void OnUpdate(IFramework _)
    {
        if (_disposed || DateTime.UtcNow < _nextPoll) return;
        _nextPoll = DateTime.UtcNow + PollInterval;
        try { Poll(); }
        catch (Exception ex)
        {
            _log.Warning(nameof(StoryProgressService), $"Story progress unreadable: {ex.Message}", Event);
            Publish(null);
        }
    }

    private void Poll()
    {
        if (!_player.IsLoaded || _player.ContentId == 0) { Publish(null); return; }
        var table = Table();
        if (table == null || table.Patches.Count == 0) { Publish(null); return; }

        var quests = _data.GetExcelSheet<Quest>();
        var now = table.HighestReached(id => quests.GetRowOrDefault(id) is { } q && _unlock.IsQuestCompleted(q));

        var contentId = _player.ContentId;
        if (_config.GameVoiceStoryProgress.TryGetValue(contentId, out var stored) && table.Compare(stored, now) > 0)
            now = stored; // never lower (New Game+)
        else if (stored != now)
            _config.GameVoiceStoryProgress[contentId] = now;
        Publish(now);
    }

    private StoryProgressTable? Table()
    {
        if (_table != null || _tableFailed) return _table;
        try
        {
            var tree = _data.GetExcelSheet<ScenarioTree>();
            var quests = _data.GetExcelSheet<Quest>();
            var rows = tree.Select(r => new ScenarioTreeRow(r.RowId, r.Name.ExtractText(), r.Unknown0));
            _table = StoryProgressTable.Build(rows, id =>
                quests.GetRowOrDefault(id) is { } q && q.PreviousQuest.Count > 0 ? q.PreviousQuest[0].RowId : 0u);
            _log.Info(nameof(StoryProgressService), $"Story table: {_table.Patches.Count} patch(es).", Event);
        }
        catch (Exception ex)
        {
            _tableFailed = true;
            _log.Warning(nameof(StoryProgressService), $"ScenarioTree unreadable, story progress unknown: {ex.Message}", Event);
        }
        return _table;
    }

    private void Publish(string? value)
    {
        if (_reached == value) return;
        _reached = value;
        _log.Info(nameof(StoryProgressService), $"Story progress: {(value == null ? "unknown" : value.Length == 0 ? "before the first voiced patch" : value)}", Event);
        ProgressChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _framework.Update -= OnUpdate;
        _unlock.Unlock -= OnUnlock;
    }

    private static readonly EKEventId Event = new(0, TextSource.None);
}
