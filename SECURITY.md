# ChocoboPilot — privacy and security

**No network, no telemetry.** ChocoboPilot never opens a connection, never sends anything anywhere and has no update or analytics endpoint. Lag compensation is learned from what happens in the race (a dodge that still ends in a hit), never by measuring the network.

**What it reads from the client.**
- The race director while you are on a track: race state, progress, your stamina and race statuses, the held item, your chocobo's abilities, the racers' places.
- Objects within 60 yalms on the track (traps, slow zones, monsters, coffers), with their English names from the client data to tell them apart.
- Your chocobo's rank, experience and attributes as the game last received them.
- Whether you are queued, and whether the Duty Finder, the duty pop or the race results window is open.
- The race HUD's texts and texture names, to see the "Lathered" mark.

It never reads character names, chat, account or content identifiers.

**What it stores.** Only in its own Dalamud configuration file: your settings, the learned lead time and the last 30 races (time, track, place, experience gained, lead time).

**What it does in the game.** Only after you press *Start* (or use `/chocobopilot start`). Loading the plugin, logging in, entering a track or changing zones never starts it; *Stop*, `/chocobopilot stop`, logout, the rank target or the race limit end it.
- On a track, while the game runs the race's own input step, the game asks its input system whether forward, back, left, right or jump are held; ChocoboPilot answers those questions with the pilot's choice. Outside that step every answer is the real keyboard's, so menus, chat and everything else are untouched. No keyboard input is simulated, no window messages are sent, and the game window is never brought to the front. Stopping hands control straight back to you.
- Opens the Duty Finder on the race roulette you picked, and presses Join only when everything ticked is a chocobo race.
- Uses the held item and the chocobo's active abilities through the race director, after the game's own "can I use this?" check.
- Optionally (on by default) opens the Duty Finder on the race you picked, presses Join, accepts the duty pop and closes the results window.

The *Diagnostics* page can hold one steering command for one second on a track, to check that control reaches the game.

**Checks.** `build.ps1` runs the tests and a privacy audit of the source and the compiled binaries: no network, file, process, registry, native or dynamic-loading APIs, no simulated OS input (`SendInput`, `SendMessage`, `PostMessage`, `SetForegroundWindow`), only reviewed hooks (the race director's input step and the input system's "is this held" queries, changed only inside that step), no account identifiers, every text translated in all six languages.
