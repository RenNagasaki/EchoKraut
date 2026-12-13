using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Echokraut.DataClasses;
using Echokraut.Enums;
using Echokraut.Helper.Functional;
using Echokraut.Localization;
using Echotools.UI.Nodes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Nodes.ComponentNode;

using static Echokraut.Windows.Native.NativeNodeFactory;
namespace Echokraut.Windows.Native;

/// <summary>
/// The Voices tab, level 2: one voice's page. Every change is stored at once through
/// <see cref="Services.IVoiceEditService"/> (volume and note after a trailing debounce, flushed before the shown voice
/// changes); after every stored change the page refills all controls silently from the stored voice. The page holds
/// the voice key and a key snapshot of the list for previous/next, never voice objects; a voice that is gone returns
/// the tab to the list.
/// </summary>
public sealed unsafe partial class NativeConfigWindow
{
    private const float VoicePageLeftWidth = 320f;
    private const int VoicePageRaceColumns = 3;
    private const float VoicePageRaceRowHeight = 26f;

    private TextButtonNode? _vpgBackButton;
    private TextButtonNode? _vpgPrevButton;
    private TextButtonNode? _vpgNextButton;
    private TextNode? _vpgHeaderText;
    private TextNode? _vpgPositionText;
    private CheckboxNode? _vpgEnabledCheck;
    private CheckboxNode? _vpgRandomCheck;
    private CheckboxNode? _vpgNarratorCheck;
    private CheckboxNode? _vpgAdultCheck;
    private CheckboxNode? _vpgChildCheck;
    private CheckboxNode? _vpgElderCheck;
    private TextInputNode? _vpgNoteInput;
    private TextNode? _vpgVolumeLabel;
    private SliderNode? _vpgVolumeSlider;
    private TextNode? _vpgVolumeText;
    private VoiceSampleButton? _vpgSample;
    private ScrollingListNode? _vpgRightPanel;
    private CheckboxNode?[] _vpgGenderChecks = [];
    private CheckboxNode? _vpgAllRacesCheck;
    private CheckboxNode?[] _vpgRaceChecks = [];

    private string? _vpgKey;
    private IReadOnlyList<string> _vpgKeys = [];
    private bool _vpgStale;
    private int? _vpgNavDelta;
    private bool _vpgBackRequested;

    private string? _vpgHeaderFull;
    private string? _vpgHeaderShown;
    private string? _vpgPositionShown;
    private bool? _vpgShownEnabled;
    private bool? _vpgShownRandom;
    private bool? _vpgShownNarrator;
    private bool? _vpgShownAdult;
    private bool? _vpgShownChild;
    private bool? _vpgShownElder;
    private bool? _vpgShownAllRaces;
    private bool?[] _vpgShownGenders = new bool?[Constants.GENDERLIST.Count];
    private bool?[] _vpgShownRaces = new bool?[Constants.RACELIST.Count];
    private string? _vpgShownNote;
    private int? _vpgShownVolume;

    /// <summary>The shown voice's key, or null when the voice page is not shown (E2E reads and refuses through it).</summary>
    internal string? ShownVoiceKey => _vsSectionShown && _voicesLevel == VoicesLevel.Voice ? _vpgKey : null;

    // ── Setup ────────────────────────────────────────────────────────────────

    private void SetupVoicePage()
    {
        var x = _topContentPos.X;
        var y = _topContentPos.Y;
        var w = _contentWidth;
        var bottom = _topContentPos.Y + _topContentSize.Y;

        _vpgBackButton = Button(Loc.S("Back"), 80, OnVoicePageBackClick);
        _vpgBackButton.Position = new Vector2(x, y);
        var cx = x + _vpgBackButton.Width + 8;
        _vpgPrevButton = new TextButtonNode
        {
            Size = new Vector2(PageNavButtonWidth, 24), Position = new Vector2(cx, y), String = "<",
            TextTooltip = Loc.S("Previous voice"), OnClick = OnVoicePagePreviousClick,
        };
        cx += PageNavButtonWidth + 8;
        var headerW = x + w - PagePositionWidth - 8 - PageNavButtonWidth - 8 - cx;
        _vpgHeaderText = Label(" ", headerW);
        _vpgHeaderText.AddTextFlags(TextFlags.Ellipsis);
        _vpgHeaderText.Position = new Vector2(cx, y + 3);
        cx += headerW + 8;
        _vpgNextButton = new TextButtonNode
        {
            Size = new Vector2(PageNavButtonWidth, 24), Position = new Vector2(cx, y), String = ">",
            TextTooltip = Loc.S("Next voice"), OnClick = OnVoicePageNextClick,
        };
        _vpgPositionText = Label(" ", PagePositionWidth);
        _vpgPositionText.AlignmentType = AlignmentType.Right;
        _vpgPositionText.Position = new Vector2(x + w - PagePositionWidth, y + 3);

        SetupVoicePageLeft(x, y + 36);
        var rightX = x + VoicePageLeftWidth + PageColumnGap;
        SetupVoicePageRight(rightX, y + 36, x + w - rightX, bottom - y - 36);
    }

    private void SetupVoicePageLeft(float x, float y)
    {
        CheckboxNode Row(string label, float rowY, Action<bool> onChange)
        {
            var check = WithLabelColor(Check(Loc.S(label), VoicePageLeftWidth, false, onChange));
            check.Position = new Vector2(x, rowY);
            return check;
        }

        _vpgEnabledCheck = Row("Enabled", y, OnVoicePageEnabled);
        _vpgRandomCheck = Row("Use as random NPC voice", y + 28, OnVoicePageRandom);
        _vpgNarratorCheck = Row("Use as narrator voice", y + 56, OnVoicePageNarrator);
        _vpgAdultCheck = Row("Adult Voice", y + 84, v => OnVoicePageBodyType(BodyType.Adult, v));
        _vpgChildCheck = Row("Child Voice", y + 112, v => OnVoicePageBodyType(BodyType.Child, v));
        _vpgElderCheck = Row("Elder Voice", y + 140, v => OnVoicePageBodyType(BodyType.Elder, v));

        _vpgNoteInput = Input(Loc.S("Note"), VoicePageLeftWidth, Services.VoiceEditService.MaxNoteLength, "", OnVoicePageNoteInput);
        _vpgNoteInput.Position = new Vector2(x, y + 172);

        _vpgVolumeLabel = Label(Loc.S("Volume"), VoicePageLeftWidth);
        _vpgVolumeLabel.Position = new Vector2(x, y + 208);
        // Range before OnValueUpdate: setting it later fires the handler with the clamped value.
        _vpgVolumeSlider = new SliderNode
        {
            Size = new Vector2(VoicePageLeftWidth - 60, 20), Position = new Vector2(x, y + 228), Range = 0..VoiceListView.SliderMax,
        };
        _vpgVolumeSlider.OnValueUpdate = OnVoicePageVolumeChanged;
        _vpgVolumeText = Label(" ", 54);
        _vpgVolumeText.Position = new Vector2(x + VoicePageLeftWidth - 54, y + 228);

        _vpgSample = new VoiceSampleButton(new VoiceSampleController(_voiceTest, _npcData, () => ShownVoiceKey), 160);
        _vpgSample.Node.Position = new Vector2(x, y + 260);
    }

    private void SetupVoicePageRight(float x, float y, float w, float h)
    {
        _vpgRightPanel = Panel(new Vector2(x, y), new Vector2(w, h));
        var cw = w - ScrollbarWidth;

        _vpgRightPanel.AddNode(SectionTitle(Loc.S("Allowed genders"), cw));
        _vpgGenderChecks = Constants.GENDERLIST.Select(gender =>
        {
            var g = gender;
            var check = WithLabelColor(Check(Loc.S(g.ToString()), cw, false, v => OnVoicePageGender(g, v)));
            _vpgRightPanel.AddNode(check);
            return (CheckboxNode?)check;
        }).ToArray();
        _vpgRightPanel.AddNode(Button(Loc.S("Reset genders"), 120, OnVoicePageResetGenders));
        _vpgRightPanel.AddNode(new HorizontalLineNode { Size = new Vector2(cw, 4) });

        _vpgRightPanel.AddNode(SectionTitle(Loc.S("Allowed races"), cw));
        _vpgAllRacesCheck = WithLabelColor(Check(Loc.S("All"), cw, false, OnVoicePageAllRaces));
        _vpgRightPanel.AddNode(_vpgAllRacesCheck);

        var races = Constants.RACELIST;
        var colW = cw / VoicePageRaceColumns;
        var rows = (int)Math.Ceiling(races.Count / (float)VoicePageRaceColumns);
        var grid = new SimpleComponentNode { Size = new Vector2(cw, rows * VoicePageRaceRowHeight) };
        _vpgRaceChecks = new CheckboxNode?[races.Count];
        for (var i = 0; i < races.Count; i++)
        {
            var race = races[i];
            var check = WithLabelColor(Check(Loc.S(race.ToString()), colW, false, v => OnVoicePageRace(race, v)));
            check.Position = new Vector2(i % VoicePageRaceColumns * colW, i / VoicePageRaceColumns * VoicePageRaceRowHeight);
            check.AttachNode(grid);
            _vpgRaceChecks[i] = check;
        }
        _vpgRightPanel.AddNode(grid);
        _vpgRightPanel.AddNode(Button(Loc.S("Reset races"), 120, OnVoicePageResetRaces));
    }

    private static TextNode SectionTitle(string text, float w) => new()
    {
        Size = new Vector2(w, 18),
        String = text,
        FontType = FontType.Axis,
        FontSize = 14,
        TextColor = LabelColor,
    };

    private IEnumerable<NodeBase> VoicePageNodes()
    {
        NodeBase?[] nodes =
        [
            _vpgBackButton, _vpgPrevButton, _vpgHeaderText, _vpgNextButton, _vpgPositionText,
            _vpgEnabledCheck, _vpgRandomCheck, _vpgNarratorCheck, _vpgAdultCheck, _vpgChildCheck, _vpgElderCheck,
            _vpgNoteInput, _vpgVolumeLabel, _vpgVolumeSlider, _vpgVolumeText, _vpgSample?.Node, _vpgRightPanel,
        ];
        return nodes.OfType<NodeBase>();
    }

    private void AddVoicePageNodes()
    {
        foreach (var node in VoicePageNodes()) AddNode(node);
    }

    private void ResetVoicePageState()
    {
        _vpgKey = null;
        _vpgKeys = [];
        _vpgNavDelta = null;
        _vpgBackRequested = false;
        ResetVoicePageMirror();
    }

    /// <summary>Forgets what the page controls show, so the next refill writes every control (new voice, new nodes).</summary>
    private void ResetVoicePageMirror()
    {
        _vpgStale = true;
        _vpgHeaderFull = null;
        _vpgHeaderShown = null;
        _vpgPositionShown = null;
        _vpgShownEnabled = null;
        _vpgShownRandom = null;
        _vpgShownNarrator = null;
        _vpgShownAdult = null;
        _vpgShownChild = null;
        _vpgShownElder = null;
        _vpgShownAllRaces = null;
        Array.Clear(_vpgShownGenders);
        Array.Clear(_vpgShownRaces);
        _vpgShownNote = null;
        _vpgShownVolume = null;
    }

    private void ApplyVoicePageVisibility(bool visible)
    {
        foreach (var node in VoicePageNodes()) SetVisible(node, visible);
        if (visible) _vpgStale = true;
    }

    private void MarkVoicePageStale() => _vpgStale = true;

    // ── Open, navigate ───────────────────────────────────────────────────────

    /// <summary>Shows the voice of <paramref name="key"/>; previous/next walk <paramref name="keys"/>. False when the voice is gone.</summary>
    private bool OpenVoicePage(string key, IReadOnlyList<string> keys)
    {
        FlushVoiceEdits();
        var voice = VoicePageView.Resolve(_npcData.GetEchokrautVoices(), key);
        if (voice == null) return false;
        var sameVoice = _voicesLevel == VoicesLevel.Voice && string.Equals(_vpgKey, voice.BackendVoice, StringComparison.OrdinalIgnoreCase);
        if (!sameVoice) _vpgSample?.StopIfOwn();
        if (_voicesLevel == VoicesLevel.List) _vsRestoreRow = _vsVoiceListView?.FirstVisible;
        _vpgKey = voice.BackendVoice;
        _vpgKeys = keys.ToList();
        ResetVoicePageMirror();
        if (!sameVoice && _vpgRightPanel != null) _vpgRightPanel.ScrollPosition = 0;
        if (_voicesLevel != VoicesLevel.Voice)
        {
            _voicesLevel = VoicesLevel.Voice;
            ApplyVoicesLevelVisibility();
        }
        return true;
    }

    private void ShowVoiceNeighbor(int delta)
    {
        if (VoicePageView.NeighborKey(_vpgKeys, _vpgKey, delta) is not { } next) return;
        if (!OpenVoicePage(next, _vpgKeys)) ShowVoicesList();
    }

    private void OnVoicePageBackClick() => _vpgBackRequested = true;

    private void OnVoicePagePreviousClick() => _vpgNavDelta = -1;

    private void OnVoicePageNextClick() => _vpgNavDelta = 1;

    // ── Immediate writes ─────────────────────────────────────────────────────

    /// <summary>Runs one setter for the shown voice; the page refills from the stored voice next frame.</summary>
    private void WriteVoicePage(Func<string, bool> write)
    {
        if (_vpgKey is not { } key) return;
        write(key);
        _vpgStale = true;
    }

    private void OnVoicePageEnabled(bool on)
    {
        _vpgShownEnabled = on;
        WriteVoicePage(k => _voiceEdit.SetEnabled(k, on));
    }

    private void OnVoicePageRandom(bool on)
    {
        _vpgShownRandom = on;
        WriteVoicePage(k => _voiceEdit.SetUseAsRandom(k, on));
    }

    private void OnVoicePageNarrator(bool on)
    {
        _vpgShownNarrator = on;
        WriteVoicePage(k => _voiceEdit.SetNarrator(k, on));
    }

    private void OnVoicePageBodyType(BodyType bodyType, bool on)
    {
        switch (bodyType)
        {
            case BodyType.Adult: _vpgShownAdult = on; break;
            case BodyType.Child: _vpgShownChild = on; break;
            case BodyType.Elder: _vpgShownElder = on; break;
        }
        WriteVoicePage(k => _voiceEdit.SetBodyType(k, bodyType, on));
    }

    private void OnVoicePageGender(Genders gender, bool on)
    {
        var index = Constants.GENDERLIST.IndexOf(gender);
        if (index >= 0) _vpgShownGenders[index] = on;
        WriteVoicePage(k => _voiceEdit.SetGenderAllowed(k, gender, on));
    }

    private void OnVoicePageRace(NpcRaces race, bool on)
    {
        var index = Constants.RACELIST.IndexOf(race);
        if (index >= 0) _vpgShownRaces[index] = on;
        WriteVoicePage(k => _voiceEdit.SetRaceAllowed(k, race, on));
    }

    private void OnVoicePageAllRaces(bool on)
    {
        _vpgShownAllRaces = on;
        WriteVoicePage(k => _voiceEdit.SetAllRaces(k, on));
    }

    private void OnVoicePageResetGenders() => WriteVoicePage(_voiceEdit.ResetGenders);

    private void OnVoicePageResetRaces() => WriteVoicePage(_voiceEdit.ResetRaces);

    private void OnVoicePageNoteInput(string text)
    {
        if (_vpgKey is not { } key) return;
        _vpgShownNote = text;
        if (_voiceNoteDebounce.Set(key, text) is { } other) _voiceEdit.SetNote(other.Key, other.Value);
    }

    private void OnVoicePageVolumeChanged(int percent)
    {
        if (_vpgKey is not { } key) return;
        _vpgShownVolume = percent;
        if (_vpgVolumeText != null) _vpgVolumeText.String = CharacterPageView.VolumeText(percent);
        SetPendingVolume(key, percent);
    }

    // ── Per frame ────────────────────────────────────────────────────────────

    private void UpdateVoicePage(bool liveGen)
    {
        if (_vpgBackRequested)
        {
            _vpgBackRequested = false;
            ShowVoicesList();
            return;
        }
        if (_vpgNavDelta is { } delta)
        {
            _vpgNavDelta = null;
            ShowVoiceNeighbor(delta);
            if (_voicesLevel != VoicesLevel.Voice) return;
        }
        if (_vpgStale)
        {
            _vpgStale = false;
            var voices = _npcData.GetEchokrautVoices();
            if (VoicePageView.Resolve(voices, _vpgKey) is not { } voice)
            {
                ShowVoicesList();
                return;
            }
            MirrorVoicePage(voice, NarratorKey(voices));
        }
        _vpgSample?.Update(liveGen);
    }

    /// <summary>Fills the page controls silently from the stored voice, each only when its value changed.</summary>
    private void MirrorVoicePage(EchokrautVoice voice, string narratorKey)
    {
        var key = voice.BackendVoice;
        _vpgHeaderFull = VoicePageView.HeaderText(voice, narratorKey, Loc.S("Narrator"));
        SetText(_vpgHeaderText, ref _vpgHeaderShown, OneLineText.Of(_vpgHeaderFull));
        SetText(_vpgPositionText, ref _vpgPositionShown,
            WrapNavigation.PositionText(VoicePageView.IndexOf(_vpgKeys, key), _vpgKeys.Count));

        SetCheck(_vpgEnabledCheck, ref _vpgShownEnabled, voice.IsEnabled);
        SetCheck(_vpgRandomCheck, ref _vpgShownRandom, voice.UseAsRandom);
        SetCheck(_vpgNarratorCheck, ref _vpgShownNarrator,
            string.Equals(_config.NarratorVoice, key, StringComparison.OrdinalIgnoreCase));
        SetCheck(_vpgAdultCheck, ref _vpgShownAdult, voice.IsAdultVoice);
        SetCheck(_vpgChildCheck, ref _vpgShownChild, voice.IsChildVoice);
        SetCheck(_vpgElderCheck, ref _vpgShownElder, voice.IsElderVoice);
        SetCheck(_vpgAllRacesCheck, ref _vpgShownAllRaces, VoicePageView.AllRaces(voice));
        for (var i = 0; i < _vpgGenderChecks.Length; i++)
            SetCheck(_vpgGenderChecks[i], ref _vpgShownGenders[i], voice.AllowedGenders.Contains(Constants.GENDERLIST[i]));
        for (var i = 0; i < _vpgRaceChecks.Length; i++)
            SetCheck(_vpgRaceChecks[i], ref _vpgShownRaces[i], voice.AllowedRaces.Contains(Constants.RACELIST[i]));

        var note = voice.Note ?? "";
        if (!_voiceNoteDebounce.IsPendingFor(key) && _vpgShownNote != note)
        {
            _vpgShownNote = note;
            _vpgNoteInput?.SetValueSilent(note);
        }
        var volume = VoiceListView.ToSlider(voice.Volume);
        if (!_voiceVolumeDebounce.IsPendingFor(key) && _vpgShownVolume != volume)
        {
            _vpgShownVolume = volume;
            _vpgVolumeSlider?.SetValueSilent(volume);
            if (_vpgVolumeText != null) _vpgVolumeText.String = CharacterPageView.VolumeText(volume);
        }
    }

    private static void SetCheck(CheckboxNode? node, ref bool? shown, bool value)
    {
        if (node == null || shown == value) return;
        shown = value;
        node.SetValueSilent(value);
    }
}
