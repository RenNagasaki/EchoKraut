using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Echokraut.Services.SelfTest.E2e;

namespace Echokraut.Services;

/// <summary>Internal names of the own native windows (the <c>InternalName</c> each window is created with).</summary>
public static class OwnedWindowIds
{
    public const string Config = "EchokrautSettings";
    public const string FirstTime = "EchokrautFirstTime";
    public const string GameDataTools = "EchokrautGameTools";
    public const string Changelog = "EchokrautChangelog";
    /// <summary>Read-only full-text popup, opened from a row of a recycled list (log entry, clip text).</summary>
    public const string TextView = "EKTextView";
    /// <summary>Game-voice characters list (top level: Voices tab, character page, Game Data Tools).</summary>
    public const string GameVoiceCharacters = "EKGameVoiceCharacters";
    /// <summary>One game-voice character, opened only from the list window or the character page.</summary>
    public const string GameVoiceCharacterDetail = "EKGameVoiceCharacterDetail";
    /// <summary>Engines and disk space of the local EchokrauTTS (top level: Backend tab button).</summary>
    public const string EngineStorage = "EKEngineStorage";
    /// <summary>"Remove engine?" popup, opened only from a row of the engine storage window.</summary>
    public const string EngineStorageConfirm = "EKEngineStorageConfirm";
    /// <summary>
    /// The game's Talk addon with the toolbar of <c>DialogTalkController</c>: no own window, but a probe target for
    /// <see cref="OwnedWindowProbeKind.DropDowns"/>, <see cref="OwnedWindowProbeKind.SweepSteps"/>, <see cref="OwnedWindowProbeKind.RunStep"/>
    /// and <see cref="OwnedWindowProbeKind.Dialogue"/>.
    /// </summary>
    public const string Talk = "Talk";
}

/// <summary>
/// Names under which every dropdown Echokraut owns is registered in <c>Echotools.UI.DropDownRegistry</c> and declared
/// as a sweep case (<c>dropdown:&lt;name&gt;:open|close</c>, <c>switch:&lt;name&gt;:&lt;id&gt;</c>). Names may contain ':'.
/// </summary>
public static class DropDownNames
{
    public const string Backend = "backend";
    public const string Engine = "engine";
    public const string PocketLayers = "pocket-layers";
    public const string PocketSteps = "pocket-steps";
    public const string OmniVoiceSteps = "omnivoice-steps";
    public const string ResetTarget = "reset-target";
    public const string PackageLanguage = "package-language";
    public const string CharactersShow = "characters:show";
    public const string CharactersQuests = "characters:quests";
    public const string PageVoice = "page-voice";
    public const string PageRace = "page-race";
    public const string PageGender = "page-gender";
    public const string QuestType = "quest-type";
    public const string ContextLanguage = "context-language";
    public const string TalkVoice = "talk-voice";
}

/// <summary>Ids of the declared switch steps (<see cref="DropDownSteps.Switch"/>): each hides the dropdown while its window stays open.</summary>
public static class DropDownSwitchIds
{
    /// <summary>Main window: another top tab.</summary>
    public const string TopTab = "top-tab";
    /// <summary>Main window: the <c>OpenAt(Home)</c> route of an open window.</summary>
    public const string OpenAtHome = "open-at-home";
    public const string SettingsNext = "settings-next";
    public const string SettingsBack = "settings-back";
    /// <summary>Characters list: the first row's page (level switch).</summary>
    public const string CharacterPage = "character-page";
    /// <summary>Character page: Back to the list (level switch).</summary>
    public const string CharacterBack = "character-back";
    /// <summary>
    /// Characters: the page of another character through the opener the Talk toolbar's "Edit character" uses
    /// (<c>OpenCharacterAt</c>); applied in the window's next <c>OnUpdate</c>, once the list is loaded.
    /// </summary>
    public const string OpenOtherCharacter = "open-other-character";
    /// <summary>Character page: the Advanced section closed.</summary>
    public const string AdvancedClosed = "advanced-closed";
    /// <summary>Engine tab and wizard: the EchokrauTTS local section's Advanced fold closed.</summary>
    public const string EkAdvancedCollapse = "ek-advanced-collapse";
    /// <summary>First-Time wizard: its Back step.</summary>
    public const string WizardBack = "wizard-back";
    /// <summary>Game-voice character detail: another tab.</summary>
    public const string DetailTab = "detail-tab";
}

/// <summary>Step names of the dropdown cases and their parser (the name between the fixed prefix and suffix may contain ':').</summary>
public static class DropDownSteps
{
    public const string Prefix = "dropdown:";
    public const string OpenSuffix = ":open";
    public const string CloseSuffix = ":close";
    public const string SwitchPrefix = "switch:";

    public static string Open(string name) => Prefix + name + OpenSuffix;
    public static string Close(string name) => Prefix + name + CloseSuffix;
    public static string Switch(string name, string id) => $"{SwitchPrefix}{name}:{id}";

    /// <summary>The dropdown name of an open or close step; null for any other step.</summary>
    public static string? NameOf(string step)
    {
        if (!step.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        foreach (var suffix in new[] { OpenSuffix, CloseSuffix })
            if (step.EndsWith(suffix, StringComparison.Ordinal) && step.Length > Prefix.Length + suffix.Length)
                return step[Prefix.Length..^suffix.Length];
        return null;
    }

    /// <summary>Name and id of a switch step (ids carry no ':', names may); (null, null) for any other step.</summary>
    public static (string? Name, string? Id) ParseSwitch(string step)
    {
        if (!step.StartsWith(SwitchPrefix, StringComparison.Ordinal)) return (null, null);
        var rest = step[SwitchPrefix.Length..];
        var colon = rest.LastIndexOf(':');
        return colon > 0 && colon < rest.Length - 1 ? (rest[..colon], rest[(colon + 1)..]) : (null, null);
    }
}

/// <summary>
/// Names of the config window's clicks WITH a side effect (plan › B8): runnable through
/// <see cref="OwnedWindowProbeKind.RunStep"/> but never listed by <see cref="OwnedWindowProbeKind.SweepSteps"/>.
/// </summary>
public static class OwnedWindowActions
{
    /// <summary>The wrapper button on the Backend tab: "Check for updates", then "Update".</summary>
    public const string WrapperUpdate = "action:wrapper-update";

    /// <summary>A pick of that engine's entry in the Backend tab's engine dropdown, through the dropdown's handler.</summary>
    public static string EnginePick(string engineId) => $"action:engine-pick:{engineId}";

    /// <summary>
    /// Main window: opens the Characters page of the mapped NPC of that name (client language), the way an outside
    /// opener does; refused when no mapped NPC has that name.
    /// </summary>
    public const string EditCharacterPrefix = "action:edit-character";
    public static string EditCharacter(string npcName) => $"{EditCharacterPrefix}:{npcName}";

    /// <summary>
    /// Character page: picks through the page's own pending-pick path (what the dropdown callback stores; it writes at
    /// once). Voice by dropdown label, race and gender by enum name. Refused without a shown page, without live
    /// generation or for a value the dropdown does not offer.
    /// </summary>
    public const string CharacterSetVoicePrefix = "action:character-set-voice";
    public static string CharacterSetVoice(string label) => $"{CharacterSetVoicePrefix}:{label}";
    public const string CharacterSetRacePrefix = "action:character-set-race";
    public static string CharacterSetRace(string raceName) => $"{CharacterSetRacePrefix}:{raceName}";
    public const string CharacterSetGenderPrefix = "action:character-set-gender";
    public static string CharacterSetGender(string genderName) => $"{CharacterSetGenderPrefix}:{genderName}";

    /// <summary>Character page: the volume slider path with 0-200 (percent), stored at once (the debounce is flushed).</summary>
    public const string CharacterSetVolumePrefix = "action:character-set-volume";
    public static string CharacterSetVolume(int percent) =>
        $"{CharacterSetVolumePrefix}:{percent.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Character page: the volume slider dragged to 0-200 (percent) and "next character" clicked before the window's next
    /// update, so the value is still pending in the debounce when the page changes. Refused without a shown page.
    /// </summary>
    public const string CharacterDragVolumeNextPrefix = "action:character-drag-volume-next";
    public static string CharacterDragVolumeNext(int percent) =>
        $"{CharacterDragVolumeNextPrefix}:{percent.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Characters list: "Generate all missing" for the filtered rows. Refused while the button is dimmed or not shown and
    /// while a generation runs (the button then reads "Stop": <see cref="CharactersGenerateStop"/>).
    /// </summary>
    public const string CharactersGenerateAll = "action:characters-generate-all";

    /// <summary>Characters list: the same button while the window's batch runs ("Stop"); refused while none runs or a page is shown.</summary>
    public const string CharactersGenerateStop = "action:characters-generate-stop";

    /// <summary>Character page: "Generate missing"; refused like <see cref="CharactersGenerateAll"/>.</summary>
    public const string CharacterGenerateMissing = "action:character-generate-missing";

    /// <summary>
    /// Character page: "Delete saved" (opens the question once the saved clips are collected); refused while the button is
    /// dimmed: no saved clip, clip groups not loaded yet or a generation running.
    /// </summary>
    public const string CharacterDeleteSaved = "action:character-delete-saved";

    /// <summary>Character page: Delete / Cancel of the open "Delete saved" question; refused while it is not open.</summary>
    public const string CharacterDeleteConfirm = "action:character-delete-confirm";
    public const string CharacterDeleteCancel = "action:character-delete-cancel";

    /// <summary>Character page: the developer-mode game-voice button; refused without developer mode or a shown page.</summary>
    public const string CharacterGameVoice = "action:character-game-voice";

    /// <summary>
    /// Main window: what the Talk toolbar button does for a line of the speaker with that name (a mapped player or NPC
    /// of the client language, else an unknown NPC): the window manager's <c>OpenCharacterFor</c>.
    /// </summary>
    public const string ToolbarCharacterPrefix = "action:toolbar-character";
    public static string ToolbarCharacter(string speakerName) => $"{ToolbarCharacterPrefix}:{speakerName}";

    /// <summary>
    /// Main window, Voices tab: opens the page of the voice with that backend key from the list with the search
    /// cleared (previous/next walk the whole list); refused for a key the list does not hold.
    /// </summary>
    public const string VoicePageOpenPrefix = "action:voice-page-open";
    public static string VoicePageOpen(string backendKey) => $"{VoicePageOpenPrefix}:{backendKey}";

    /// <summary>
    /// Voice page: <c>&lt;field&gt;=&lt;value&gt;</c> through the page's own handler, then the debounces are flushed so the
    /// value is stored. Fields <c>enabled</c>, <c>random</c>, <c>narrator</c>, <c>adult</c>, <c>child</c>, <c>elder</c>,
    /// <c>all-races</c>, <c>gender:&lt;Genders&gt;</c>, <c>race:&lt;NpcRaces&gt;</c> (true/false), <c>note</c> (text) and
    /// <c>volume</c> (0-200). Refused without a shown voice page or for an unknown field or value.
    /// </summary>
    public const string VoicePageSetPrefix = "action:voice-page-set";
    public static string VoicePageSet(string field, string value) => $"{VoicePageSetPrefix}:{field}={value}";

    /// <summary>Game Data Tools › Assign game voices: Load report, Assign, Export for the repo.</summary>
    public const string AssignLoad = "action:gva-load";
    public const string AssignAssign = "action:gva-assign";
    public const string AssignExport = "action:gva-export";

    /// <summary>Game-voice characters window: "Export for the repo" (writes the harvest file, may ask to drop own copies).</summary>
    public const string GameVoiceCharactersExport = "action:gvc-export";

    /// <summary>Game-voice characters window: opens the detail of the character with that id, as its row does.</summary>
    public const string GameVoiceCharacterOpenPrefix = "action:gvc-open";
    public static string GameVoiceCharacterOpen(string characterId) => $"{GameVoiceCharacterOpenPrefix}:{characterId}";

    /// <summary>Game-voice characters window: "Take over" of the automatic speaker with that owner (normalized English name).</summary>
    public const string GameVoiceCharacterTakeOverPrefix = "action:gvc-take-over";
    public static string GameVoiceCharacterTakeOver(string owner) => $"{GameVoiceCharacterTakeOverPrefix}:{owner}";

    /// <summary>Game-voice character detail: the Tokens tab's "Show all tokens" checkbox (argument on/off).</summary>
    public const string GameVoiceTokenShowAllPrefix = "action:gvc-token-show-all";
    public static string GameVoiceTokenShowAll(bool on) => $"{GameVoiceTokenShowAllPrefix}:{(on ? "on" : "off")}";

    /// <summary>
    /// Engine tab: the engine selector's pick of EchokrauTTS through the pick path (opens the switch confirm while
    /// AllTalk is current); refused when EchokrauTTS is already the engine or a batch/install runs.
    /// </summary>
    public const string EngineRequestEchokrauTts = "action:engine-request:echokrautts";

    /// <summary>Engine tab: Confirm of the engine switch popup; refused while it is not open. Closing the popup = Cancel.</summary>
    public const string EngineSwitchConfirm = "action:engine-switch-confirm";

    /// <summary>Engine tab: runs the handler of the selected mode button (a no-op by rule); refused without a shown button.</summary>
    public const string ModeClickSelected = "action:mode-click-selected";

    /// <summary>
    /// First-time wizard: the EchokrauTTS engine button's click (opens the wizard's switch confirm while AllTalk is
    /// current); refused while step 0 shows no engine buttons or EchokrauTTS is already selected.
    /// </summary>
    public const string WizardEngineEchokrauTts = "action:wizard-engine:echokrautts";

    /// <summary>First-time wizard: Confirm of its engine switch popup; refused while it is not open.</summary>
    public const string WizardEngineSwitchConfirm = "action:wizard-engine-switch-confirm";

    /// <summary>Config window, Backend tab: the "Engines and disk space..." button (opens the engine storage window).</summary>
    public const string EngineStorageOpen = "action:engine-storage-open";

    /// <summary>
    /// Engine storage window: the Remove button of the row with that engine id (opens the confirm popup when the row is
    /// removable, like the click). An id without a row is refused.
    /// </summary>
    public const string EngineRemovePrefix = "action:engine-remove";
    public static string EngineRemove(string engineId) => $"{EngineRemovePrefix}:{engineId}";

    /// <summary>Engine storage window: the confirm button of its open "Remove engine?" popup; refused when none is open.</summary>
    public const string EngineConfirm = "action:engine-confirm";

    /// <summary>Engine storage window: Refresh (also the side-effect-free sweep step <c>refresh</c>).</summary>
    public const string EngineRefresh = "action:engine-refresh";

    /// <summary>Engine storage window: "Restart EchokrauTTS"; refused while it is not offered or an uninstall runs.</summary>
    public const string EngineRestart = "action:engine-restart";

    /// <summary>
    /// Engine storage window, probe <c>Controls</c>: the Remove button of one engine row (<c>Value</c> 1 = removable,
    /// 0 = dimmed; <c>Selected</c> = the button label).
    /// </summary>
    public static string EngineRowControl(string engineId) => $"engine:{engineId}";
}

/// <summary>What a probe asks the window manager to do (plan <c>docs/plans/ingame-e2e.md</c> › B5).</summary>
public enum OwnedWindowProbeKind
{
    /// <summary>State of every own window, with the visible texts of the open ones.</summary>
    Snapshot,
    Open,
    Close,
    /// <summary>Moves the window's top-left corner to <see cref="OwnedWindowsProbe.Position"/> (screen pixels).</summary>
    Move,
    /// <summary>The side-effect-free steps the window offers (tabs, dropdown open/close, list end/start, safe buttons).</summary>
    SweepSteps,
    /// <summary>Runs <see cref="OwnedWindowsProbe.Step"/> once, like a click on that node.</summary>
    RunStep,
    /// <summary>
    /// The window's dropdowns that may be picked, its sliders, inputs, buttons and lists with their current values (plan › C1).
    /// A pick runs as step <c>pick:&lt;name&gt;:&lt;index&gt;</c>, a slide as <c>slide:&lt;name&gt;=&lt;value&gt;</c>, typing into a
    /// search field as <c>type:&lt;name&gt;=&lt;text&gt;</c>.
    /// </summary>
    Controls,
    /// <summary>The dropdown state of one window (<see cref="OwnedWindowsProbe.DropDowns"/>); also answered for <see cref="OwnedWindowIds.Talk"/>.</summary>
    DropDowns,
    /// <summary>
    /// The game's close path (window X button, Escape): <c>AtkUnitBase.Close(true)</c> on the live addon, which fires
    /// the addon's close callback first. Like <see cref="Close"/> (the plugin's SafeClose path) it fills
    /// <see cref="OwnedWindowsProbe.DropDowns"/> with the state read right after the call.
    /// </summary>
    CloseCallback,
    /// <summary>The open dialogue and the toolbar with positions (<see cref="OwnedWindowsProbe.Dialogue"/>); only for <see cref="OwnedWindowIds.Talk"/>.</summary>
    Dialogue,
    /// <summary>
    /// Sets the own scale factor of an open own window to <see cref="OwnedWindowsProbe.Scale"/> (null = only read) and answers
    /// the former one in <see cref="OwnedWindowsProbe.FormerScale"/>. KamiToolKit saves the factor when the window hides, so the
    /// former one must be back before it closes.
    /// </summary>
    Scale,
}

/// <summary>Where a probe goes: every own window (snapshot), the Talk toolbar, or one own window.</summary>
public enum OwnedWindowProbeTarget { AllWindows, Talk, Window }

/// <summary>Routing of a probe before the window lookup (the Talk addon is no own window).</summary>
public static class OwnedWindowProbeRoute
{
    public static (OwnedWindowProbeTarget Target, string? Error) Of(OwnedWindowProbeKind kind, string? windowId)
    {
        if (kind == OwnedWindowProbeKind.Snapshot) return (OwnedWindowProbeTarget.AllWindows, null);
        if (!string.Equals(windowId, OwnedWindowIds.Talk, StringComparison.Ordinal))
            return (OwnedWindowProbeTarget.Window,
                kind == OwnedWindowProbeKind.Dialogue ? $"only {OwnedWindowIds.Talk} answers {kind}, not {windowId}" : null);
        return kind is OwnedWindowProbeKind.DropDowns or OwnedWindowProbeKind.SweepSteps or OwnedWindowProbeKind.RunStep
                or OwnedWindowProbeKind.Dialogue
            ? (OwnedWindowProbeTarget.Talk, null)
            : (OwnedWindowProbeTarget.Talk, $"{OwnedWindowIds.Talk} answers only DropDowns, SweepSteps, RunStep and Dialogue, not {kind}");
    }
}

/// <summary>
/// What the native node tree says about one registered dropdown: <see cref="Shown"/> = the dropdown node and every
/// ancestor carry <c>NodeFlags.Visible</c>; <see cref="CollisionShown"/> = its full-window focus collision node
/// is visible with a non-zero size. Its parent says nothing: KamiToolKit leaves it on the addon root after a collapse.
/// </summary>
public readonly record struct DropDownNativeState(bool Shown, bool CollisionShown)
{
    public static bool CatchesClicks(bool visible, int width, int height) => visible && (width > 0 || height > 0);
}

/// <summary>
/// The dropdowns of one window (probe <see cref="OwnedWindowProbeKind.DropDowns"/>, <see cref="OwnedWindowProbeKind.Close"/>,
/// <see cref="OwnedWindowProbeKind.CloseCallback"/>). <see cref="OpenHidden"/>: open, but not shown (or nothing known about
/// its node). <see cref="FocusSlotsUsed"/>: non-null <c>AdditionalFocusableNodes</c> of the live addon, -1 without one.
/// <see cref="CollisionShown"/>: registered dropdowns whose focus collision node still catches clicks.
/// <see cref="AddonVisible"/>: the addon is shown; after a close probe true means "window not closed".
/// </summary>
public sealed record OwnedWindowDropDowns(string WindowId, IReadOnlyList<string> Registered, IReadOnlyList<string> Open,
    IReadOnlyList<string> OpenHidden, int FocusSlotsUsed, int CollisionShown, bool AddonVisible)
{
    public static OwnedWindowDropDowns From(string windowId, IReadOnlyList<string> registered, IReadOnlyList<string> open,
        IReadOnlyDictionary<string, DropDownNativeState> native, int focusSlotsUsed, bool addonVisible) =>
        new(windowId, registered, open,
            open.Where(n => !native.TryGetValue(n, out var s) || !s.Shown).ToList(),
            focusSlotsUsed,
            registered.Count(n => native.TryGetValue(n, out var s) && s.CollisionShown),
            addonVisible);
}

/// <summary>A dropdown the window declares as a sweep case: its open/close steps and the ids of its switch steps.</summary>
public sealed record OwnedWindowDropDownCase(string Name, IReadOnlyList<string> Switches);

/// <summary>A registered dropdown the window does not show in the current config, with the reason.</summary>
public sealed record OwnedWindowDropDownSkip(string Name, string Reason);

/// <summary>Kind of an <see cref="OwnedWindowControl"/>.</summary>
public enum OwnedWindowControlKind { Pick, Slider, Input, Button, List }

/// <summary>
/// One control of a window as the E2E stage <c>ui</c> may drive it (plan › C1): a dropdown (options + selected), a
/// slider (range + value read from the game's component), a search field, a button state or a recycled list.
/// <see cref="OwnedWindowControlKind.List"/>: <c>Min</c> = first visible row index,
/// <c>Max</c> = total rows, <c>Value</c> = visible row count, <c>Selected</c> = null, no options.
/// </summary>
public sealed record OwnedWindowControl(string Name, OwnedWindowControlKind Kind, IReadOnlyList<string> Options, string? Selected,
    int Min, int Max, int Value);

/// <summary>
/// One visible text node of a window: its text, the size the node has, the size the text needs and where it
/// sits on the screen (to read lists top to bottom). Sizes are in screen pixels like the position (scaled by the
/// window's scale). <see cref="InClip"/> is false when the text reaches out of the area a clipping ancestor (a scroll
/// panel) shows, so part of it is not drawn. <see cref="Verbatim"/> marks data the window shows as it is (a log row),
/// not a label of its own: such a text is never a missing translation. <see cref="Color"/> is the node's text colour and
/// <see cref="Opacity"/> its alpha times that of every ancestor (a dimmed control dims its label with it), 0..1 per channel,
/// null when not read. <see cref="Ellipsis"/>: the node shortens its text itself, so <see cref="Text"/> is what is left of it and
/// <see cref="Overflows"/> never fires. <see cref="Clip"/>: the area the clipping ancestors show, null without one.
/// <see cref="DrawX"/>: where the drawn text starts (alignment inside its node), null = at <see cref="ScreenX"/>.
/// </summary>
public sealed record OwnedWindowText(string Text, float NodeWidth, float DrawWidth, bool Wraps, float ScreenX = 0, float ScreenY = 0,
    float NodeHeight = 0, float DrawHeight = 0, bool InClip = true, bool Verbatim = false,
    Vector4? Color = null, float? Opacity = null, bool Ellipsis = false, ProbeRect? Clip = null, float? DrawX = null)
{
    /// <summary>A single-line text that needs more room than its node gives it (1 px slack for rounding).</summary>
    public bool Overflows => !Wraps && NodeWidth > 0 && DrawWidth > NodeWidth + ProbeGeometry.Slack;

    /// <summary>A wrapping text whose lines need more height than its node gives it (1 px slack).</summary>
    public bool CutVertically => Wraps && NodeHeight > 0 && DrawHeight > NodeHeight + ProbeGeometry.Slack;

    /// <summary>The area the text takes on the screen: the larger of node and drawn size per axis.</summary>
    public ProbeRect Rect => new(ScreenX, ScreenY, Math.Max(NodeWidth, DrawWidth), Math.Max(NodeHeight, DrawHeight));

    /// <summary>The columns the letters take, at the height of <see cref="Rect"/>: a node is often wider than its text.</summary>
    public ProbeRect DrawnRect => new(DrawX ?? ScreenX, ScreenY, DrawWidth, Math.Max(NodeHeight, DrawHeight));
}

/// <summary>An axis-aligned screen rectangle in pixels.</summary>
public readonly record struct ProbeRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
}

/// <summary>
/// The pure geometry behind <see cref="OwnedWindowText"/> (the ATK walk only reads node fields and calls these):
/// scaling node sizes into screen pixels, intersecting clip areas down the node tree, and the inside test.
/// </summary>
public static class ProbeGeometry
{
    /// <summary>Rounding slack in pixels for every size comparison.</summary>
    public const float Slack = 1f;

    /// <summary>A node rect on the screen: the position is already in screen pixels, the size is scaled.</summary>
    public static ProbeRect NodeRect(float screenX, float screenY, float width, float height, float scale) =>
        new(screenX, screenY, width * scale, height * scale);

    /// <summary>
    /// A text node as the probe reports it: node and drawn sizes scaled like <see cref="NodeRect"/>, <c>InClip</c> judged
    /// against <paramref name="clip"/>. <paramref name="alignment"/>: the share of the free width left of the drawn text
    /// (0 left, 0.5 centred, 1 right).
    /// </summary>
    public static OwnedWindowText Text(string text, float screenX, float screenY, float nodeWidth, float nodeHeight,
        float drawWidth, float drawHeight, bool wraps, float scale, ProbeRect? clip, float alignment = 0)
    {
        var node = NodeRect(screenX, screenY, nodeWidth, nodeHeight, scale);
        var drawn = NodeRect(screenX, screenY, drawWidth, drawHeight, scale);
        var item = new OwnedWindowText(text, node.Width, drawn.Width, wraps, screenX, screenY, node.Height, drawn.Height);
        return item with { InClip = Inside(item.Rect, clip), Clip = clip, DrawX = screenX + (node.Width - drawn.Width) * alignment };
    }

    /// <summary>A node's opacity on the screen: its own alpha byte on top of what its ancestors leave (0..1).</summary>
    public static float Opacity(float ancestors, byte alpha) => ancestors * alpha / 255f;

    /// <summary>A game colour (one byte per channel) as 0..1 per channel.</summary>
    public static Vector4 Color(byte r, byte g, byte b, byte a) => new Vector4(r, g, b, a) / 255f;

    /// <summary>The area both clips show; null for "no clip yet". Disjoint clips give an empty rect.</summary>
    public static ProbeRect? Intersect(ProbeRect? clip, ProbeRect next)
    {
        if (clip is not { } c) return next;
        var x = Math.Max(c.X, next.X);
        var y = Math.Max(c.Y, next.Y);
        var right = Math.Min(c.Right, next.Right);
        var bottom = Math.Min(c.Bottom, next.Bottom);
        return new ProbeRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    /// <summary>True when <paramref name="inner"/> lies inside <paramref name="clip"/> (1 px slack); no clip = inside.</summary>
    public static bool Inside(ProbeRect inner, ProbeRect? clip) =>
        clip is not { } c
        || (inner.X >= c.X - Slack && inner.Y >= c.Y - Slack && inner.Right <= c.Right + Slack && inner.Bottom <= c.Bottom + Slack);

    /// <summary>The smallest rect around both.</summary>
    public static ProbeRect Union(ProbeRect a, ProbeRect b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        return new ProbeRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    /// <summary>True when the two rects share more than the slack on both axes.</summary>
    public static bool Overlap(ProbeRect a, ProbeRect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > Slack && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > Slack;
}

/// <summary>
/// The own scale factor of a window. <c>AtkUnitBase.Scale</c> includes the game's global UI scale, the argument of
/// <c>SetScale</c> does not; the own factor is what <c>SetScale</c> takes.
/// </summary>
public static class OwnedWindowScale
{
    /// <summary>The range KamiToolKit clamps a saved factor to when the window opens.</summary>
    public const float Min = 0.25f;
    public const float Max = 6f;
    private const float Tolerance = 0.01f;

    /// <summary>The own factor of an addon that reads <paramref name="addonScale"/>; an unknown global scale counts as 1.</summary>
    public static float Own(float addonScale, float globalScale) => globalScale > 0 ? addonScale / globalScale : addonScale;

    public static bool Same(float a, float b) => Math.Abs(a - b) <= Tolerance;

    /// <summary>Why the factor must not be set, null when it may.</summary>
    public static string? Problem(float factor) => factor is >= Min and <= Max
        ? null
        : string.Create(CultureInfo.InvariantCulture, $"scale {factor} is outside {Min} to {Max}");
}

/// <summary>Names of the toolbar controls in <see cref="TalkDialogueState.Controls"/>.</summary>
public static class TalkControls
{
    public const string AutoAdvance = "auto-advance";
    public const string Mute = "mute";
    public const string Voice = DropDownNames.TalkVoice;
}

/// <summary>A named screen rectangle: a toolbar control, or an option of the voice dropdown by its full label.</summary>
public sealed record TalkRect(string Name, ProbeRect Rect);

/// <summary>
/// The open dialogue (probe <see cref="OwnedWindowProbeKind.Dialogue"/>); every rect in screen pixels, <see cref="Screen"/> = the
/// screen's size. <see cref="Toolbar"/> covers the row and its background and is null while the row is switched off, then
/// <see cref="Controls"/> is empty too. The controls (<see cref="TalkControls"/>) have a rect whenever the row is shown, dimmed
/// ones included; <see cref="Options"/> have one ONLY while the voice dropdown is open, and only those its list draws now,
/// top to bottom. The game computes positions when it draws: read them at least one frame after the dropdown was opened.
/// </summary>
public sealed record TalkDialogueState(bool Visible, string Speaker, string Text, Vector2 Screen, ProbeRect? Talk, ProbeRect? Toolbar,
    IReadOnlyList<TalkRect> Controls, IReadOnlyList<TalkRect> Options)
{
    /// <summary>No Talk addon, or a hidden one (which keeps its last text).</summary>
    public static readonly TalkDialogueState None = new(false, "", "", default, null, null, [], []);

    public ProbeRect? Control(string name) => RectOf(Controls, name);

    /// <summary>The rect of the option with that full label; null when it is not drawn (scrolled away, dropdown closed).</summary>
    public ProbeRect? Option(string label) => RectOf(Options, label);

    private static ProbeRect? RectOf(IReadOnlyList<TalkRect> rects, string name) =>
        rects.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal))?.Rect;

    /// <summary>
    /// The labels of the rows an open list draws. The list shows a run of <paramref name="labels"/> and shortens long ones
    /// itself, so the run is found by all <paramref name="drawn"/> rows together. No or more than one fitting run = empty,
    /// never a guess.
    /// </summary>
    public static IReadOnlyList<TalkRect> DrawnOptions(IReadOnlyList<string> labels, IEnumerable<OwnedWindowText> drawn)
    {
        var rows = drawn.OrderBy(t => t.ScreenY).ToList();
        if (rows.Count == 0 || rows.Count > labels.Count) return [];
        var starts = Enumerable.Range(0, labels.Count - rows.Count + 1)
            .Where(start => rows.Select((row, i) => ShowsLabel(row.Text, labels[start + i])).All(fits => fits))
            .Take(2).ToList();
        return starts.Count == 1
            ? rows.Select((row, i) => new TalkRect(labels[starts[0] + i], new ProbeRect(row.ScreenX, row.ScreenY, row.NodeWidth, row.NodeHeight))).ToList()
            : [];
    }

    private static bool ShowsLabel(string shown, string label) =>
        shown == label.Trim() || E2eUiChecks.EllipsisStem(shown) is { } stem && label.Trim().StartsWith(stem, StringComparison.Ordinal);
}

/// <summary>
/// One own window as the game draws it. Position and size in screen pixels (size scaled). <see cref="Title"/> is set once
/// when the window is built (plugin load), so it keeps the client language under <c>Loc.Override</c>.
/// </summary>
public sealed record OwnedWindowState(string Id, bool IsOpen, bool Alive, Vector2 Position, Vector2 Size,
    Vector2 Screen, IReadOnlyList<OwnedWindowText> Texts, string Title = "")
{
    /// <summary>Share of the window's width (X) and height (Y) that lies on the screen, 0..1 each.</summary>
    public Vector2 VisibleFraction => VisibleShare(Position, Size, Screen);

    internal static Vector2 VisibleShare(Vector2 position, Vector2 size, Vector2 screen)
    {
        static float Axis(float start, float length, float screenLength)
        {
            if (length <= 0) return 0;
            var visible = Math.Min(start + length, screenLength) - Math.Max(start, 0);
            return Math.Clamp(visible / length, 0, 1);
        }
        return new Vector2(Axis(position.X, size.X, screen.X), Axis(position.Y, size.Y, screen.Y));
    }

    /// <summary>True when one visible text node shows exactly <paramref name="text"/>.</summary>
    public bool Shows(string text) => Texts.Any(t => string.Equals(t.Text, text, StringComparison.Ordinal));
}

/// <summary>
/// A request to the window manager, handled synchronously on the framework thread by
/// <see cref="IOwnedWindowsService.Probe"/>: the caller reads the result fields right after the call.
/// </summary>
public sealed class OwnedWindowsProbe
{
    public OwnedWindowsProbe(OwnedWindowProbeKind kind, string? windowId = null, Vector2 position = default, string? step = null,
        float? scale = null)
    {
        Kind = kind;
        WindowId = windowId;
        Position = position;
        Step = step;
        Scale = scale;
    }

    public OwnedWindowProbeKind Kind { get; }
    public string? WindowId { get; }
    public Vector2 Position { get; }
    public string? Step { get; }

    /// <summary>Probe <see cref="OwnedWindowProbeKind.Scale"/>: the wanted own factor (<see cref="OwnedWindowScale"/>), null = only read.</summary>
    public float? Scale { get; }

    /// <summary>Set by the handler. False = nobody handled the probe (no window manager).</summary>
    public bool Handled { get; set; }

    /// <summary>Why the probe could not be done (unknown window, unknown step, window closed …), null when it was.</summary>
    public string? Error { get; set; }

    public IReadOnlyList<OwnedWindowState> Windows { get; set; } = [];
    public IReadOnlyList<string> Steps { get; set; } = [];
    public IReadOnlyList<OwnedWindowControl> Controls { get; set; } = [];

    /// <summary>Probe <see cref="OwnedWindowProbeKind.DropDowns"/>, <c>Close</c>, <c>CloseCallback</c>: the window's dropdown state.</summary>
    public OwnedWindowDropDowns? DropDowns { get; set; }

    /// <summary>Probe <see cref="OwnedWindowProbeKind.Dialogue"/>: <see cref="TalkDialogueState.None"/> without a shown dialogue.</summary>
    public TalkDialogueState? Dialogue { get; set; }

    /// <summary>Probe <see cref="OwnedWindowProbeKind.Scale"/>: the own factor before the probe.</summary>
    public float? FormerScale { get; set; }

    /// <summary>Probe <see cref="OwnedWindowProbeKind.SweepSteps"/>: the declared dropdown cases.</summary>
    public IReadOnlyList<OwnedWindowDropDownCase> DropDownCases { get; set; } = [];

    /// <summary>Probe <see cref="OwnedWindowProbeKind.SweepSteps"/>: registered dropdowns not shown now; never in <see cref="Steps"/>.</summary>
    public IReadOnlyList<OwnedWindowDropDownSkip> Skips { get; set; } = [];
}
