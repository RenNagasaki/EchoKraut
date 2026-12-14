# Echokraut — User Guide

A step-by-step guide to setting up and using Echokraut, the FFXIV plugin that voices
unvoiced NPC dialogue, battle talk, chat, and speech bubbles with text-to-speech.

If you just want to get talking, jump to **[1. First-time setup](#1-first-time-setup)**.
If you already have it running and want to change how audio is generated, jump to
**[5. Switching sub-engines inside EchokrauTTS](#5-switching-sub-engines-inside-echokrautts)**.

---

## Table of contents

1. [First-time setup](#1-first-time-setup)
2. [Understanding engines and modes](#2-understanding-engines-and-modes)
3. [Everyday use](#3-everyday-use)
4. [Switching from AllTalk to EchokrauTTS](#4-switching-from-alltalk-to-echokrautts)
5. [Switching sub-engines inside EchokrauTTS](#5-switching-sub-engines-inside-echokrautts)
6. [Managing voices](#6-managing-voices)
7. [Settings reference](#7-settings-reference)
8. [Commands reference](#8-commands-reference)
9. [Troubleshooting](#9-troubleshooting)

---

## 1. First-time setup

### Install the plugin

Add this custom repository to Dalamud's experimental plugin sources
(**Dalamud Settings → Experimental → Custom Plugin Repositories**):

```
https://raw.githubusercontent.com/RenNagasaki/MyDalamudPlugins/master/pluginmaster.json
```

Then search for **Echokraut** in the Dalamud plugin installer and install it.

### The first-time wizard

On first launch a setup wizard opens automatically. You can reopen it anytime with
`/ekfirst`. It has three steps.

**Step 1 — Choose an engine and a mode.**

New setups use **EchokrauTTS**, the purpose-built engine for Echokraut. The engine choice
(**EchokrauTTS** or the legacy **AllTalk_TTS**) only appears while AllTalk is already your
engine; picking EchokrauTTS there asks first, because AllTalk cannot be chosen again
afterwards.

Pick how the engine **runs**:

| Mode | What it does | Needs a GPU? |
|------|--------------|--------------|
| **Local** | Downloads and installs the engine on your PC. Best quality and privacy. Fully automated install on Windows. | For most sub-engines yes — an Nvidia GPU on Windows (AMD on Linux), 6 GB+ VRAM recommended. EchokrauTTS also ships **MOSS**, which runs on the processor. |
| **Remote** | Connects to an engine already running on your network or another machine. Enter its URL and you're done. | No — the remote machine does the work. |
| **Audio Files Only** | No generation at all. Plays pre-made audio files from a folder or shared voice packs. | No. |

> **Not sure what to pick?** If you have a decent Nvidia GPU, choose **EchokrauTTS + Local**
> — it's the default and needs no external setup. If your GPU is weak or you're on a
> laptop, you have three ways out, in this order: pick the **MOSS** sub-engine, which runs
> on the processor and leaves the graphics card to the game; run the engine on another PC
> and use **Remote**; or use **Audio Files Only**.

The wizard lists the sub-engines the release it is about to install actually contains, with
one line each saying what they are for — so you can decide there without knowing the names.

**Step 2 — Configure the chosen engine.**

- **Local:** confirm the install path (no spaces or dashes), then click **Install**. The
  download and setup run automatically; progress is shown in the wizard. When it finishes,
  click **Start** to launch the local instance.
- **Remote:** enter the engine's base URL and click **Test**. You need the result
  **Connection successful** before you can continue.
- **Audio Files Only:** set the folder that holds your audio files (and optionally the
  Google Drive sync options).

**Step 3 — Done.** Finish the wizard: the **Echokraut** window opens on its **Home** tab.
Reopen it anytime with `/ek`, or go straight to its settings with `/ekconfig`.

---

## 2. Understanding engines and modes

Echokraut separates **which engine** generates speech from **where** it runs. Both
choices are independent and both can be changed later.

### Engines

- **EchokrauTTS** *(default)* — tuned for Echokraut. Its local install bundles **all of its
  sub-engines** (XTTS, F5 and MOSS at the time of writing), which you can swap between
  without reinstalling (see [section 5](#5-switching-sub-engines-inside-echokrautts)).
  Echokraut reads that list from the EchokrauTTS release itself, so a sub-engine added by a
  newer EchokrauTTS version appears on its own — no plugin update needed.
- **AllTalk_TTS** *(legacy)* — a general-purpose TTS server (v2 beta recommended) offering
  XTTS, Piper, VITS and more. It is offered only while it is already your engine; once you
  switch to EchokrauTTS it is no longer offered.

### Modes (called *instance type* in settings)

- **Local** — the engine runs on your machine as a background process that Echokraut
  starts and stops.
- **Remote** — Echokraut talks to an engine running elsewhere over HTTP.
- **Audio Files Only / None** — no generation; only pre-recorded audio files play.

Each engine remembers its **own** mode. Switching engines does not reset the other
engine's configuration.

---

## 3. Everyday use

### The voicing toggles

Every voicing type can be turned on or off independently, either in **Settings** or with
a chat command:

| Voicing | What it covers |
|---------|----------------|
| **Dialogue** | Unvoiced NPC dialogue windows. |
| **Battle dialogue** | The small battle-talk pop-ups during duties and story content. |
| **Player choice** | Your character's dialogue choices. |
| **Chat** | Nearby players' chat messages, positioned in 3D. Per-channel toggles (Say, Yell, Shout, FC, Tell, Party, …). |
| **Bubbles** | NPC speech bubbles above characters, in 3D. |
| **Retainer** | Retainer dialogue. |

### Playback and automation

- **Auto-advance** — text advances automatically once the spoken line finishes, so you
  don't have to click through unvoiced cutscenes.
- **Cancel on advance** — optionally stop playback when you close or advance the window
  manually.
- **In-game volume** — generated audio follows the in-game *Voice* volume slider, so it
  blends with normally voiced cutscenes.
- **3D audio** — dialogue, bubbles, and chat can be positioned in 3D relative to the
  speaker or camera.
- **Streaming generation** (*Settings, page Dialogue*) — when **on**, audio starts playing while
  the clip is still being generated, for the lowest delay. When **off**, Echokraut waits
  until the whole clip is ready and then plays it — slightly more delay, but gapless. Turn
  it **off** if you hear crackling or stutter on a slower GPU that can't generate faster
  than real time. This setting applies to **both** engines (AllTalk and EchokrauTTS).

### In-dialogue controls

When a voiced line plays, Play / Pause / Stop / Mute buttons and a voice selector attach
directly to the dialogue window, so you can adjust things without opening settings.

### Local caching and sync

- **Local caching** — generated audio is saved to disk. The same line replays from disk
  next time instead of regenerating (as long as the NPC's voice hasn't changed).
- **Google Drive sync** — upload and download cached audio to share it across machines or
  with other players.

Configure both in **Settings → Storage and sharing**.

---

## 4. Switching from AllTalk to EchokrauTTS

AllTalk is a legacy engine. The engine selector only appears while AllTalk is your engine;
with EchokrauTTS the Engine tab shows the line **Engine: EchokrauTTS** instead.

1. Open the Echokraut window with `/ek`.
2. Go to the **Engine** tab.
3. Pick **EchokrauTTS** in the engine selector at the top and confirm with **Switch**.
   This is final: AllTalk cannot be chosen again afterwards. **Cancel** keeps AllTalk.
4. Choose the **instance type** (Local / Remote / Audio Files Only).
5. Configure it:
   - **Local** — set the install path and click **Install** (or **Reinstall** if it was
     installed before), then **Start**. AllTalk can no longer be installed: an AllTalk that is
     already installed still starts and stops here; otherwise use EchokrauTTS or a Remote AllTalk.
   - **Remote** — enter the base URL and click **Test** until you get **Connection successful**.
   - **Audio Files Only** — nothing to set here: the audio folder lives in
     **Settings → Storage and sharing**.

Notes:

- In **Local** mode you'll need to install EchokrauTTS once after the switch.
- If you switch to **Audio Files Only** mode, everything that requires live generation (the
  **Voices** tab, the **Chat** section and the **Pronunciation list** of the settings) is
  hidden, because there's nothing to generate.

---

## 5. Switching sub-engines inside EchokrauTTS

This applies only to **EchokrauTTS in Local mode**. Its local install ships **every**
sub-engine and all their models, so switching between them is just a restart of the
local instance — **never a reinstall**.

The list is not built into the plugin: it comes from the EchokrauTTS release you have
installed, so a sub-engine added by a newer EchokrauTTS version simply appears. At the
time of writing there are three.

| Sub-engine | Character | When to use |
|------------|-----------|-------------|
| **XTTS** *(default)* | Coqui XTTS-v2. Clones a voice from audio alone (no reference text needed), multilingual. Needs a GPU, and takes roughly two seconds before the first word. | The best all-round default — start here if your graphics card has room to spare. |
| **F5** | F5-TTS. Per-language fine-tunes; each voice sample needs an accompanying reference text. Fastest once it is running, slowest to begin, largest download. | When you have F5-style samples with reference text and want its output for your language. |
| **MOSS** | MOSS-TTS-Nano. Clones from audio alone, runs **on the processor** so the graphics card stays with the game, starts speaking almost instantly and is a small download. | Weak or busy GPU, or a laptop. It sounds noticeably rougher than XTTS and long sentences can fall behind — it is the option that makes voicing possible at all, not the quality winner. |

### How to switch

1. Open `/ek` → the **Engine** tab.
2. Make sure **EchokrauTTS** is the selected engine and its mode is **Local**.
3. Find the **TTS engine** dropdown (labelled *"TTS engine (restarts local instance on
   change)"*).
4. Pick a sub-engine.

Echokraut saves the choice and, if the local instance is running, restarts it
automatically with the new sub-engine. There's no download and no reinstall.

### An entry you cannot pick

A sub-engine that your installed EchokrauTTS is too old for is still listed, marked
*"(from wrapper version X)"*, and refuses to be selected. That is deliberate: it tells you
an update brings something new. Use the **Update** button in the same section — the
dropdown unlocks the entry as soon as the update finishes, without restarting the plugin.

### FP16 (XTTS only)

If a supported GPU is detected, an extra checkbox appears:

> **Faster XTTS generation with FP16 (needs NVIDIA GPU, ~1.3–1.8×)**

Enabling it makes XTTS generation faster at half precision. It only affects XTTS, and
toggling it also restarts the local instance (precision is fixed when the model loads).
It has no effect on the other sub-engines and won't appear if no compatible GPU is present.

### A note on F5 reference text

F5 needs a reference text for each voice sample. XTTS and MOSS do not. If you switch to F5
and a voice has no reference text, its cloning quality will suffer — so XTTS is the safer
default unless you specifically prepared F5 samples.

---

## 6. Managing voices

### Where the voices come from

On a local install Echokraut downloads a curated pack of **freely-licensed** reference
voices, together with the licence and attribution files naming every speaker. It **never
reads, decodes or redistributes audio from your FFXIV installation** — that is a hard rule,
not a default.

Packs can be published per game language: Echokraut picks the pack matching your client
language and falls back to the English one while none has been published for it. You can
also point it at your own samples (Engine → *Custom voices URL*).

### Automatic voice matching

Echokraut matches NPCs to voices by name. If there's no direct match it falls back to a
race/gender-appropriate NPC voice, and finally to a narrator voice for unnamed speakers.

### Reassigning a voice

Open `/ek` → the **Voices** tab. Search across gender, race, name, and voice, then
reassign the voice of any NPC you've encountered. You can also do this on the fly from the
voice selector attached to the dialogue window.

### Phonetic corrections

Open `/ekconfig` → **Text** → **Pronunciation list** to add pronunciation rules for names and
terms the engine mispronounces.

### Custom voice files (optional)

If you supply your own voice files, name them so the plugin can auto-assign them:

```
GENDER_RACES_NAME.wav
```

- `Male_Hyur_Thancred.wav` — a specific named NPC.
- `Male_Hyur-Elezen-Miqote_NPC1.wav` — random NPCs of those races (one is chosen at first
  encounter if several match).
- `Narrator.wav` — the fallback for speaker-less dialogue and unmatched NPCs.

### Characters page

Saved audio clips are managed per character on the **Characters** tab of the Echokraut window
(`/ek`). The music-note button in the dialogue toolbar opens the page of the character who is
speaking. See [Characters tab](#characters-tab).

---

## 7. Settings reference

Open the **Echokraut** window with `/ek` (it opens on **Home**; `/ekconfig` opens it on
**Settings**). Typing the command again while the window shows that tab closes it. Its
top-level tabs are **Home**, **Characters**, **Voices**, **Engine**, **Settings**, and (with
developer mode) **Developer**. In *Audio Files Only* mode the **Voices** tab (and the
**Chat** section and the **Pronunciation list**) are hidden — there's no live generation to
configure.

### Home tab

- The engine status (engine, Local/Remote, online/offline, model and wrapper version) with
  **Start**/**Stop** for a local engine and **Engine settings**.
- **Playback**: **Enabled** (master on/off switch) and the volume. **What is voiced**:
  Dialogue, Battle dialogue, NPC Bubbles, Chat, and **Details in Settings**.
- The **Last spoken line** (speaker, race, gender, voice and the text) with **Edit this
  character**.
- The version, **What's new** (the changes of this version), **Discord**, and a command hint.

### Characters tab

**The list** shows every character Echokraut has met in your client language: name, race and
gender, voice, and the clips saved / total. **Search** matches the name or the voice;
**Show** switches between NPCs and players; **Quests** limits the list to one quest type. The
footer counts the saved clips of the listed characters and has **Generate all missing**, which
creates every missing clip of the listed characters (it turns into **Stop** while it runs).

Click a character to open **its page**:
- **Back** returns to the list, **<** / **>** step to the previous / next character of the
  list (wrapping around).
- **Voice**, **Volume**, **Voice this character** and, under **Advanced**, **Race** and
  **Gender** (the game's own value is marked "(game)"). Every change is saved at once; there is
  no Save button.
- The **Game voice** line shows whether a game voice is used for this character.
- **Voice clips**: **Generate missing** and **Delete saved** (asks first) for all clips of the
  character. The clips are grouped by quest type; click a group to open or close it. Each clip
  row can play or regenerate the clip and shows one line of the text; click the text to read
  the full line.

Without a TTS engine (*Audio Files Only*) clips can still be played and deleted, but not
generated, and the voice, race and gender cannot be changed.

**Edit this character** on Home and the music-note button in the dialogue toolbar open the
page of that character.

### Settings tab

The tab opens on an overview: one line per section with a short summary of what is on, for example *Chat on, 3 of 11
channels*. Click a section to open its page. Each page has **Back** (to the overview) and
**Previous** / **Next**, which step through the sections and wrap around from the last to
the first. The open page stays open when you switch to another tab and back.

**Dialogue**
- **Voice dialogue**, **Voice battle dialogue**, **Cancel voice on text advance**,
  **Auto-advance dialogue after speech completes**.
- **Voice player choices in cutscenes** and **outside cutscenes**.
- **Voice retainer dialogue**, **Queue battle dialogue**.
- **Join sentences split across dialogue boxes**.
- **Hide UI in cutscenes**, **Show Play/Pause, Stop and Mute buttons in dialogue**.
- **Streaming generation** — play audio while it's still generating; off = wait for the
  full clip (see [Everyday use](#3-everyday-use)). Applies to both engines.

**NPC Bubbles**
- **Voice NPC bubbles**, **Voice bubbles in cities**, **Use camera as 3D sound source**.

**Chat** *(hidden in Audio Files Only mode)*
- **Voice chat** and a **Detect Language API key** (from detectlanguage.com).
- The chat channels: your own chat, Say, Yell, Shout, Free Company, Tell, Party, Alliance,
  Novice Network, linkshells, and cross-world linkshells — each toggled independently.

**3D audio**
- **Voice dialogue in 3D space** and **Voice chat in 3D space**.
- **Audible range** — one slider for every voice played in 3D (dialogue, chat, bubbles).

**Text**
- **Remove stutters** / **Remove punctuation** — clean up the text before TTS (removing
  punctuation may reduce speech hallucinations).
- **Pronunciation list** — opens the pronunciation rules (see below); **Back** returns to Text.

**Storage and sharing**
- The **Local audio directory path**, **Search for audio locally before generating** and
  **Save generated audio locally**. The folder is created when the first clip is saved; a
  relative path or a folder that can't be created means clips are not saved (the Dalamud log
  says so once).
- **Help complete the community dialogue database** — reports the NPC line, its language
  and who says it, so lines missing from Echokraut's data can be found and added. Your
  character name is replaced by a placeholder before sending, nothing about you is sent,
  and nothing you write or choose yourself — chat included — is ever reported. On by
  default; switch it off here.
- **Google Drive**: Send dialogue lines to Ren Nagasaki's share, Upload (requires local
  save), Download from share, Download periodically, the share link, and **Download now**.
- **Audio package**: export and import of audio packages.

**Reset Data**
- **Reset mapping**: pick what to clear (mapped NPCs, players or bubbles) and press the
  button twice to confirm.
- **Reload voices**, **Wipe database & local audio**.

**Developer**
- **Developer mode** — shows the maintainer tools (the **Developer** tab with Game Data
  Tools and the logs, custom engine data). Off by default.

### Engine tab
- The line **Engine: EchokrauTTS** (the AllTalk / EchokrauTTS selector only while AllTalk is
  your engine) and the **mode** buttons (Local TTS / Remote Server / Audio Files Only); the
  chosen mode is shown in gold.
- **Local instance** (the engine status on the right; install path, **TTS engine** dropdown,
  Install/Update with the version, Start/Stop, auto-start) with **[+] Advanced** below it,
  closed by default: response cache and the options of the chosen sub-engine. **Remote
  connection**: base URL + Test. In **Audio Files Only** mode it only points to
  **Settings → Storage and sharing**.
  See [Switching from AllTalk](#4-switching-from-alltalk-to-echokrautts) and
  [Switching sub-engines](#5-switching-sub-engines-inside-echokrautts).

### Voices tab

All voices in one list that you scroll through with the mouse wheel or the scrollbar. The
**Search** box matches the voice name and its note. Each row lets you switch the voice on or
off and set its **Volume**; the narrator voice is marked "(Narrator)". Per-character settings
(voice, volume, on/off) live on the character's page on the [Characters tab](#characters-tab).

**Configure** opens the voice's own page in the same window. Left: enabled, use as random NPC
voice, use as narrator voice, adult / child / elder voice, a note and the volume, plus **Play voice
sample** (it turns into **Stop** while the sample plays). Right: the allowed genders and races, each
with a reset button. Every change is saved at once, there is no Save button. **Back** returns to
the list; the arrows step to the previous or next voice of the (searched) list and wrap around.

**Voice sources** (next to the search) opens a page with the **Voice pack** download (curated,
freely-licensed voices for your engine's voice folder; it asks before replacing existing voices)
and the opt-in **Game voice reference** for EchokrauTTS (voiced lines of the same NPC from your own
game install, in memory only) with its index build. With developer mode the page also shows the
Whisper and voice-actor options and the **Game voice characters...** button.

### Pronunciation list (Settings → Text)

Manage **phonetic corrections** — pronunciation fixes for names and terms the engine gets
wrong. Each rule maps an **Original** text to a **Corrected** text: add one with the *New
original* / *New corrected* fields and **Add**, filter the existing list (one scrollable
list, no pages), and **Delete** any row. Corrections are applied to the text before it's handed to the TTS engine.

### Developer tab

Only with developer mode: buttons for **Game Data Tools** and **Game voice characters**, then
a per-source log viewer (Talk, Battle Talk, Bubbles, Chat, Cutscene, Choice, Backend) for
seeing exactly what Echokraut did with a given line — useful when reporting an issue. The
live-generation-only sources are hidden in Audio Files Only mode. Each entry takes one line;
click it to read the full entry. The checkboxes above the list show or hide debug, error and
ID 0 entries and keep the list at its newest entry ("Always jump to bottom").

---

## 8. Commands reference

| Command | What it does |
|---------|--------------|
| `/ek` | Opens the **Echokraut** window (Home) |
| `/ekconfig` | Opens the **settings** of the Echokraut window |
| `/ekfirst` | Opens the **first-time setup wizard** |
| `/ekdata` | Opens the **Game Data Tools** window |
| `/ekt` | Toggles the whole plugin on/off |
| `/ekttalk` | Toggles dialogue voicing |
| `/ektbtalk` | Toggles battle dialogue voicing |
| `/ektbubble` | Toggles bubble voicing |
| `/ektchat` | Toggles chat voicing |
| `/ektchoice` | Toggles player choice voicing |
| `/ektcutschoice` | Toggles cutscene choice voicing |

---

## 9. Troubleshooting

**Local install won't start.** Make sure the install path has no spaces or dashes, and
that you have enough free disk space. On Windows the install is automated; wait for it to
finish before clicking **Start**.

**Remote mode won't connect.** Re-check the base URL and click **Test** — you need the
result **Connection successful**. If the URL changes, the previous successful test is invalidated
and you must test again.

**No sound at all.** Confirm the plugin is enabled (`/ekt`), the specific voicing type is
toggled on, and the in-game **Voice** volume slider isn't at zero.

**Crackling or stuttering with local EchokrauTTS + XTTS on a weak GPU.** This is a known
symptom of the GPU generating slower than real time. Recent versions prebuffer audio to
smooth it out; if it persists on long lines, turn off **Streaming generation** on the
Settings page **Dialogue** (full buffering) — it avoids the crackle at the cost of a short delay before
playback. This works for EchokrauTTS too, not just AllTalk.

**Voice sounds wrong for an NPC.** Reassign it in the **Voices** tab, or add a
[phonetic correction](#phonetic-corrections) if it's a pronunciation issue.

---

Still stuck? Report issues on
[GitHub](https://github.com/RenNagasaki/Echokraut/issues) or ask on the
[Discord](https://discord.gg/5gesjDfDBr) (preferred).
