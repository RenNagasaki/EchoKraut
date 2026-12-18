using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Echokraut.DataClasses;
using Echokraut.Services;
using Echokraut.Windows.Native;

namespace Echokraut.Tests.SelfTest.E2e;

/// <summary>
/// The main window's Voices tab list and voice page as the E2E sees them: the recycled list (search by name, rows sorted
/// by name with the narrator mark), the voice page (header, position, previous/next wrapping over the keys of the moment it
/// opened, Back to the same first row, read-only fields, the sample button) and the stage actions open + set (random,
/// narrator). The voices are the test's DB oracle and the set action writes into them. The fault fields break one rule
/// each. Texts are English, written out here.
/// </summary>
internal sealed class FakeVoicesTab
{
    private readonly FakeWindows.Window _window;
    private readonly Configuration _config;
    private readonly Func<IReadOnlyList<EchokrautVoice>> _voices;
    /// <summary>Selects the Voices tab and hides the voice sources page; the shown voice stays.</summary>
    private readonly Action _showList;
    private readonly Func<bool> _liveGen;
    private List<string> _pageKeys = [];
    private readonly Dictionary<string, bool> _randomShown = new(StringComparer.OrdinalIgnoreCase);

    public readonly FakeWindows.FakeList List;
    public string Search = "";
    public string? PageKey;
    /// <summary>Every set action the page took: (key, field=value).</summary>
    public readonly List<(string Key, string Arg)> Sets = [];

    public bool WrongPosition;
    public bool NoWrap;
    public bool BackToTop;
    public bool RandomNotStored;
    public bool NoNarratorMark;
    public bool SampleAlwaysEnabled;
    /// <summary>Runs after each set action (a test that breaks something mid-part).</summary>
    public Action<string>? AfterSet;

    public FakeVoicesTab(FakeWindows.Window window, Configuration config, Func<IReadOnlyList<EchokrautVoice>> voices,
        Action showList, Func<bool> liveGen)
    {
        _window = window;
        _config = config;
        _voices = voices;
        _showList = showList;
        _liveGen = liveGen;
        List = window.List(NativeConfigWindow.VoicesListName, 0, 10);
        List.CountOf = () => Filtered().Count;
        window.Steps[$"list:{NativeConfigWindow.VoicesListName}:end"] = () => { ShowList(); List.ScrollTo(int.MaxValue); };
        window.Steps[$"list:{NativeConfigWindow.VoicesListName}:start"] = () => { ShowList(); List.ScrollTo(0); };
        window.Guarded[NativeConfigWindow.VoicePageStep] = ShowPage;
        window.Guarded[NativeConfigWindow.VoiceBackStep] = Back;
        window.Guarded[NativeConfigWindow.VoicePreviousStep] = () => Neighbor(-1);
        window.Guarded[NativeConfigWindow.VoiceNextStep] = () => Neighbor(1);

        window.Commands.TryGetValue("type", out var otherType);
        window.Commands["type"] = arg =>
        {
            var prefix = NativeConfigWindow.VoiceSearchControl + "=";
            if (!arg.StartsWith(prefix, StringComparison.Ordinal)) return otherType?.Invoke(arg) ?? false;
            ShowList();
            Search = arg[prefix.Length..];
            List.ScrollTo(0);
            return true;
        };
        window.Commands[OwnedWindowActions.VoicePageOpenPrefix] = Open;
        window.Commands[OwnedWindowActions.VoicePageSetPrefix] = Set;

        window.Extra.Add(() => ReadOnly(NativeConfigWindow.VoicePageHeaderControl, Label));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.VoicePagePositionControl, _ => Position()));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.VoicePageKeyControl, v => v.BackendVoice));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.VoicePageRandomControl,
            v => (_randomShown.TryGetValue(v.BackendVoice, out var shown) ? shown : v.UseAsRandom) ? "on" : "off"));
        window.Extra.Add(() => ReadOnly(NativeConfigWindow.VoicePageNarratorControl,
            v => string.Equals(_config.NarratorVoice, v.BackendVoice, StringComparison.OrdinalIgnoreCase) ? "on" : "off"));
        window.Extra.Add(() => new OwnedWindowControl(NativeConfigWindow.VoiceSampleControl, OwnedWindowControlKind.Button, [],
            "Play voice sample", 0, 1, SampleAlwaysEnabled || _liveGen() && PageKey != null ? 1 : 0));

        var previousOpen = window.OnOpen;
        window.OnOpen = () =>
        {
            previousOpen?.Invoke();
            PageKey = null;
            Search = "";
            List.First = 0;
            _randomShown.Clear();
        };
    }

    private List<EchokrautVoice> Sorted() => _voices().OrderBy(v => v.VoiceName).ToList();

    public List<EchokrautVoice> Filtered() =>
        Sorted().Where(v => Search.Length == 0 || v.VoiceName.Contains(Search, StringComparison.OrdinalIgnoreCase)).ToList();

    private EchokrautVoice? Voice(string? key) =>
        key == null ? null : _voices().FirstOrDefault(v => string.Equals(v.BackendVoice, key, StringComparison.OrdinalIgnoreCase));

    private string NarratorKey() =>
        (_voices().FirstOrDefault(v => v.IsEnabled && string.Equals(v.BackendVoice, _config.NarratorVoice, StringComparison.OrdinalIgnoreCase))
         ?? _voices().FirstOrDefault(v => v.IsDefault))?.BackendVoice ?? "";

    public string Label(EchokrautVoice voice) =>
        !NoNarratorMark && voice.BackendVoice == NarratorKey() ? $"{voice.VoiceName} (Narrator)" : voice.VoiceName;

    private string Position()
    {
        var index = _pageKeys.IndexOf(PageKey!);
        return string.Create(CultureInfo.InvariantCulture, $"{(WrongPosition ? index : index + 1)} / {_pageKeys.Count}");
    }

    private void ShowList()
    {
        _showList();
        PageKey = null;
    }

    private bool ShowPage()
    {
        _showList();
        if (PageKey != null) return true;
        var rows = Filtered();
        if (rows.Count == 0) return false;
        PageKey = rows[0].BackendVoice;
        _pageKeys = rows.Select(v => v.BackendVoice).ToList();
        return true;
    }

    private bool Open(string key)
    {
        if (Voice(key) is not { } voice) return false;
        _showList();
        Search = "";
        PageKey = voice.BackendVoice;
        _pageKeys = Sorted().Select(v => v.BackendVoice).ToList();
        return true;
    }

    private bool Back()
    {
        if (!ShowPage()) return false;
        PageKey = null;
        if (BackToTop) List.First = 0;
        return true;
    }

    private bool Neighbor(int delta)
    {
        if (!ShowPage()) return false;
        var index = _pageKeys.IndexOf(PageKey!);
        var next = NoWrap ? Math.Clamp(index + delta, 0, _pageKeys.Count - 1) : ((index + delta) % _pageKeys.Count + _pageKeys.Count) % _pageKeys.Count;
        PageKey = _pageKeys[next];
        return true;
    }

    private bool Set(string arg)
    {
        var split = arg.IndexOf('=');
        if (Voice(PageKey) is not { } voice || split <= 0 || !bool.TryParse(arg[(split + 1)..], out var on)) return false;
        switch (arg[..split])
        {
            case "random":
                _randomShown[voice.BackendVoice] = on;
                if (!RandomNotStored) voice.UseAsRandom = on;
                break;
            case "narrator":
                if (on) _config.NarratorVoice = voice.BackendVoice;
                else if (string.Equals(_config.NarratorVoice, voice.BackendVoice, StringComparison.OrdinalIgnoreCase)) _config.NarratorVoice = "";
                break;
            default:
                return false;
        }
        Sets.Add((voice.BackendVoice, arg));
        AfterSet?.Invoke(arg);
        return true;
    }

    private OwnedWindowControl ReadOnly(string name, Func<EchokrautVoice, string> shown)
    {
        var voice = Voice(PageKey);
        return new(name, OwnedWindowControlKind.Button, [], voice == null ? null : shown(voice), 0, 1, voice == null ? 0 : 1);
    }

    /// <summary>What the tab draws at the list or page level.</summary>
    public List<string> Texts()
    {
        if (Voice(PageKey) is { } voice)
            return ["Back", "<", Label(voice), ">", Position(), "Enabled", "Use as random voice", "Use as narrator voice", "Play voice sample"];
        return ["Search...", "Voice sources", "En", "Voice Name", "Note", "Volume",
            .. Filtered().Skip(List.First).Take(List.Visible).Select(Label)];
    }
}
