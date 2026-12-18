# Changelog maintenance (mandatory per commit)

Moved verbatim from the root `CLAUDE.md` (2026-12-17, size budget). Read before every commit.

Every commit must contribute to a changelog file under `Echokraut/Resources/Changelogs/`. The user-facing changelog popup (`NativeChangelogWindow` + `IChangelogService`) reads these embedded files and shows entries between `Configuration.LastSeenChangelogVersion` and the current `Plugin.PluginVersion` to every user after a plugin update — so a commit without a changelog touch silently disappears from the user's "what's new" view.

### Per-commit workflow

Before staging a commit, run these steps in order:

1. **Compare project version against the latest release tag — on GitHub.**
   - "Latest release tag" means the highest-versioned tag on the GitHub mirror, **excluding any tag that starts with `ELI-`** (those tags belong to the standalone `EchokrautLocalInstaller` project, not the plugin, and must never influence Echokraut versioning).
   - Authoritative lookup command:
     ```bash
     git ls-remote --tags github 2>/dev/null \
       | awk -F/ '{print $NF}' \
       | grep -v '\^{}$' \
       | grep -E '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$' \
       | sort -V \
       | tail -1
     ```
     The strict `X.Y.Z.W` regex excludes both `ELI-*` (EchokrautLocalInstaller) and any one-off marker tags (`TEST`, etc.). `\^{}` strips peeled tags; `sort -V` sorts `0.10.0.0` after `0.9.9.9`.
   - Why GitHub: users install from GitHub Releases; local tags may never be pushed and GitLab tags can be in flight. The mirror pushes GitLab → GitHub, so GitHub is the authoritative release record.
   - Project version: `<Version>` element in `Echokraut/Echokraut.csproj`.
2. **If `<Version>` ≤ latest tag**, bump it before committing.
   - Default bump is **patch** (last segment +1). Example: tag `0.19.0.0`, project `0.19.0.0` → bump to `0.19.0.1`.
   - Bump **minor** (`0.19.0.0` → `0.19.1.0`) when the commit ships a user-visible feature significant enough to call out in release notes.
   - Bump **major/minor manually** for breaking changes — never do that automatically.
   - The `<Version>` value drives `Plugin.PluginVersion`, which is what `IChangelogService` compares against. A version that's not strictly greater than the latest released tag means the changelog popup logic can't distinguish "you're on the released version" from "you've got newer commits from the build pipeline".
3. **Update both changelog files** for the post-bump version: `Echokraut/Resources/Changelogs/v{NEW_VERSION}_EN.txt` and `_DE.txt`. Two cases:
   - **First commit on a new version** (file doesn't exist yet): create both files. Use any existing `v{X}_EN/DE.txt` as a template — `MAJOR NEW FEATURES` / `IMPROVEMENTS` / `BUG FIXES`, ASCII section headers, blank lines between entries (the section splitter in `NativeChangelogWindow` relies on those for rendering). **Also add two `<EmbeddedResource Include="Resources\Changelogs\v{NEW_VERSION}_{LANG}.txt" />` lines** to `Echokraut/Echokraut.csproj` (mirror the pattern of the existing entries). Without those, MSBuild won't embed the new files and the runtime resource enumeration silently misses them.
   - **Subsequent commits on the same version**: append a new bullet to the appropriate section (`MAJOR NEW FEATURES` for `[NEW]` items, `IMPROVEMENTS` for refinements, `BUG FIXES` for fixes). Keep the bullet prose short — match the existing tone (concrete + user-visible, not implementation detail).
   - **Multi-section commits**: a single commit can legitimately touch multiple sections (e.g. a bug fix that ships a small UX tweak alongside it). Write a bullet in each affected section.
4. **Both languages must stay in sync.** When you add an entry to `_EN.txt`, add the corresponding German translation to `_DE.txt` in the same position. FR/JA fall back to EN at runtime (no FR/JA changelog files yet).
5. **Internal-only refactors / test churn / CI tweaks** that have zero user-visible effect can skip the changelog with a one-line note in the commit message (`(no changelog: internal refactor)`). Use this sparingly — when in doubt, write the entry. The `INTERNAL / DEVELOPER` section was deliberately removed from `v0.19.0.0` because it noised up the user-facing popup; do not reintroduce it.
6. **Merge commits are exempt.** A `--no-ff` merge from a feature branch into `main` doesn't introduce content beyond what's already in the feature-branch commits (which already updated the changelog when they were made). Don't bump or touch the changelog on the merge.

### Worked example

Latest tag is `0.19.0.0`. csproj `<Version>` is `0.19.0.0`. You're about to commit a None-mode UI fix.

- Step 2: bump csproj `<Version>` to `0.19.0.1`.
- Step 3: file `v0.19.0.1_EN.txt` doesn't exist → create it with a `BUG FIXES` section containing the new bullet. Same for `v0.19.0.1_DE.txt`.
- csproj entry added to `<EmbeddedResource>` block (mirror the pattern used for `v0.19.0.0_*`).
- Stage csproj + both new changelog files + the actual fix → commit.

Next commit on the same version:

- Step 1: latest tag is still `0.19.0.0`, project is `0.19.0.1` (> tag) → no bump needed.
- Step 3: append the new bullet to the existing `v0.19.0.1_*.txt` files.

When a release tag is created (e.g. `0.19.0.1`):

- The next commit triggers step 2 again (project equals tag) → bump to `0.19.0.2` → new pair of changelog files created → cycle continues.

### Why this is per-commit, not per-PR

Echokraut commits go directly to the GitLab `main` branch (only larger features use feature branches). There's no PR review chokepoint where a "changelog reminder" would be enforced. The rule lives here so anyone making a commit (Claude or human) checks before staging.
