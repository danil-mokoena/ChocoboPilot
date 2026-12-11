# ChocoboPilot

*Kweh to the finish line.* A Dalamud plugin for Final Fantasy XIV that races your chocobo at the Gold Saucer: it queues for the race you pick, sprints within its stamina budget, dodges traps, slow zones and monsters, grabs coffers, uses items and abilities, and learns how early it has to react on your connection.

By Mokoena, from the same family as [FatePilot](https://github.com/danil-mokoena/FatePilot) and [GardenPilot](https://github.com/danil-mokoena/GardenPilot).

> **Version 0.1.0 is experimental.** It builds, passes its tests and the privacy audit, but has not yet been validated in game. Run one race watching it, and use the *Diagnostics* page (control test and report) before leaving it alone.

## Install

`/xlsettings` → *Experimental* → *Custom Plugin Repositories*, add

```
https://raw.githubusercontent.com/danil-mokoena/FatePilot/main/pluginmaster.json
```

then install **ChocoboPilot** from `/xlplugins`. Open it with `/chocobopilot`.

## Nothing starts on its own

Loading the plugin, logging in, entering a track or changing zones never starts anything. Only the **Start** button (or `/chocobopilot start`) does. **Stop**, `/chocobopilot stop`, logout, the rank target or the race limit end it, and nothing resumes when you log back in.

## What it does

- **Race page.** Progress, stamina with the reserve the pilot keeps, held item, abilities, speed, lead time, and what the pilot is deciding right now. Your chocobo's rank, experience and attributes.
- **Driving.**
  - *Sprint within the stamina budget.* It sprints while stamina is above a reserve that shrinks as the finish gets closer; on the final stretch it spends everything.
  - *Items.* Stamina items wait for the bar to drop; the others are used right after pickup.
  - *Lathered (optional, off by default since 0.3.2).* Above a hidden speed (raised by Endurance) stamina drains much faster. In races, easing off cost more time than the stamina it saved, so it is off unless you tick it. When on, the pilot lets go of the accelerator while the HUD shows Lathered, so it runs just under that line; if the HUD mark can't be read, it eases off when stamina drains far faster than in a calm sprint. Not on the final stretch.
  - *Abilities.* Each one when it pays off: Choco Cure with the bar low (adjustable, never wasting the heal) or on the final stretch, Esuna/Ease/Calm when the matching effect hits, Steal with empty hands, Choco Reflect only once the first coffers are behind (when the others have something to throw), Super Sprint on the final stretch, Dash and field abilities after the start.
  - *Dodging and collecting.* Traps, slow zones and monsters ahead in your lane are avoided, keeping the side chosen until the hazard is passed. The side is weighed: how far it is, whether another hazard waits there, and whether a coffer lies that way; two panels in a row are passed on the same side. Since 0.3.3 the race's left and right are answered crosswise, because in game the straight answer turned the chocobo the other way; *Swap left/right* goes back to the old answer if your race turns the wrong way (check with *Turn left* under Diagnostics). Coffers and boosts are collected only when nothing dangerous is in the way. A trap or slow zone still in your path when it gets close is jumped over, and the floating golden coffers are jumped up to (the jump key is answered to the game's movement code as well, which is where it is read; *Jump* under Diagnostics tests it).
  - *Track markers.* Red traps, purple slow zones, orange monsters and gold coffers are ringed on screen; the one the pilot is reacting to pulses.
- **Lag compensation.** Between seeing an obstacle and the server accepting your turn, time passes: ping, frames and the game's own input delay. The pilot reacts that much earlier. With *Learn automatically* on, a dodge that still ends in a hit raises the lead time, and a run of clean dodges lowers it a little. Nothing is measured over the network. Or set it yourself with the slider (0–600 ms).
- **Queue.** Opens the Duty Finder on the race you picked, joins, accepts the pop and closes the results. Repeat until stopped, stop at a rank target (40 by default) or after a number of races. Turn queueing off to have it only drive races you join yourself.
- **History.** The last 30 races: track, place, experience gained and lead time. Local only.
- Six languages: English, 日本語, Deutsch, Français, Português (Brasil), Español. Same themes as FatePilot.

## How it drives

ChocoboPilot uses the game's own race controls. While the race input step runs, the game asks whether forward, left or right are held, and the pilot answers; everywhere else the game reads your real keys. No keystrokes are simulated and the game window is never pulled to the front. Items and abilities go through the same check the game makes when you press the button.

## Privacy

No network, no telemetry, no account data. See [SECURITY.md](SECURITY.md).

## Build

```
pwsh -File build.ps1 -Dotnet <path to dotnet>
```

Builds, runs the tests and the privacy audit, and packages the plugin. `-ValidateOnly` skips packaging. Translations live in `translations.json`; run `update-translations.ps1` after editing it.

## Support

If ChocoboPilot saves you some laps, you can [buy my cat a treat](https://ko-fi.com/mokoena).
