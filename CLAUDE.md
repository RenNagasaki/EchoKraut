# Echokraut

FFXIV Dalamud plugin — NPC dialogue TTS via AllTalk_TTS.

## Build
`node .claude/verify.js` — builds (x64, user-local SDK) and runs all tests in the solution.
`verify.js` is gitignored (machine-local); it checks the preconditions below and exits 3 with the
fix when one is missing.

Prerequisites on a fresh checkout (any OS):
- `git submodule update --init --recursive`: KamiToolKit comes only from `Echotools/KamiToolKit` (no root copy since
  2026-12-17), so Echotools pins the one version and a KTK bump is an Echotools pointer move.
- Echotools pin (2026-12-20): `ee7642b` with KamiToolKit `2e5f35e` (was `15ef2f4`; 909ef1e INode interface, 2e5f35e
  list collision update on option reset). The build needed no change, but the next Echokraut tag is the first with
  `2e5f35e`: check the native UI in game (windows, lists, dropdowns) before tagging it.
- Old checkouts: delete any root `KamiToolKit/` (even a partial one) after pulling. Two copies give incompatible
  assemblies; the root `Directory.Build.targets` guard fails the build (BeforeBuild of every project, UI included)
  and verify.js stops first. Limits: restore runs before it and resolves UI against the leftover (it did not
  fail, measured 2026-12-17); design-time IDE builds skip it; an old worktree without its own copy of the file is
  guarded by the enclosing checkout's; a Directory.Build file added inside Echotools would stop the import there.
- `Echokraut/Services/DriveAuthProvider.Secrets.cs` (gitignored): copy the real one from the PC; CI
  uses the `.example` file instead (builds, but Drive auth doesn't work).

macOS (Apple Silicon, set up 2026-11-08):
- **Dalamud references**: Dalamud.NET.Sdk takes `$DALAMUD_HOME` (set in `~/.zprofile` to
  `~/DalamudRef/dev/`; verify.js falls back to that folder when the env var is missing). The folder
  is filled by the Dalamud sync from `private/streaming-pc` (`~/.local/bin/streaming-pc-dalamud-sync.sh`,
  copies `%APPDATA%\XIVLauncher\addon\Hooks\dev` from the gaming PC over ssh; PC must be on).
- **x64 test host**: the SDK forces `PlatformTarget=x64`, so the test assemblies need an x64 .NET
  runtime under Rosetta. It lives user-local in `~/.dotnet-x64` (`dotnet-install.sh --runtime dotnet
  --channel 10.0 --architecture x64`); verify.js passes it to vstest via `DOTNET_ROOT_X64`. Bump it
  when the arm64 runtime moves to a new major.
- **Windows-only tests**: tests that pin Windows `Path` rules (drive roots, `C:\` fully qualified,
  `?`/`:` invalid in file names) use `[WindowsFact]`/`[WindowsTheory]`
  (`Echokraut.Tests/WindowsOnlyAttributes.cs`) and show up as skipped on macOS/Linux. Use them for
  new tests of that kind; the plugin itself only runs on Windows/Wine.
- **Live tests** (real remote services: `RemoteUrlsReachabilityTests`, `LodestoneServiceIntegrationTests`)
  carry `[Trait("Category", Live.Category)]` + `[LiveFact(envVars…)]` (`Echokraut.Tests/LiveTestAttributes.cs`):
  skipped without network or without their env vars. verify.js and CI run `--filter "Category!=Live"`;
  run them on purpose with `dotnet test --filter "Category=Live"`. CI no longer ignores red tests (`|| true` removed).

## SonarQube
- Project key: `echotools_echokraut_9b9e9dc6-3913-4c86-9a4d-57f0a73cf354`
- Exclusions: `Echotools/**`, `EchokrautLocalInstaller/**` (`Echotools/**` covers its nested KamiToolKit)
- ⚠ **Pass them on the `begin` command every time** — they are per-analysis, not stored on the
  project. A run without them pulls the submodules back into the issue list (once measured:
  685 → 1226 open issues). Quoting matters: `/d:sonar.exclusions="..."` inside a `cmd //c "..."`
  from the Bash tool loses its inner quotes and the argument is silently dropped. Put the
  scan sequence in a `.cmd` file instead of inlining it.
- Also exclude `.claude/**,**/*.js` locally (2026-11-01): the scanner otherwise tries to analyse the
  hook scripts, cannot start its Node.js bridge (300 s timeout) and the whole analysis fails.

## Hook Enforcement (some CLAUDE.md rules are now deterministic gates)
Plan/design: `docs/plans/claude-md-rules-to-hooks.md`.
- **Global** (`~/.claude/hooks/`, registered in `~/.claude/settings.json`): `git-guard.js` (deny push / AI-attribution, ask on `git commit`), `block-submodule-edits.js` (deny edits under any `.gitmodules` path), `no-stray-docs.js` (ask on new stray `.md`).
- **Echokraut tier** (committed in-repo): `.claude/hooks/echokraut-commit-gate.js` (PreToolUse Bash → deny `git commit` unless a changelog file is staged, EN/DE in sync, and `<Version>` > latest GitHub tag; merge commits exempt). ⚠ It inspects the index *before* the command runs: `git add … && git commit` in one Bash call is denied — stage in one call, commit in the next. It also fires for commits in sibling repos (e.g. `../echokrautts`) when the session runs from here; there use `(no changelog: wrapper repo …)`. Registered in the **committed** `.claude/settings.json`; the repo's own `.gitignore` ignores `.claude/*` and re-includes `.claude/settings.json` + `.claude/hooks/`.
- **Dalamud log hook** (committed in-repo): `.claude/hooks/dalamud-log-method-warn.js` (PostToolUse advisory: warns when a log call passes an empty method name instead of `nameof(Method)`); self-test `dalamud-log-method-warn.test.js` runs first in `.claude/verify.js`.
- A `type: "agent"` Stop hook runs a conservative DRY/KISS/SOLID review globally (experimental; fires a subagent at every turn-end — remove that one entry in `~/.claude/settings.json` to disable).

## Project Structure

```
Echokraut/
  Plugin.cs              — Entry point, DI wiring, lifecycle
  Services/              — All business logic (interface + impl pairs) → see Services/CLAUDE.md
    ServiceBuilder.cs    — DI registration
    ServiceContainer.cs  — Lazy DI container
    DatabaseService.cs   — SQLite data access (EF Core), schema migrations v1–v8 (history reset; v6 = game_voice_references, v7 = voice_clip_generations.reference_source, v8 = game_voice_index per speaker token, drops v6)
    VoiceClipManagerService — clip play/generate/delete + Characters tab data
    Queue/               — Voice message queue (ConcurrentQueue)
    LuabParser.cs        — Lua 5.1 bytecode parser for quest scripts
    LgbParser.cs         — LGB (Level Group Binary) territory file parser
    DialogHarvestService — Batch dialog harvester
    VoicePackService.cs  — Downloads the curated, freely-licensed voice pack (UI: Voices > Voice sources)
    AudioPackageService  — Export/import of *.ekpack audio packages (zip + manifest.json; UI: Settings > Storage and sharing)
    EchokrauTtsEngineStorageService — local engine list + uninstall (docs/claude/services/engine-uninstall.md)
  Windows/               — Native-only UI layer (KamiToolKit) → see Windows/CLAUDE.md
    Native/              — FFXIV-native ATK windows
    Native/NativeConfigWindow — main window "Echokraut" (.Character{s,Page}.cs: Characters list + page); EngineStartStop — local Start/Stop
  DataClasses/           — Config, models, enums → see DataClasses/CLAUDE.md
    Database/            — EF Core entities (CharacterEntity, VoiceEntity, etc.)
  Enums/                 — Shared enumerations
  Helper/Functional/     — Stateless pure utilities (no DI)
    DeveloperModeView    — developer mode rule: dev-only windows, main window tabs, dev controls
    MainWindowRoute      — main window opener → tab, open/switch/close
    EngineStatusView     — engine status + Start/Stop guards (Home, Engine)
    EngineChoiceView     — engine selector rules (AllTalk only while current, switch confirm) + choice button look
    RemoteTestText       — localized remote connection test result (wizard + Engine page)
    HomeView             — Home texts, last spoken line rules
    ConfigCheckboxSync   — shared config checkbox, one write per change
    VoiceEntityMapper    — VoiceEntity ↔ EchokrautVoice
    DialogVoiceDropdown  — Talk-toolbar voice dropdown: rebuild key + options/selection (E2E checks it too)
    DialogMuteControl    — Talk-toolbar Mute state, keyed by VoiceMessage.NpcBaseId (never SpeakerObj)
    AlltalkLocalRows     — which AllTalk Local rows show (no install rows; start/stop only for an existing install)
    LuminaColumnProbe    — merge helper for the harvest's raw-column Excel probing
    GameSheetText        — sheet SeString → text with player/gender placeholders (harvest + continuation)
    SentenceContinuation — box ends mid-sentence → rest from the next sheet row (+ index)
    WrapperUpdatePolicy  — "is a newer EchokrauTTS wrapper available?" + its version label
    LipSyncPlan          — lip sync target (visible only) + length (real audio, else text estimate)
    PcmDuration          — PCM byte count → clip length
    AudioFileName        — WAV stem: normalized text, over 120 chars prefix + '_' + 8-hex SHA-256 (Echolines keeps the old cut)
    LongLineCacheText    — texts of the Storage page "Discard cached long lines" (legacy 120-char stems)
    InstallStatusText    — install-bar texts shared by AllTalk + EchokrauTTS (localized; never parse the status)
    VoiceClipGenerationText — clip generation summary / per-clip reason texts (localized)
    NarratorVoicePolicy  — which voice narrates (user pick from Configuration.NarratorVoice,
                           else the IsDefault-flagged Narrator.wav) — see docs/claude/services/voice-pack.md
    VoiceListView / VoicePageView / WrapNavigation / KeyedDebounce - Voices list+page, wrap, debounce
    PhoneticsListView / LogListView / ClipRowView — logic of the other recycled lists
    CharacterListView / CharacterPageView / CharacterTarget / PendingPick / DebounceView - Characters tab, debounce
    GameVoice/GameVoiceCharacter* — game-voice characters: id slug, edits fold, merge, validator, resolver, list view (docs/claude/services/game-voice-and-packages.md)
    RecycledListMath / OneLineText / TextViewChunks — scroll clamp, one-line row text, full-text popup chunks (all lists: docs/claude/windows/recycled-lists.md)
  Localization/          — Loc.cs with DE/FR/JP translations
  Resources/             — RemoteUrls.json, embedded assets
  Backends/              — ITTSBackend clients: AllTalk + EchokrauTTS HTTP clients
Echokraut.Tests/         — xUnit + Moq tests
EchokrautLocalInstaller/ — Standalone local installer for EchokrauTTS (+ start of an existing AllTalk; separate project, ELI-* tags)
                           Linux: runs inside Wine, starts the wrapper natively via launch_linux.sh
                           → see EchokrautLocalInstaller/CLAUDE.md
EchokrautLocalInstaller.Tests/ — xUnit tests for the installer
Directory.Build.targets  — guard: build fails while a leftover root KamiToolKit/ exists
Echotools/               — Git submodule (DO NOT EDIT) — shared logging + UI components
  KamiToolKit/           — nested submodule, the only KamiToolKit of the build (Echotools pins it)
  Logging/               — ILogService, EchoEventId, TextSource
  UI/                    — Native UI nodes; DropDownRegistry collapses a window's open dropdowns (PaginationBar unused)
  ReleaseTool/           — shared release tool (Echotools.ReleaseTool, tests in ReleaseTool.Tests/), used by CI
  ci/plugin-release.gitlab-ci.yml — shared release job templates included by .gitlab-ci.yml
  Echotools.Tests/       — tests for Logging/UI (e.g. NodeState) live THERE, not in Echokraut.Tests;
                           UI.csproj still prefers a root KamiToolKit when one exists (hence the guard)
echodata/                — Git submodule (DO NOT EDIT; see Hard constraint) — EchoData.Scd: SCD reader (MS-ADPCM
                           only), decoder, resampler, signal metrics, text filter, voice-actor splits
```

## Architecture Overview
- Entry point: `Plugin.cs` — resolves all services from `ServiceContainer`.
- All state and logic in `Services/` as interface + implementation pairs.
- `Helper/Functional/` for stateless pure-utility classes (no DI needed).
- Cross-component communication via events — no `SetXxx` post-construction wiring.
- Native-only UI via `NativeWindowManager` (KamiToolKit). ImGui UI was removed.
- `DialogState` (static) holds cross-cutting UI state.
- **SQLite database** (`echokraut.db`) stores NPC/player mappings, voices, phonetics, muted dialogues, and voice clips. Managed by `IDatabaseService`/`DatabaseService` (EF Core). Plain settings remain in Dalamud's JSON config.

## Detailed Documentation
- **Services & business logic**: `Echokraut/Services/CLAUDE.md` — overview + table pointing to the per-area files under `docs/claude/services/` (those never load by themselves; read the matching one before working in that area)
- **UI layer (Native)**: `Echokraut/Windows/CLAUDE.md` — rules + table pointing to the per-area files under `docs/claude/windows/` (never load by themselves)
- **Data models & config**: `Echokraut/DataClasses/CLAUDE.md` — table pointing to `docs/claude/dataclasses/` (engine config, schema history)
- **Dalamud plugin conventions**: `../CLAUDE.md` (parent directory)

## Git Remotes
- `origin` → the private GitLab project `echotools/echokraut` (primary)
- GitHub `RenNagasaki/Echokraut`: full-history mirror of `main` and tags, pushed only by the shared CI template
  `mirror-to-github` after `gitleaks` (whole history, `GIT_DEPTH: 0`) and `privacy-gate`; an existing GitHub tag is
  never moved (re-tag = new name). History rewritten 2026-12-20 (S17): every tag sits on `main`.

## Release pipeline
Tag `X.Y.Z.W` -> `release-build`, manual `github-release` (testing channel), daily schedule `pluginmaster-promote`
(promotes every plugin's rollout file, Echosync's too). Jobs extend the Echotools template
`ci/plugin-release.gitlab-ci.yml`; tool `Echotools/ReleaseTool` (the old `Echokraut.ReleaseTool` moved there
2026-12-20). The include `ref:` and `ECHOTOOLS_REF` are the literal full SHA of the `Echotools` submodule commit;
job `echotools-ref-check` fails when they disagree, so a pointer move changes all three, and Echotools is pushed
first. Details, variables, recovery: `docs/claude/release-pipeline.md`.
Job `wrapper-bump` (only with `WRAPPER_TAG`, triggered by echokrautts' manual `plugin-bump`) points `RemoteUrls.json`
at a published EchokrauTTS release via `tools/release/wrapper-bump.py`; Claude never starts it
(`docs/claude/release-pipeline.md` › EchokrauTTS bump).

## Website content (`site/`)
`site/` (meta.json, de.md, en.md, images/icon.png = copy of `Echokraut.png`) feeds the project page on the
website; rules in the global `rules/site-folder.md`. `.gitlab-ci.yml` includes `tools/ci/site-check.gitlab-ci.yml`
(jobs in `.post`, no own site-check/update-website jobs). Run `node "$CLAUDE_CONFIG_DIR/tools/site-check.js"`
before committing a `site/` change; keep the texts in sync with README features, never add payment links.

## Hard constraint: game audio only in memory, only opt-in, only local

Echokraut never writes, converts to a file, or redistributes audio from the user's FFXIV
installation. The only permitted use is `IGameVoiceReferenceService` (plan:
`docs/plans/game-voice-reference.md`): with the user's explicit opt-in and the user's own
EchokrauTTS instance (local or remote; the UI states it must be their own private one), voiced
MS-ADPCM clips of **the same NPC** are decoded in memory and passed
as a zero-shot reference. OGG entries are skipped without reading their payload — no decryption code
(XOR or otherwise) may exist in this repo. Only clip ids are persisted. Clips generated from a
game reference are excluded from `.ekpack` export and Drive sync. Their TTS output may be cached on the engine
side only (wrapper `/tts` response cache, user decision 2026-12-15). The voice pack stays the
default and the fallback. Anything beyond this (files on disk, other NPCs, AllTalk,
training in the plugin) is still forbidden.

"The same NPC" = one **game-voice character** (approved 2026-12-05, plan
`2026-12-05-game-voice-characters`): an entry of `Resources/GameVoiceCharacters.json` or of the
user's local edits bundles npc ids, names, tokens and context names (disguises, bound to a quest or
patch range); without one, the exact-name match applies. Safety nets that must stay: generic names
(`???`) only as context names, ids expanded from a name only when they carry one English name, and
any conflict or multi-hit means no game voice, never a foreign one.

The SCD reader / MS-ADPCM decoder / resampler live in the separate repo `echodata` (namespace `EchoData.Scd`,
net10, AGPL-3.0; GitLab `echotools/echodata`), included as the submodule
`echodata/` with the GitHub mirror URL `https://github.com/RenNagasaki/EchoData.git` (the plugin build clones
submodules from GitHub). Change it in the local clone, commit there, wait until its pipeline has mirrored `main`
to GitHub, then bump the submodule pointer here — never edit `echodata/` in place. Its Lumina packages are
`PrivateAssets`: the plugin output and release zip must never contain a `Lumina*.dll` (Dalamud provides Lumina).
The rule replaces the blanket ban from v0.19.3.0 (approved 2026-11-08).

The in-game self-test's game-voice check goes through `IGameVoiceReferenceService.SelfCheckAsync`
(same service, opt-in only, PCM dropped at once) — keep it that way, never decode from the self-test itself.

`VoiceScdPaths` and `VoiceExtractKey` answer *"does FFXIV already voice this line?"* for the
dialog harvest filter and parse text keys. The only code that reads sample data through them is
`GameVoiceDataSource` (in memory, via echodata) — details in `docs/claude/services/game-voice-and-packages.md` ›
"Game-voice reference"

## In-game self-test
`/ektest` (`/ektest all` with the interactive steps) and Dalamud's self-test window run the checks in
`Echokraut/Services/SelfTest/` — the fastest way to verify a build in the game, also on a Free Trial
character. New features with a game-side part should get a check in `SelfTestCatalog`.
Plan, coverage and limits: `docs/plans/ingame-self-test.md`.

## Release-Vorabprüfung
Live files (running clients read them raw from GitHub `main`; git-guard reports the test plan on commits that touch them):
release-check: testplan=docs/pre-release-ingame-checklist.md live=Echokraut/Resources/RemoteUrls.json,Echokraut/Resources/VoiceNames*.json,Echokraut/Resources/QuestNpcAliases.json,Echokraut/Resources/NpcRaces.json,Echokraut/Resources/NpcGenders.json,Echokraut/Resources/GameVoiceCharacters.json,Echokraut/Resources/Emoticons.json,Echokraut.png,GUIDE.md

`tools/release/preflight.sh` (Mac, nur lesend): Versionen/Tags, Changelog, `RemoteUrls.json` lokal vs GitLab vs GitHub,
alle URLs, `engines.json`, Wrapper-Zip, Pipelines, beide `verify.js`. Bekannte Defekte stehen in `KNOWN_BAD` (WARN statt FAIL).
Abdeckung des Testplans durch Tests/E2E/Skripte: `docs/plans/ingame-e2e.md` › Coverage.

## Test-Checkliste
`Testing/checklist.json` ist die Tester-Checkliste dieser Version (Plugin + EchokrauTTS als eigene
`component`). Sie wird von der Checklisten-Seite auf `echokraut.cloud` am Versions-Tag gelesen und
muss **vor jedem Tag** stimmen: `"version"` hochziehen, neue/geänderte Punkte mit `"new": true`
markieren, alte `"new"`-Marken entfernen, `"id"` niemals ändern. Regeln und Format:
`../CLAUDE.md` → „Test-Checklisten". Gehört zum selben Arbeitsschritt wie der Changelog-Eintrag.
Der eigene Testplan (wie ICH es prüfe, je Plattform, mit Mischständen beim Rollout) steht als
release-spezifischer Block „🎯 Release-Testplan“ in `docs/pre-release-ingame-checklist.md` — beim
nächsten Release ersetzen, nicht daneben einen zweiten anlegen.

## Rules
- ⚠ **Never read a `Vector3D` back out of ManagedBass.** `ManagedBass.Vector3D` is a **class** (that
  is why `ChannelSet3DPosition` accepts `null` for the orientation), so the `ref Vector3D` parameters
  of `Bass.Get3DPosition` / `Bass.ChannelGet3DPosition` hand BASS a pointer to a managed object
  reference and it writes floats over the object header — an instant `AccessViolationException` that
  takes the whole game down (measured 2026-08-03). Writing is fine (the object goes by value); only
  float/int/enum readbacks (`Get3DFactors`, `ChannelGet3DAttributes`, `Bass.Info`) are safe.
- New features → `Services/`, follow interface → implementation pattern
- Register in `ServiceBuilder.cs`, inject via constructor
- No doc files unless asked
- **Tests are mandatory**: When adding, changing, or removing public/internal functions, always add, update, or remove corresponding tests in `Echokraut.Tests/`. Every task must end with `dotnet build` AND `dotnet test` passing with 0 failures.
- Tests live in `Echokraut.Tests/` using xUnit + Moq. One test file per class under test.
- **Deterministic tests (2026-11-25):** no `Thread.Sleep`/`Task.Delay` to "let something finish", no wall-clock asserts (`DateTime.UtcNow - started`).
  Time → inject `TimeProvider` (optional ctor param, default `TimeProvider.System`; tests use `FakeTimeProvider` from
  `Microsoft.Extensions.TimeProvider.Testing`): `VoiceMessageQueue`/`VoiceMessageEntry`, `GameVoiceReferenceService` (first-line budget),
  `InteractivePlaybackCheck`, `BubbleScenario`/`BubbleWaitStage` (bubble wait deadline; new lines = ids not queued before the start, no clock compare). Fire-and-forget → an `internal Task` seam the test awaits: `TtsEngineCatalogService.RemoteLoad`,
  `AudioFileService.LastUpload`, `DalamudSelfTestStep.PendingRun`. Deadline waits with a positive assert (`WaitUntil`, `SpinUntil`, `.WaitAsync(deadline)`) are fine.
- Short real-time waits in a test (200 ms deadline, 1 ms poll) flake under a full parallel run: the E2E bubble and telemetry tests did (2026-12-03). `E2eGpuSampler` takes a reading at the stop when its loop had none, so a fast window still has VRAM.
- No reflection on private members in tests: the instance is already in the fixture (e.g. `_mapping` in `GameVoiceReferenceServiceTests`)
  or the class gets a small `internal` query (`Loc.Translation(key, lang)`, used by `LocAssert.Translated`).
- `DatabaseService` in tests: prefer a real in-memory SQLite DB (`DataSource=:memory:`, see `LiveGenerationLoggerTests`) and assert the stored row
  over `Mock<IDatabaseService>.Verify`; a mock only to inject a DB failure.
- **Keep CLAUDE.md files up to date**: Update the relevant CLAUDE.md whenever you discover patterns, constraints, gotchas, or conventions. If a rule applies to all Dalamud plugins, add it to `../CLAUDE.md` instead.

## Changelog Maintenance (mandatory per commit)
Every commit adds to `Echokraut/Resources/Changelogs/v{VERSION}_EN.txt` + `_DE.txt` (in sync), with `<Version>` above the
latest GitHub `X.Y.Z.W` tag (never `ELI-*`) and new files embedded in the csproj; internal-only commits use
`(no changelog: <reason>)`, merge commits are exempt. **Read `docs/claude/changelog.md` before every commit** (full workflow).
