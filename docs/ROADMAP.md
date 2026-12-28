# Echokraut roadmap

## Backlog

- [ ] EchoTests: developer-only Dalamud plugin (never released) that tests Echokraut and Echosync in the game without
  user input and without server actions. It spawns client-side NPCs, shows a dialogue, advances it and checks the result
  (e.g. mode and lips of the NPC after a cancelled line). It closes the gap of the E2E runs, which send their lines
  without a real NPC and dialogue window. Order:
  1. Spike on one client: one spawned NPC and one dialogue window without any server contact. Whether the Talk window
     opens, fills and advances that way is open and decides the whole idea.
  2. Echokraut scenes on the gaming PC (one client, with the speech engine).
  3. Echosync scenes on the Mac with two clients (already used for Echosync tests), no speech engine. Each client spawns
     its own NPC with the same name and text; both runs need a shared start and a merged result.
  - Limits: a click on a test NPC must never reach the server; real quests and cutscenes are only covered as far as
    their cases are rebuilt. "Echosync waits for the end of the voice" needs a simulated end or a separate check.
