---
tagline: Voices the unvoiced NPC dialogue of Final Fantasy XIV with text-to-speech.
summary: Echokraut is a free, unofficial Dalamud plugin for Final Fantasy XIV. It voices NPC dialogue, battle talk, speech bubbles and chat with a local or remote TTS engine.
---

## features

- **Dialogue voicing:** Unvoiced NPC dialogue, battle talk, retainers and your own dialogue choices are read aloud, each switchable on its own.
- **3D chat and bubbles:** Chat messages and NPC speech bubbles play in 3D space, so only speakers near you are audible.
- **Auto-advance:** Dialogue moves on by itself when the voiced line ends, so unvoiced cutscenes play like voiced ones.
- **Automatic voice matching:** NPCs get a voice by name, then by race and gender, with a narrator voice as the last fallback.
- **Two TTS engines:** EchokrauTTS and the legacy AllTalk_TTS run on your own machine, on another machine, or not at all in audio-files-only mode.
- **Native game UI:** Every window is a native FFXIV-style window, translated into English, German, French and Japanese.

## details

Echokraut is a free, unofficial third-party plugin for the Dalamud plugin framework and is not affiliated with Square Enix. The speech comes from EchokrauTTS, built for Echokraut, in Local, Remote or Audio Files Only mode. Existing AllTalk_TTS setups keep working; AllTalk is offered only while it is your engine, and switching to EchokrauTTS is final.

Most local sub-engines want an Nvidia GPU on Windows or an AMD GPU on Linux with 6 GB of VRAM or more. EchokrauTTS also ships the CPU sub-engine MOSS, which leaves the graphics card to the game at lower audio quality, and Remote mode moves generation to another machine entirely.

On install Echokraut downloads a curated pack of freely licensed reference voices. Generated lines can be cached on disk, shared through Google Drive and managed per character on the Characters tab of the Echokraut window, where you replay, regenerate or delete them and change the voice, volume, race or gender. The music-note button in the dialogue toolbar opens the page of the character who is speaking.

While you talk to NPCs, Echokraut reports the dialogue line, its language and the speaking NPC to a community database, so missing lines can be added to the plugin's data. Your character name is replaced by a placeholder and chat is never sent; you can switch this off under Settings, Storage and sharing.

## install

1. Add this custom repository to Dalamud's experimental plugin sources:

```
https://raw.githubusercontent.com/RenNagasaki/MyDalamudPlugins/master/pluginmaster.json
```

2. Search for Echokraut in the Dalamud plugin installer and install it.
3. Follow the first-time wizard: choose the engine and mode, then configure and test it.
4. Open the Echokraut window at any time with `/ek` (its settings with `/ekconfig`); your characters and their voice clips are on its Characters tab.

## requirements

- Final Fantasy XIV with XIVLauncher and Dalamud
- For local generation: an Nvidia GPU on Windows or an AMD GPU on Linux, 6 GB VRAM or more recommended
- Without a suitable GPU: the CPU sub-engine MOSS or a remote EchokrauTTS or AllTalk_TTS server

## faq

### Do I need a graphics card?

No. The CPU sub-engine MOSS of EchokrauTTS runs without one at lower audio quality, and Remote mode uses a server on another machine.

### Which game languages are supported?

English, German, French and Japanese game clients.

### Can I turn off the dialogue reporting?

Yes, under Settings, Storage and sharing. Your character name is never sent and chat is never included.
