# Plugin takes KamiToolKit through the Echotools submodule (no root KamiToolKit)

Implementation plan: [2026-12-17-ktk-via-echotools](../plans/2026-12-17-ktk-via-echotools.md)

## Goal

Echokraut stops carrying its own root `KamiToolKit` submodule and builds against `Echotools/KamiToolKit`, so
Echotools pins the one KamiToolKit version for every plugin and a KamiToolKit bump is a single Echotools pointer move.
Today the root copy and Echotools' copy are both pinned at `15ef2f4` and kept in step by hand.

## Starting point

- Submodules: `Echotools`, `KamiToolKit` (root), `echodata`. Echotools itself has a `KamiToolKit` submodule
  (absolute GitHub URL, pinned at `15ef2f4`, same as the root copy).
- Root copy referenced by `Echokraut.sln` (project entry, GUID `{7B6C3556-A66E-448D-9748-2B7A035A3597}`) and by
  `Echokraut/Echokraut.csproj` (`..\KamiToolKit\KamiToolKit.csproj`).
- `Echotools/UI/UI.csproj` prefers `..\..\KamiToolKit` when it exists and falls back to `Echotools/KamiToolKit`; so
  without a root copy it already uses the nested one. It lives in the Echotools repo and is not changed here.
- CI: `GIT_SUBMODULE_STRATEGY: recursive` globally and on `release-build`. The sonarqube job log of 2026-12-10 (job
  11047) shows the runner already clones `Echotools/KamiToolKit` (depth 20). sonar exclusions
  `KamiToolKit/**,Echotools/**,EchokrautLocalInstaller/**`.
- `.claude/verify.js` (gitignored, machine-local; a second copy on the Windows PC) checks the marker
  `KamiToolKit/KamiToolKit.csproj` and tells the user to run `git submodule update --init` (not recursive).
- `CLAUDE.md` says "not recursive" and still describes the removed global hooks `dalamud-mark-dirty` /
  `dalamud-verify-on-stop` as "self-scoped via the KamiToolKit submodule marker".
- `.claude/workflows/solid-audit.js` (local) lists `KamiToolKit/` among the submodules. `docs/claude/windows/kamitoolkit.md`
  still names pin `62349f6` (stale; the real pin is `15ef2f4`).
- Global config repo: done before this plan (2026-12-17, uncommitted until the developer's OK): the dalamud project
  template also detects `Echotools/KamiToolKit`. No other global hook keys on the root KamiToolKit (verify-on-stop is
  generic, the log-method warning is project-local, the deploy folder step detects `Dalamud.NET.Sdk` + manifest;
  `submodule-sync.js` handles nested submodules generically, its KamiToolKit-under-Echotools coupling just stops
  applying here).

## Scope

- Remove the root `KamiToolKit` submodule in the plan worktree (`git rm KamiToolKit`: gitlink, folder,
  `.gitmodules` entry). The common git dir keeps `modules/KamiToolKit`; it is harmless and stays.
- Point `Echokraut.sln` and `Echokraut/Echokraut.csproj` at `Echotools\KamiToolKit\KamiToolKit.csproj` (same solution
  GUID; nest the project under the existing `Echotools` solution folder).
- Build guard in a new root `Directory.Build.targets`: target `NoRootKamiToolKit` (BeforeTargets="BeforeBuild") with an
  `<Error>` when `$(MSBuildThisFileDirectory)KamiToolKit` exists (directory check, so a partial leftover counts too).
  MSBuild imports it into every project under the repo root that has no closer Directory.Build file, which today
  includes `Echotools/UI`, `Echotools/KamiToolKit` and `echodata`; so the guard runs in UI's own build before its
  ResolveProjectReferences, for CLI and Visual Studio builds. Why: a leftover untracked root folder in an old checkout
  would make `UI.csproj` pick it while Echokraut uses the nested one (two incompatible KamiToolKit assemblies).
  The message names the full path found and the fix. Limits (documented in CLAUDE.md): restore still resolves against
  the leftover before the guard, IDE design-time builds do not run it, and an own Directory.Build file added later in
  Echotools would stop the import there.
- `packages.lock.json` (Echokraut, Echokraut.Tests): expected unchanged (they hold project names, no paths). Any diff
  means a different KamiToolKit graph was restored: stop and investigate.
- `.gitlab-ci.yml` sonar exclusions: drop `KamiToolKit/**` (`Echotools/**` covers the nested copy). Keep
  `GIT_SUBMODULE_STRATEGY: recursive` (now required).
- Local `.claude/verify.js` (Mac main checkout + worktree copy): marker `Echotools/KamiToolKit/KamiToolKit.csproj`
  instead of the root one, header comment and hint `git submodule update --init --recursive`, plus a precondition
  that fails fast when a root `KamiToolKit/` exists. Local `.claude/workflows/solid-audit.js`: drop `KamiToolKit/`
  from its submodule list.
- Docs: `CLAUDE.md` (prerequisite back to `--recursive`, leftover-folder note, project structure tree, SonarQube
  exclusions, whole stale Hook Enforcement "Dalamud tier" line removed: the log-method hook stays documented by its
  own in-repo line), `docs/claude/windows/kamitoolkit.md` (pin = Echotools' `KamiToolKit` gitlink, `15ef2f4` as of
  2026-12-17, a bump is an Echotools pointer move; correcting the stale value is no bump; "standalone build only"
  phrase goes), `Echokraut/Windows/CLAUDE.md` table row wording if it says "current pin" of the plugin.
- Build proof before the merge: a fresh recursive clone of the plan branch builds and tests Release.

## Out of scope

- KamiToolKit version bumps (the pin stays `15ef2f4`).
- Any edit inside a submodule, including `Echotools/UI/UI.csproj`: its condition stays as the transition safety
  until echosync is migrated, then it is simplified in its own Echotools session.
- echosync: same change in its own session (next prompt).
- The global config repo change (already done, separate commit in that repo).
- The open npc-identity plan's worktree (it rebases/merges main itself).

## Acceptance criteria

- [x] `git submodule status` lists no root `KamiToolKit`; `.gitmodules` has no KamiToolKit entry.
- [x] `git grep -n "KamiToolKit[\\/]KamiToolKit.csproj" -- ':!docs/plans' ':!docs/workpackages' ':!docs/**/archive/**'`
  shows only the sln line and the csproj ProjectReference, both with `Echotools\KamiToolKit`.
- [x] Guard red/green with a realistic leftover: `dotnet restore Echokraut.sln` first, then `rsync -a --exclude obj
  --exclude bin --exclude .git Echotools/KamiToolKit/ KamiToolKit/` at the root; `dotnet build Echotools/UI/UI.csproj`
  fails with the guard's message (naming the root path), and `dotnet build Echokraut.sln` fails with it too (if the
  sln restore already fails on two projects named KamiToolKit, run that one with `--no-restore` and record the restore
  error in the CLAUDE.md guard limits); after `rm -rf KamiToolKit` (only that copied folder) and a fresh restore both
  build.
- [x] `Echokraut/obj/project.assets.json` and `Echotools/UI/obj/project.assets.json` both reference the same
  `.../Echotools/KamiToolKit/KamiToolKit.csproj`; no root `KamiToolKit/obj` exists.
- [x] Both `packages.lock.json` files unchanged: `git diff --exit-code -- '*packages.lock.json'` after the leftover
  is removed and the green rebuild ran.
- [x] Fresh clone proof: precondition `git ls-remote` on GitHub resolves the Echotools and echodata pointers; then
  `git clone --branch plan/ktk-via-echotools --recurse-submodules <main checkout> <scratchpad dir>`, copy
  `DriveAuthProvider.Secrets.cs.example` to `DriveAuthProvider.Secrets.cs`, run with `DALAMUD_HOME=~/DalamudRef/dev/`
  and `DOTNET_ROOT_X64=~/.dotnet-x64`: `dotnet build Echokraut.sln -c Release -m:<80 % cap>` and `dotnet test
  Echokraut.sln -c Release --no-build --filter "Category!=Live"` green.
- [x] Mac `.claude/verify.js` checks `Echotools/KamiToolKit`, names `--recursive`, fails fast on a root
  `KamiToolKit/`; green `VERIFY_LEVEL=quick node .claude/verify.js` on the final plan tree.
- [x] sonar exclusions in `.gitlab-ci.yml` and `CLAUDE.md` agree (`Echotools/**,EchokrautLocalInstaller/**`).
- [x] `CLAUDE.md` names `git submodule update --init --recursive` and the leftover-folder rule, the tree shows
  KamiToolKit under Echotools, the stale "Dalamud tier" line is gone; `kamitoolkit.md` names pin `15ef2f4` as
  Echotools' gitlink; `wc -c CLAUDE.md` <= 25000.

## Post-merge checks

- Mac main checkout, right after `plan-cli merge` (git leaves the populated root folder behind): delete the
  leftover root `KamiToolKit/` (ask the developer first), `git submodule update --init --recursive`, green quick
  verify. Stale `.claude/worktrees/agent-*` folders with a root copy: report them, removal only on request.
- npc-identity plan worktree: its next prompt gets the note "after taking main: delete the root `KamiToolKit/`, run
  `git submodule update --init --recursive`; CLAUDE.md project tree conflicts: keep both sides".
- After the developer's push: the main pipeline's sonarqube job log shows `Echotools/KamiToolKit` cloned, no root
  KamiToolKit, build green (the job was red for an unrelated reason on 2026-12-14: report its state separately).
  The tag `release-build` path stays unproven until the next release; noted in the release test plan.
- Windows PC checkout: after its pull, delete the leftover root `KamiToolKit/`, `git submodule update --init
  --recursive`, give its gitignored `.claude/verify.js` the same marker/precondition change; first build there green.
- Full `node .claude/verify.js` on `main` (no qualified CI) when the session's work is done.
- echosync and the later Echotools session (UI.csproj condition and its comment, which describe the old root-copy
  layout): next prompts handed out.

## Open questions

None.
