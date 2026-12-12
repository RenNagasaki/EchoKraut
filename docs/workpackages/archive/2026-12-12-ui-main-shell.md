# UI redesign wave 3: main window shell (Home, target tab set, rerouted commands)

Implementation plan: [2026-12-12-ui-main-shell](../plans/2026-12-12-ui-main-shell.md)

## Goal

Turn the configuration window into the main window "Echokraut" of the redesign proposal
(`.claude/ui-redesign/echokraut-ui-structure-proposal.md`, wave 3) with the final top tab set
**Home · Characters · Voices · Engine · Settings (+ Developer)**, a Home page as the landing page, and the
commands rerouted to it. Later waves (4-6) only replace tab content; the shell, the entry points and the
tab set stay as built here. Design reference: Claude Design "Echokraut UI Redesign", screens Main
(Home) and TabBar.

## Starting point

- Waves 1 (developer mode, a599ac3) and 2 (Settings overview with section pages, Backend top tab, one 3D
  slider, 70376b2) are on `main`.
- Plan `2026-12-12-e2e-focus-crash` (stale focus entry after an own window is destroyed and another opens) is
  approved and open; this plan depends on it (decided 2026-12-12): it is merged first, and the NPC Edit
  opener built here reuses its focus guard / close path.
- `NativeConfigWindow` (title "Configuration", id `OwnedWindowIds.Config`, 970x650) has the top tabs
  Settings, Backend, Voices, Phonetics (both live generation only), Logs (developer mode only), from
  `DeveloperModeView.TopTabs`. Its bottom row holds two icon buttons: Voice Clip Manager and Game Data Tools
  (gear, developer mode, disabled without live generation). `OnSetup` always ends on panel 0 (Settings).
- The Settings overview starts with the Enabled checkbox + global volume slider; its last section is Help
  (command list + Discord button). The Settings section "Developer" holds the developer-mode checkbox.
- Several files gate on literal tab indices (`NativeConfigWindow.Phonetics.cs` `_activeTopTab != 2`,
  `.Logs.cs` `3`, `.VoiceSelection.cs`/`.GameVoice.cs` `1`, `.E2eSweep.cs` `SelectTop(3, ...)`).
- `/ek`, `/echokraut` and Dalamud's main UI open the Voice Clip Manager; `/ekconfig` and Dalamud's settings
  open the configuration window; `CommandService` diverts to the first-time wizard while `FirstTime` is set.
  The Talk toolbar button opens the Voice Clip Manager.
- The NPC Edit popup is created, owned and disposed by `NativeVoiceClipManagerWindow`.
- The VCM footer shows the backend reachability ("Backend: online/offline/checking...", "Audio Files Only";
  checking and online green, offline red, audio files only grey), computed inline in `UpdateStatusBar`, which
  also kicks `IsBackendReachableAsync` when nothing is cached.
- The changelog window lists only entries newer than `LastSeenChangelogVersion` ("No changelog available."
  otherwise).
- `IAudioPlaybackService.CurrentMessageChanged` fires for live lines, VCM replays/regenerations (they carry
  the clip's original `TextSource`), voice previews (`TextSource.VoiceTest`, synthetic speaker) and self-test
  lines.

## Scope

1. **Main window**: the config window is titled "Echokraut". Class, partial files and the window id
   `OwnedWindowIds.Config` stay. In code the Engine tab keeps its `Backend*` names (`BackendTab`,
   `_backendPanel`, `E2eBackendTab`), the pronunciation list keeps its `Phonetics*` names; Windows/CLAUDE.md
   states both once.
2. **Tab set** (one rule in `DeveloperModeView`): Home, Characters, Voices (live generation only), Engine,
   Settings, plus Developer when developer mode is on. Phonetics is no longer a top tab. Backend is shown as
   "Engine" (content unchanged, wave 6 reworks it); Logs becomes "Developer". A vanished active tab snaps
   back to Home. The Settings section "Developer" is relabelled "Developer mode" (no two "Developer" buttons).
3. **Opening at a tab**: the window remembers a pending tab; `OnSetup` starts on it (default Home) so radio and
   panel always agree. Openers:

   | Opener | Tab | Settings page |
   |---|---|---|
   | `/ek`, `/echokraut`, Dalamud main UI | Home | unchanged |
   | `/ekconfig`, Dalamud settings | Settings | overview |
   | Wizard completion | Home | unchanged |
   | VCM config button | Settings | overview |
   | Game Data Tools config button | Home | unchanged |
   | E2E probe `Open` | Home | unchanged |
   | Manual tab click | that tab | Settings keeps the last page (as today) |

   Command rule (`MainWindowRoute`): window closed -> open at the target; open on another tab -> switch to the
   target; open on the target -> close. A command while the window is still finalizing its close counts as
   closed and opens it again through the same guarded path as any other open. The first-time diversion stays
   in `CommandService` (one owner).
4. **Home page** (design screen Main), in a scrolling panel:
   - Status section: "<engine> - <mode> - <state>" with a colored dot, a second line (TTS model, and the
     wrapper version label from `WrapperUpdatePolicy` for a local EchokrauTTS install; nothing for remote or
     AllTalk when unknown), Start/Stop, "Engine settings" (switches to the Engine tab).
     State text, color and Start/Stop availability come from `EngineStatusView`, shared with the VCM footer
     (its inline copy goes; texts and colors stay exactly as today). Start/Stop shows only for a local install
     of the active engine (EchokrauTTS: `LocalInstall`; AllTalk: `AlltalkLocalRows.HasInstall`) ; Start is disabled
     while installing or during a batch job, Stop while stopping (Stop stays usable during a batch, as on the
     Engine tab today; decided 2026-12-12). Start/Stop on both tabs go through one shared action
     (the Engine tab is rewired to it; no second copy of its guards). Whoever shows the status (Home, VCM)
     kicks `IsBackendReachableAsync` when nothing is cached, at most every 5 s.
   - Playback: Enabled checkbox, global volume slider (moved from the Settings overview).
   - What is voiced: Dialogue, Battle dialogue, NPC bubbles, Chat (the same config fields as `/ekt*`; Chat dims
     without live generation), plus "Details in Settings" (Settings overview).
   - Every checkbox bound to a config bool that also exists elsewhere (Home, Settings pages, `/ekt*` toggles)
     follows the config on change via one helper (`SetValueSilent` only when the value changed).
   - Last spoken line: name, race, gender, voice, one truncated line of text, "Edit this character". Only live
     game lines count (decided 2026-12-12): VCM replays and regenerations, voice previews, self-test lines
     and speakers without a name never replace it. A bubble speaker's internal "BB" name prefix is not shown.
     The line is kept while the window is closed and rendered on open. "Edit this character" re-resolves the
     NPC through `INpcDataService` at click time and opens the NPC Edit popup; it is dimmed when no line exists
     or the character is gone (e.g. after a reset). Empty-state text before the first line.
   - Footer: version, "What's new", "Discord", one command hint line ("/ek opens this window - /ekt toggles
     voicing"). Replaces the Help section of Settings.
5. **What's new** (decided 2026-12-12): opens the changelog window with the installed version's entry plus
   any unseen ones, without the "I've read it" bookkeeping (`LastSeenChangelogVersion` unchanged). The
   update popup after a new version behaves as today.
6. **Characters tab** (placeholder until wave 4): one explanatory line and "Open Voice Clip Manager".
7. **Developer tab**: today's Logs content (sub-tabs stay; the source dropdown of the proposal is a later wave)
   plus a row with "Game Data Tools" (disabled without live generation, as the gear today) and "Game voice
   characters". The bottom icon row (VCM + gear) is removed and its strip goes to the content.
8. **Pronunciation list in Settings > Text**: button "Pronunciation list" on the Text page opens the drill-down
   page `pronunciation` (header title "Pronunciation list", Back returns to Text, no previous/next) with
   today's phonetics list, filter and add rows (the recycled list stays a top-level node placed below the page
   header). Not an overview row, not in previous/next. Without live generation the button is hidden and an open
   pronunciation page falls back to the overview. All literal tab indices are replaced by the
   `DeveloperModeView` constants.
9. **Settings overview**: no Enabled/volume row, no Help section.
10. **NPC Edit owner**: `NativeWindowManager` owns the popup (one construction site, `OpenNpcEdit(npc, onEdited)`),
    disposes the previous one as today, lists it in `OwnedWindows()`, closes and disposes it in its own
    `Dispose`; the VCM and Home call it.
11. **E2E**: sweep steps, controls, probe and stage `ui` follow the new shell; step ids are renamed consistently
    (`backend` -> `engine`, `logs` -> `developer`); `ui:panel-ends` covers Home, Characters, Developer and the
    pronunciation page; the language round visits Home, Characters and Developer.
12. **Localization**: every new string in EN/DE/FR/JA; keys no code uses any more are deleted (keep "Backend"
    and "Open Game Data Tools window", still used); the duplicate "Open Voice Clip Manager" entry in `Loc.cs`
    is reduced to one. `DeveloperModeView.CheckboxHint` names the Developer tab, `GameDataToolsChatLine` the
    "Developer mode" section; the wizard finish text names the Echokraut window.
13. **Design**: screens Main, TabBar and Settings updated in step (design-cli).
14. **Changelog** v0.20.0.x (EN/DE) entry for the main window; `Testing/checklist.json` items for the changed
    entry points and tabs.

## Out of scope

- Waves 4-6: Characters page, Voices drill-down and voice sources section, Engine page aligned with the
  wizard; embedding Game Data Tools or the game-voice characters list into the Developer tab; the Logs source
  dropdown.
- Rerouting `/ekdata` and the Talk toolbar button (they follow when their targets are embedded).
- The focus guard itself (plan `2026-12-12-e2e-focus-crash`), the ReSetVoiceRaces log flood.
- Renaming `NativeConfigWindow`, `OwnedWindowIds.Config` or the `Backend*`/`Phonetics*` code names.

## Acceptance criteria

- [x] Window title "Echokraut"; tabs Home, Characters, Voices, Engine, Settings (+ Developer in developer mode);
      no Phonetics, Backend or Logs tab label (unit test on the tab rule, E2E text check).
- [x] Without live generation the tabs are Home, Characters, Engine, Settings (+ Developer); a vanished active
      tab snaps back to Home (unit test + E2E mode switch).
- [x] Opening the closed window by every opener of the table in scope 3 shows the radio and the panel of the
      same, expected tab (`MainWindowRoute` unit tests; E2E commands part: `/ek` -> Home, `/ekconfig` while open
      on Home -> Settings overview and still open, `/ekconfig` again -> closed).
- [x] Home shows status section, Playback, What is voiced, Last spoken line and footer; E2E `ui:panel-ends`
      reaches the footer, the sweep switches tabs through "Engine settings" and "Details in Settings", the
      controls part moves `global-volume` on Home.
- [x] `EngineStatusView` drives Home and the VCM footer, the VCM's inline copy is gone; unit tests pin text and
      color for audio files only, reachable true/false/unknown, and Start/Stop visibility/enabled for local
      installed/not installed, installing, starting, running, stopping, batch (Stop stays usable), remote.
- [x] Start/Stop on Home and on the Engine tab call one shared dispatcher; its guards live only in
      `EngineStatusView` (grep: no `StartInstance`/`StopInstance` call in the builders or the window).
- [x] Last spoken line ignores VCM replays/regenerations, voice previews, self-test lines and nameless
      speakers; hides the bubble prefix; survives a close/reopen; "Edit this character" opens NPC Edit for
      the re-resolved NPC and is dimmed without a line or after the NPC is gone (unit tests).
- [x] Home, Settings pages and `/ekt*` keep the shared checkboxes in step (unit test of the change helper; E2E:
      a toggle command while Home is shown flips the Home checkbox).
- [x] NPC Edit popup constructed in exactly one place, listed in `OwnedWindows()`, disposed by the manager.
- [x] "What's new" shows the installed version's changelog after all entries were marked seen, and does not
      change `LastSeenChangelogVersion` (`ChangelogService` unit test).
- [x] Characters tab opens the VCM; Developer tab shows the logs, opens Game Data Tools (disabled without live
      generation) and game-voice characters; the bottom icon row is gone.
- [x] Settings > Text > Pronunciation list shows the filled phonetics list with filter and add; Back returns to
      Text; no previous/next there; without live generation the button is hidden and an open page falls back to
      the overview (unit tests + E2E panel-ends).
- [x] Settings overview has no Enabled/volume row and no Help row; the section formerly "Developer" reads
      "Developer mode".
- [x] No literal top-tab index left in `NativeConfigWindow*.cs` (grep).
- [x] Every new string has DE/FR/JA; unused keys deleted; one "Open Voice Clip Manager" entry.
- [x] E2E stage `ui` green on the gaming PC (game-voice stage handled by the focus-crash plan).
- [x] Claude Design screens Main, TabBar, Settings updated and `design-cli synced` run after the last UI change.
- [x] Changelog v0.20.0.x EN/DE entry and `Testing/checklist.json` items (`inst-cmd`, `ui-phonetics-scroll`,
      `ui-lists-tabs-click`, `ui-reopen-lists` and new ones) updated, ids unchanged, `"new": true` set.
- [x] `VERIFY_LEVEL=quick node .claude/verify.js` green on the final plan tree.

## Post-merge checks

- One full `node .claude/verify.js` on `main` in the main checkout before the developer pushes (no CI marker).

## Open questions

None.
