using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.Enums;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Helper.Functional.GameVoice;
using Echokraut.Localization;
using Echokraut.Windows.E2eUi;
using Echotools.Logging.DataClasses;
using Echotools.Logging.Enums;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// The game-voice windows themselves (plan docs/plans/ingame-e2e.md › C3), driven through their own controls and
/// buttons (<see cref="E2eUiDriver"/>, never game UI). Same hard constraint as the rest of the stage: only through
/// <see cref="IGameVoiceReferenceService"/>, in memory, every part inside the audio-file watch.
/// <list type="bullet">
/// <item><c>game-voice:assign-window</c> — Game Data Tools › "Assign game voices": a one-token report (its token neither
/// listed by a game-voice character nor ignored, else skipped: the walk only lists open tokens), "Load report", the
/// English name typed in, "Assign" → the token is listed by the character with that name (an own one when none has
/// it), the next line speaks with the game voice without ranking again; "Export for the repo" in the resource format.</item>
/// <item><c>game-voice:npc-edit</c> — the main window's character page, opened by name (as Home's button does) for a
/// throwaway mapped NPC of the same name: the page's volume and enabled state match the stored ones; another race
/// picked → stored as override and shown, the game's race picked → override gone; the game-voice line shows the
/// resolution, the developer button opens the NPC's game-voice character (creates an own one with its name when none
/// resolves), afterwards the reopened page names that character and the NPC speaks with the game voice; another voice
/// picked → stored and shown after a reopen, the original put back in any case.</item>
/// <item><c>game-voice:after-reload</c> — the plugin reloads itself; without any spoken line the Voices tab's
/// "Build index" button becomes usable on its own (the window asks <c>/health</c>) and the hint line reads
/// <see cref="GameVoiceIndexHint.Text"/> of the service's count.</item>
/// </list>
/// </summary>
public sealed partial class GameVoiceStage
{
    public const string AssignWindowPart = PartPrefix + "assign-window";
    public const string NpcEditPart = PartPrefix + "npc-edit";
    public const string AfterReloadPart = PartPrefix + "after-reload";

    /// <summary>Set while the after-reload part waits for its own reload (the stage restarts and checks first).</summary>
    internal const string AfterReloadMark = "game-voice-after-reload";

    /// <summary>The throwaway mapped NPC of the npc-edit part (cleanup removes it by name after a crash).</summary>
    internal const string NpcEditCharacterMark = "game-voice-npc-edit-character";

    private const string NoWindows = "no window driver wired";

    private static readonly TimeSpan ButtonWait = TimeSpan.FromSeconds(45);

    private string? WindowBlocker(string? need) => need ?? (_ui == null ? NoWindows : null);

    // ── assign walk ────────────────────────────────────────────────────────

    private async Task<SelfTestResult> AssignWindowAsync(E2eContext ctx, GameVoiceSampleNpc npc, CancellationToken ct)
    {
        var ui = _ui!;
        var token = VoiceExtractKey.Normalize(npc.Token);
        // The walk lists only tokens no character lists and nobody ignored (both count as decided).
        var set = _characters.Current;
        if (set.IsIgnoredToken(token) || set.ByToken(token).Count > 0)
            return SelfTestResult.Skip($"{token} is listed by a game-voice character or ignored - the walk would not list it.");
        var harvest = GameVoiceReferenceService.HarvestDirectoryOf(_config);
        Directory.CreateDirectory(harvest);
        var report = Path.Combine(harvest, GameVoiceReferenceService.UnmatchedReportFile(_lines.Language));
        var export = Path.Combine(harvest, GameVoiceReferenceService.CharacterRepoExportFile);
        var reportBackup = report + ".e2e-backup";
        var exportExisted = File.Exists(export);
        if (File.Exists(report)) File.Move(report, reportBackup, overwrite: true);

        var problems = new List<string>();
        var details = new List<string>();
        using var ranks = new E2eRankRecorder(_gameVoice);
        try
        {
            File.WriteAllText(report, JsonSerializer.Serialize(new GameVoiceUnmatchedReport
            {
                Language = GameVoiceReferenceService.LanguageCode(_lines.Language),
                CreatedUtc = DateTime.UtcNow,
                Unmatched = [new GameVoiceUnmatchedToken { Token = token, Clips = Math.Max(1, npc.Lines) }],
            }));

            const string window = OwnedWindowIds.GameDataTools;
            if (await ui.OpenAsync(window, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
            foreach (var step in new[] { Windows.Native.NativeGameDataToolsWindow.AssignToggleStep, OwnedWindowActions.AssignLoad })
                if (await ui.StepAsync(window, step, ct).ConfigureAwait(false) is { } stepError) return SelfTestResult.Fail($"{step}: {stepError}");
            if (await ui.StepAsync(window, E2eSweepSteps.TypeStep("gva-name", npc.EnglishName), ct).ConfigureAwait(false) is { } typeError)
                return SelfTestResult.Fail("typing the name: " + typeError);
            if (await ui.StepAsync(window, OwnedWindowActions.AssignAssign, ct).ConfigureAwait(false) is { } assignError)
                return SelfTestResult.Fail("Assign: " + assignError);

            var status = string.Format(Loc.S("Assigned {0}, no game voice {1} (saved locally, effective now)."), 1, 0);
            var shown = await ui.WaitForAsync(window, w => w.Shows(status), ui.Wait, ct).ConfigureAwait(false);
            if (shown == null) problems.Add($"status line '{status}' not shown after Assign");
            var owners = _characters.Current.ByToken(token);
            var owner = owners.Count == 1 ? owners[0].Character : null;
            if (owner == null || !Carries(owner, npc.EnglishName))
                problems.Add($"after Assign {token} is listed by {(owners.Count == 0 ? "no character" : string.Join(", ", owners.Select(o => o.Character.Id)))}, " +
                             $"expected one with the name '{npc.EnglishName}'");

            var line = await _lines.SpeakAsync(ctx, npc.Name, ct).ConfigureAwait(false);
            if (E2eGameVoiceGeneration.Mismatch(line, ReferenceSource.GameVoice, $"after Assign {token} -> {npc.EnglishName}") is { } wrong) problems.Add(wrong);
            details.Add($"assigned in the window to {owner?.Id ?? "-"} -> {E2eGameVoiceGeneration.Describe(line)}");
            if (ranks.Timings.Count > 0) problems.Add($"assigning ranked again: {string.Join(", ", ranks.Timings.Select(t => t.Token))}");

            if (await ui.StepAsync(window, OwnedWindowActions.AssignExport, ct).ConfigureAwait(false) is { } exportError)
                problems.Add("Export for the repo: " + exportError);
            else if (!await WaitUntilAsync(() => File.Exists(export), ui.Wait, _poll, ct).ConfigureAwait(false))
                problems.Add($"Export for the repo wrote no {GameVoiceReferenceService.CharacterRepoExportFile}");
            else if (_embeddedCharacters() is not { } embedded) problems.Add("embedded GameVoiceCharacters.json unreadable");
            else
            {
                var (exportProblems, exportDetail) = E2eGameVoiceChecks.JudgeCharacterExport(File.ReadAllText(export), embedded, token, owner?.Id ?? "");
                problems.AddRange(exportProblems);
                details.Add(exportDetail);
            }
        }
        finally
        {
            await ui.CloseAsync(OwnedWindowIds.GameDataTools, ct).ConfigureAwait(false);
            if (File.Exists(report)) File.Delete(report);
            if (File.Exists(reportBackup)) File.Move(reportBackup, report);
            if (!exportExisted && File.Exists(export)) File.Delete(export);
        }
        return FromProblems(problems, $"{npc.Name} ({token}): {string.Join(", ", details)}");
    }

    /// <summary>Whether <paramref name="character"/> has <paramref name="name"/> as a name or as its display name.</summary>
    private static bool Carries(GameVoiceCharacter character, string name)
    {
        var normalized = VoiceExtractKey.Normalize(name);
        return VoiceExtractKey.Normalize(character.DisplayName) == normalized
               || character.Names.Any(n => VoiceExtractKey.Normalize(n.Value) == normalized);
    }

    // ── character page ─────────────────────────────────────────────────────

    private async Task<SelfTestResult> NpcEditAsync(E2eContext ctx, GameVoiceSampleNpc npc, CancellationToken ct)
    {
        var ui = _ui!;
        if (_npcData == null || _backend == null) return SelfTestResult.Skip("No NPC data service wired.");
        var created = !_npcData.MappedNpcs.Any(n => n.Name == npc.Name && n.Language == _lines.Language);
        if (created)
        {
            ctx.State.CreatedIds.Add(CleanupStage.CharacterPrefix + npc.Name);
            ctx.State.Marks[NpcEditCharacterMark] = npc.Name;
        }
        ctx.Save();

        var problems = new List<string>();
        var details = new List<string>();
        string? originalVoiceLabel = null;
        try
        {
            // A mapped NPC as a Talk line would leave it (the list shows only those); the lines below speak by name.
            var mapped = _npcData.GetAddCharacterMapData(new NpcMapData(ObjectKind.EventNpc)
            {
                Name = npc.Name, Race = NpcRaces.Hyur, Gender = Genders.Male, Language = _lines.Language,
            }, new EKEventId(0, TextSource.AddonTalk), _backend);
            var originalVoice = mapped.voice ?? "";

            if (await OpenPageAsync(npc.Name, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
            originalVoiceLabel = await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterVoiceControl, _ => true, ct).ConfigureAwait(false);
            await PageFieldsAsync(npc.Name, problems, details, ct).ConfigureAwait(false);
            await PageRaceAsync(npc.Name, problems, details, ct).ConfigureAwait(false);

            await PageGameVoiceAsync(ctx, npc, problems, details, ct).ConfigureAwait(false);

            if (await OpenPageAsync(npc.Name, ct).ConfigureAwait(false) is { } reopenError) problems.Add(reopenError);
            else await PageVoiceAsync(npc.Name, originalVoice, originalVoiceLabel, problems, details, ct).ConfigureAwait(false);
        }
        finally
        {
            await ui.CloseAsync(OwnedWindowIds.GameVoiceCharacterDetail, ct).ConfigureAwait(false);
            await RestoreVoiceAsync(npc.Name, originalVoiceLabel, ct).ConfigureAwait(false);
            await ui.CloseAsync(OwnedWindowIds.Config, ct).ConfigureAwait(false);
            RemoveNpcEditCharacter(ctx);
        }
        return FromProblems(problems, $"{npc.Name}: {string.Join(", ", details)}");
    }

    /// <summary>The mapped NPC of <paramref name="name"/> in the client language as the edit service stores it.</summary>
    private NpcMapData? StoredNpc(string name) =>
        _npcData?.MappedNpcs.FirstOrDefault(n => n.Name == name && n.Language == _lines.Language);

    /// <summary>The page's volume ("0".."200") and enabled state ("on"/"off") against the stored NPC.</summary>
    private async Task PageFieldsAsync(string name, List<string> problems, List<string> details, CancellationToken ct)
    {
        if (StoredNpc(name) is not { } npc) { problems.Add($"{name} is not stored as a mapped NPC"); return; }
        var volume = ((int)Math.Round(npc.Volume * 100)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var enabled = npc.IsEnabled ? "on" : "off";
        var shownVolume = await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterVolumeControl, v => v == volume, ct).ConfigureAwait(false);
        var shownEnabled = await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterEnabledControl, v => v == enabled, ct).ConfigureAwait(false);
        if (shownVolume != volume) problems.Add($"the page shows volume '{shownVolume}', stored is {volume}");
        if (shownEnabled != enabled) problems.Add($"the page shows voicing '{shownEnabled}', stored is {enabled}");
        details.Add($"volume {shownVolume}, voicing {shownEnabled}");
    }

    /// <summary>Another race picked: stored as override and shown; the game's race picked: the override is gone.</summary>
    private async Task PageRaceAsync(string name, List<string> problems, List<string> details, CancellationToken ct)
    {
        if (StoredNpc(name) is not { } npc) return;
        var game = npc.Race;
        var other = CharacterPageView.IdentityOptions(game).Values.First(r => r != game);
        foreach (var (pick, expectOverride) in new[] { (other, (NpcRaces?)other), (game, null) })
        {
            if (await _ui!.StepAsync(OwnedWindowIds.Config, OwnedWindowActions.CharacterSetRace(pick.ToString()), ct).ConfigureAwait(false) is { } error)
            {
                problems.Add($"race '{pick}': {error}");
                return;
            }
            var shown = await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterRaceControl, v => v == pick.ToString(), ct).ConfigureAwait(false);
            await WaitUntilAsync(() => StoredNpc(name)?.RaceOverride == expectOverride, _ui.Wait, _poll, ct).ConfigureAwait(false);
            var stored = StoredNpc(name)?.RaceOverride;
            if (shown != pick.ToString()) problems.Add($"after picking race '{pick}' the page shows '{shown}'");
            if (stored != expectOverride) problems.Add($"after picking race '{pick}' the stored override is '{stored?.ToString() ?? "none"}', expected '{expectOverride?.ToString() ?? "none"}'");
        }
        details.Add($"race '{other}' stored as override, '{game}' cleared it");
    }

    /// <summary>
    /// The page's game-voice line and developer button: the line shows the resolution, the button opens the resolved
    /// character (or creates an own one with the NPC's name) in the detail window; after a reopen the line names that
    /// character and a line of the NPC speaks with the game voice.
    /// </summary>
    private async Task PageGameVoiceAsync(E2eContext ctx, GameVoiceSampleNpc npc, List<string> problems, List<string> details,
        CancellationToken ct)
    {
        var ui = _ui!;
        const string config = OwnedWindowIds.Config;
        var token = VoiceExtractKey.Normalize(npc.Token);
        var before = await _lookup.ResolveAsync(Speaker(npc.Name), ct).ConfigureAwait(false);
        var beforeText = GameVoiceCharacterListView.ResolutionText(before, _characters.Current);
        if (await ui.WaitForAsync(config, w => w.Shows(beforeText), ui.Wait, ct).ConfigureAwait(false) == null)
            problems.Add($"game-voice line '{beforeText}' not shown");

        var ownBefore = _characters.Current.Characters.Count(c => c.Origin == GameVoiceCharacterOrigin.Own);
        // Refused until the page has its resolve result (asked off the frame thread when the page opens).
        var deadline = DateTime.UtcNow + ui.Wait;
        string? pressError;
        while ((pressError = await ui.StepAsync(config, OwnedWindowActions.CharacterGameVoice, ct).ConfigureAwait(false)) != null
               && DateTime.UtcNow < deadline)
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        if (pressError != null)
        {
            problems.Add("game-voice button: " + pressError);
            return;
        }
        if (await ui.WaitForAsync(OwnedWindowIds.GameVoiceCharacterDetail, w => w.IsOpen, ui.Wait, ct).ConfigureAwait(false) == null)
            problems.Add("the game-voice button opened no game-voice character");
        await ui.CloseAsync(OwnedWindowIds.GameVoiceCharacterDetail, ct).ConfigureAwait(false);

        var target = before.CharacterId;
        if (target == null)
        {
            var own = _characters.Current.Characters
                .Where(c => c.Origin == GameVoiceCharacterOrigin.Own && c.IsActive && Carries(c, npc.Name)).ToList();
            if (own.Count != 1) problems.Add($"the button created {own.Count} own character(s) named '{npc.Name}', expected 1");
            target = own.FirstOrDefault()?.Id;
        }
        else if (_characters.Current.Characters.Count(c => c.Origin == GameVoiceCharacterOrigin.Own) != ownBefore)
            problems.Add($"the button for the resolved {target} created a character");
        await ui.CloseAsync(config, ct).ConfigureAwait(false);
        if (target == null) return;

        var after = await WaitForResolutionAsync(Speaker(npc.Name), r => r.CharacterId == target && r.Tokens.Contains(token), ct).ConfigureAwait(false);
        if (after.CharacterId != target || !after.Tokens.Contains(token))
            problems.Add($"after the button {npc.Name} resolved {Describe(after)}, expected {target} with {token}");
        var afterText = GameVoiceCharacterListView.ResolutionText(after, _characters.Current);
        if (await OpenPageAsync(npc.Name, ct).ConfigureAwait(false) is { } reopenError) problems.Add(reopenError);
        else if (await ui.WaitForAsync(config, w => w.Shows(afterText), ui.Wait, ct).ConfigureAwait(false) == null)
            problems.Add($"after a reopen the game-voice line does not show '{afterText}'");
        await ui.CloseAsync(config, ct).ConfigureAwait(false);

        var line = await _lines.SpeakAsync(ctx, npc.Name, ct).ConfigureAwait(false);
        if (E2eGameVoiceGeneration.Mismatch(line, ReferenceSource.GameVoice, $"after the button ({target})") is { } wrong) problems.Add(wrong);
        details.Add($"game-voice line '{beforeText}', button -> {target}, '{afterText}', {E2eGameVoiceGeneration.Describe(line)}");
    }

    /// <summary>Another voice picked: stored and shown on a reopened page (the original goes back in the part's finally).</summary>
    private async Task PageVoiceAsync(string name, string originalVoice, string? originalLabel, List<string> problems, List<string> details,
        CancellationToken ct)
    {
        if (StoredNpc(name) is not { } npc || _npcData == null) return;
        List<string> labels = [];
        await _onFramework(() => labels = CharacterPageView.VoiceOptions(_npcData.GetEchokrautVoices(), npc).Labels).ConfigureAwait(false);
        // A real voice, not the "(none)" entry (the first one).
        var other = labels.Skip(1).FirstOrDefault(l => l != originalLabel);
        if (other == null) { problems.Add("the voice dropdown offers no second voice"); return; }
        if (await _ui!.StepAsync(OwnedWindowIds.Config, OwnedWindowActions.CharacterSetVoice(other), ct).ConfigureAwait(false) is { } error)
        {
            problems.Add($"voice '{other}': {error}");
            return;
        }
        await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterVoiceControl, v => v == other, ct).ConfigureAwait(false);
        await WaitUntilAsync(() => (StoredNpc(name)?.voice ?? "") != originalVoice, _ui.Wait, _poll, ct).ConfigureAwait(false);
        if ((StoredNpc(name)?.voice ?? "") == originalVoice) problems.Add($"voice '{other}' left the stored voice at '{originalVoice}'");
        await _ui.CloseAsync(OwnedWindowIds.Config, ct).ConfigureAwait(false);
        if (await OpenPageAsync(name, ct).ConfigureAwait(false) is { } reopenError) { problems.Add(reopenError); return; }
        var shown = await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterVoiceControl, v => v == other, ct).ConfigureAwait(false);
        if (shown != other) problems.Add($"after a reopen the voice shows '{shown}' instead of '{other}'");
        details.Add($"voice '{other}' stored, shown after a reopen, put back");
    }

    /// <summary>Puts the voice the page showed first back (only when it was read and differs now).</summary>
    private async Task RestoreVoiceAsync(string name, string? originalLabel, CancellationToken ct)
    {
        if (originalLabel == null || _ui == null) return;
        if (await _ui.StateAsync(OwnedWindowIds.Config).ConfigureAwait(false) is not { IsOpen: true }
            && await OpenPageAsync(name, ct).ConfigureAwait(false) != null) return;
        var shown = await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterVoiceControl, _ => true, ct).ConfigureAwait(false);
        if (shown == originalLabel) return;
        await _ui.StepAsync(OwnedWindowIds.Config, OwnedWindowActions.CharacterSetVoice(originalLabel), ct).ConfigureAwait(false);
        await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterVoiceControl, v => v == originalLabel, ct).ConfigureAwait(false);
    }

    private void RemoveNpcEditCharacter(E2eContext ctx)
    {
        if (_npcData == null || ctx.State.Marks.GetValueOrDefault(NpcEditCharacterMark) is not { Length: > 0 } name) return;
        foreach (var cached in _npcData.MappedNpcs.Where(n => n.Name == name).ToList()) _npcData.RemoveCharacter(cached);
        ctx.State.CreatedIds.Remove(CleanupStage.CharacterPrefix + name);
        ctx.State.Marks.Remove(NpcEditCharacterMark);
        ctx.Save();
    }

    /// <summary>Main window open → the character page of <paramref name="name"/> (as Home's button opens it); null = shown.</summary>
    private async Task<string?> OpenPageAsync(string name, CancellationToken ct)
    {
        var ui = _ui!;
        const string config = OwnedWindowIds.Config;
        if (await ui.StateAsync(config).ConfigureAwait(false) is not { IsOpen: true }
            && await ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError)
            return openError;
        if (await ui.StepAsync(config, OwnedWindowActions.EditCharacter(name), ct).ConfigureAwait(false) is { } error)
            return $"the character page of {name}: {error}";
        // The page opens once the list's rows are loaded (off the frame thread); its race field shows then.
        return await PageControlAsync(Windows.Native.NativeConfigWindow.CharacterRaceControl, v => v != null, ct).ConfigureAwait(false) == null
            ? $"the character page of {name} did not open"
            : null;
    }

    /// <summary>A read-only page control's value once <paramref name="until"/> holds; the last value after the wait.</summary>
    private async Task<string?> PageControlAsync(string control, Func<string?, bool> until, CancellationToken ct)
    {
        var ui = _ui!;
        var deadline = DateTime.UtcNow + ui.Wait;
        while (true)
        {
            var value = (await ui.ControlsAsync(OwnedWindowIds.Config).ConfigureAwait(false)).FirstOrDefault(c => c.Name == control)?.Selected;
            if ((value != null && until(value)) || DateTime.UtcNow >= deadline) return value;
            await Task.Delay(_poll, ct).ConfigureAwait(false);
        }
    }

    // ── after a reload ─────────────────────────────────────────────────────

    /// <summary>First call: opt-in saved, engines stopped, windows closed, reload. Only returns when no reload came.</summary>
    private async Task<SelfTestResult> RequestAfterReloadAsync(E2eContext ctx, CancellationToken ct)
    {
        var reload = _reload!;
        E2eGameVoiceGeneration.EnableOptIn(ctx, _config);
        // The reload suppresses the Dispose save: the opt-in must be on disk for the next load to see it.
        _config.Save();
        ctx.Save();
        if (await reload.StopEnginesAsync(ctx, ct).ConfigureAwait(false) is { } busy) return SelfTestResult.Fail(busy);
        if (await reload.CloseWindowsAsync(ctx, ct).ConfigureAwait(false) is { } open) return SelfTestResult.Fail(open);
        var phase = ctx.State.Phase;
        await reload.RequestReloadAsync(ctx, phase, AfterReloadMark, ct).ConfigureAwait(false);
        E2eSelfReload.Revert(ctx, phase, AfterReloadMark);
        return SelfTestResult.Fail($"no reload within {reload.ReloadWait.TotalSeconds:0} s after touching the DLL");
    }

    /// <summary>
    /// After the reload, before anything asks the service: engine up, then the Voices tab with the game-voice section
    /// expanded — the build button must turn usable by itself and the hint must match the service's count.
    /// </summary>
    private async Task<SelfTestResult> AfterReloadCheckAsync(E2eContext ctx, CancellationToken ct)
    {
        var ui = _ui!;
        ctx.State.Marks.Remove(AfterReloadMark);
        ctx.State.Marks.Remove(E2eSelfReload.ReloadRequestedMark);
        ctx.Save();
        if (_engineWait != null && await _engineWait.WaitForReadyAsync(ctx, "game-voice-after-reload", UiStage.EngineReadyWait, ct).ConfigureAwait(false) is { } engine)
            return SelfTestResult.Fail("engine after the reload: " + engine);
        if (!_config.GameVoiceReferenceEnabled) return SelfTestResult.Fail("the opt-in did not survive the reload");

        const string window = OwnedWindowIds.Config;
        if (await ui.OpenAsync(window, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        try
        {
            foreach (var step in new[] { Windows.Native.NativeConfigWindow.VoicesTabStep, Windows.Native.NativeConfigWindow.GameVoiceToggleStep })
                if (await ui.StepAsync(window, step, ct).ConfigureAwait(false) is { } stepError) return SelfTestResult.Fail($"{step}: {stepError}");
            var started = DateTime.UtcNow;
            OwnedWindowControl? button = null;
            while (DateTime.UtcNow - started < ButtonWait)
            {
                button = (await ui.ControlsAsync(window).ConfigureAwait(false)).FirstOrDefault(c => c.Name == "gv-build");
                if (button is { Value: 1 }) break;
                await Task.Delay(_poll, ct).ConfigureAwait(false);
            }
            var problems = new List<string>();
            var waited = (long)(DateTime.UtcNow - started).TotalMilliseconds;
            if (button == null) return SelfTestResult.Fail("the Voices tab offers no build button");
            if (button.Value != 1) problems.Add($"'{button.Selected}' still unusable {ButtonWait.TotalSeconds:0} s after opening the tab (availability {_gameVoice.Availability})");

            var outdated = await _gameVoice.CountOutdatedTokensAsync(_lines.Language).ConfigureAwait(false);
            var hint = GameVoiceIndexHint.Text(outdated, enabled: true);
            if (await ui.WaitForAsync(window, w => w.Shows(hint), ButtonWait, ct).ConfigureAwait(false) == null)
                problems.Add($"hint '{hint}' not shown");
            await ui.StepAsync(window, Windows.Native.NativeConfigWindow.GameVoiceToggleStep, ct).ConfigureAwait(false);
            return FromProblems(problems, $"after the reload, no line spoken: build button usable after {waited} ms, hint '{hint}'");
        }
        finally
        {
            await ui.CloseAsync(window, ct).ConfigureAwait(false);
        }
    }
}
