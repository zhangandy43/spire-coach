![Spire Lodestar](images/banner.png)

# Spire Lodestar

> This project was called "Spire Coach" before. It was renamed because other mods use the same name. File names, folder names and the name shown inside the game stay as they are in v1.0.1 and change with the next version.

[简体中文](README.md) | English

Spire Lodestar is a decision support mod for *Slay the Spire 2*. A neural network trained with reinforcement learning evaluates the current situation, and a ★ marks the recommended action. The mod only gives advice. It does not play for the user and does not change the game.

> **Current version: v1.0.1**, for game versions v0.111.1 (default version) and v0.115.0 (beta version). See the [changelog](CHANGELOG.md).
>
> One package supports both versions. With any other version the mod stays off.
>
> **No need to start over:** the mod does not change or delete existing saves. When mods are used for the first time, the game copies the existing saves, including an unfinished run. If mods have been used before, the game shows the saves from that time; the others are still there. If your progress is missing, it can be copied by hand: see [Save files](#save-files).

![Hints in combat](images/combat.en.jpg)

*Combat (a test fight): the ★ marks the recommended next action, a ☆ every other card the model expects to be played this turn, "▼ Target" the recommended target. Equal cards can all be marked, even if not all of them will be played. The top right corner shows the HP that would be lost if the turn ended now; "Safe" means none.*

![Card reward](images/reward.en.jpg)

*Card reward: several ★ mean that the options are about equal; a number is the estimated win chance lost against the best option, in percentage points.*

![Hints on the map](images/map.en.jpg)

*Map: the ★ marks the recommended next location.*

![Details panel](images/details.en.jpg)

*Details panel, here with two players: team status, list of recommendations, enemy intents and the road ahead. The win chance is an estimate for the model's own play.*

## Features

| Context | Description |
|---|---|
| Combat | A ★ marks the recommended next action: the card to play and its target, the potion to use, or ending the turn; a ☆ marks every other card the model expects to be played this turn, without an upper limit; equal cards can all be marked |
| Damage warning | Shows the HP that would be lost if the turn ended now; if a player would die, the Block that player is missing |
| Card rewards, upgrades, card removal, shop | Recommends an option and shows ratings; several ★ mean that the options are about equal |
| Card selection screens, map, events, rest sites | Recommends an option |
| Card bundles, list of rewards | Recommends the bundle to take; on the list of rewards the next thing to take and, when the potion belt is full, whether to use, discard or leave a potion |
| Chest relics | Recommends the relic to take; in single player the advice can also be to skip it |
| Details panel | Team status, enemy intents and the road ahead; with one or two players also the win chance the model estimates for its own play; the display in the top right corner is off by default and can be switched on in the settings |
| Reload hints (off by default) | Suggests another way when a fight is replayed and says when reloading is the better choice |

- All official characters of both versions, single player and co-op with two to four players.
- The situation is evaluated again after every action; earlier advice need not have been followed.
- Hints are shown on the user's own screen only. Other players need the same game version, but not the mod.
- The kinds of advice and the displays on the game screen can be switched on or off separately in the settings.
- Keys: F12 shows or hides the hints (also the usual Steam screenshot key), Shift + F12 opens the details panel, Ctrl + F12 the settings.

## Compatibility

| Item | Description |
|---|---|
| Game version | v0.111.1 (default version) and v0.115.0 (beta version), with one package. After a game update it switches itself off until it has been updated |
| Co-op | All players need the same game version; the other players do not need the mod |
| Operating system | Windows; macOS and Linux have not been tested yet |
| Languages | English and Chinese, following the language of the game |
| Other mods | Not compatible with the older SpireNet Advisor; if it is loaded, this mod stays off and gives the reason in the main menu |
| Save files | With any mod loaded, the game uses separate save files. When mods are loaded for the first time, it copies the existing saves; from then on, progress with and without mods is kept separately |

## Installation

**Before installing:** check that the main menu shows game version v0.111.1 or v0.115.0.

**Steam Workshop:** open the [Spire Lodestar page on the Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3865117443), click "Subscribe", and start the game after Steam has finished the download. Do not keep a Workshop subscription and a manual installation at the same time.

**By hand:**

1. Close the game.
2. Download `SpireCoach-v1.0.1.zip` from [Releases](https://github.com/zhangandy43/spire-lodestar/releases) and extract it. The result is a folder `SpireCoach`.
3. In the Steam library, right-click *Slay the Spire 2* and choose Manage, Browse local files.
4. In the folder that opens, create a folder `mods` if there is none, and put the folder `SpireCoach` into it. `mods\SpireCoach` must directly contain `SpireCoach.dll` and `SpireCoach.json`.
5. Start the game. When mods are used for the first time, the game asks whether to load them. After confirmation the game closes; start it again.

The finished mod is also in the folder [mod/SpireCoach](mod/SpireCoach) of this repository, with the same contents as the archive. To build from source, see [source/BUILD.md](source/BUILD.md).

## Save files

This mod does not change or delete existing saves. With any mod loaded, the game uses separate save files, apart from those used without mods.

- **First time with mods:** the game copies the existing saves, including progress, run history and an unfinished run, and says so in the main menu. With Steam Cloud on, the game may remove the files just copied during the same start, and the main menu then does not show your progress. From v1.0.1 on, this mod prevents that: the copied files are kept, and the game uploads them to Steam Cloud. If the cloud already holds saves with mods, those take precedence. This was tested with a simulated cloud, not yet with Steam Cloud itself.
- **Mods used before:** the game does not copy again and shows the saves from the earlier use of mods. The other saves are still there and can be seen when all mods are switched off.

If your progress is missing, it can be copied by hand:

1. Close the game. In the Steam library, right-click Slay the Spire 2, choose Properties and switch Steam Cloud off. Otherwise the cloud decides when the game starts, and the copied files are removed or replaced.
2. Open `%APPDATA%\SlayTheSpire2\steam` and find the folder whose name is a number. First copy this whole folder to another place as a backup.
3. Inside that folder, copy `profile1` into the folder `modded` and replace the files of the same name. Progress made with mods before is then only in the backup. The second and third save slots are `profile2` and `profile3`.
4. Start the game, check the progress, close the game and switch Steam Cloud on again.

## Removal

- Workshop: unsubscribe.
- Manual installation: close the game and delete the folder `SpireCoach` inside `mods`.

Settings and records are kept in the folder that the game provides for the mod and are not deleted with it.

## How it works

The mod reads the situation from the running game (hand, piles, enemies, map and so on) and turns it into numbers. The neural network gives every possible action a score, and the mod marks the best one.

- **Network:** a single policy network with about 18.7 million parameters for all characters and one to four players. It was distilled from a full network with about 21 million parameters, which in turn was refined with reinforcement learning from the models released by SpireNet.
- **Computation:** written entirely in C#, inside the game, on the user's own processor. No Python, no graphics card, no other programs.
- **Privacy:** no network access, no data collected or uploaded. Advice and actions are noted in the game's own log; the mod keeps copies of the logs of the last 20 sessions, at most 8 MB each. Logs stay on the user's computer.

## Evaluation

Conditions: game version v0.115.0, Ascension 10, simulated games, every seat and every decision played by the network, no save reloading. The seeds were not used in training. A win requires defeating all bosses of act 3.

### Included network and full network

Both networks played one game on each of the same seeds.

| Mode | Included network | 95% confidence interval | Full network | Public player data (reference) |
|---|---|---|---|---|
| Single player | **88.3% (565 / 640)** | 85.6–90.5% | 89.5% (573 / 640) | 18.5% (11,450 runs) |
| Two players | **81.3% (195 / 240)** | 75.8–85.7% | 80.4% (193 / 240) | 10.8% (2,965 runs) |
| Three players | **92.3% (120 / 130)** | 86.4–95.8% | 94.6% (123 / 130) | 30.4% (843 runs) |
| Four players | **97.2% (104 / 107)** | 92.1–99.0% | 93.5% (100 / 107) | 62.0% (497 runs) |

All differences between the two networks are within the statistical error. With four players, 3 more seeds were left out because the simulator stopped.

### Default version v0.111.1

Results of the included network on game version v0.111.1: the five characters of this version in equal shares, seeds not used in training, all other conditions as above. Five runs that did not end, because the simulator stopped or a fight reached a deadlock, count as not won. The network was not trained separately for this version.

The Fool exists only in v0.115.0, so the two tables should not be compared directly. Without the Fool, the win rates on v0.115.0 are 91.0% in single player (485 / 533), 87.5% with two players (140 / 160), 92.3% with three (60 / 65) and 97.3% with four (36 / 37, where one run that did not end because the simulator stopped counts as not won); the differences from v0.111.1 are within statistical error.

| Mode | Included network | 95% confidence interval |
|---|---|---|
| Single player | **88.5% (531 / 600)** | 85.7–90.8% |
| Two players | **83.7% (251 / 300)** | 79.1–87.4% |
| Three players | **94.0% (188 / 200)** | 89.8–96.5% |
| Four players | **94.5% (189 / 200)** | 90.4–96.9% |

### Single-player win rate by character (v0.115.0)

| Character | Included network | Public player data (reference) |
|---|---|---|
| Ironclad | 92.5% (98 / 106) | 17.6% (2,484 runs) |
| Silent | 89.7% (96 / 107) | 19.0% (2,040 runs) |
| Defect | 93.5% (100 / 107) | 19.3% (1,692 runs) |
| Regent | 93.5% (100 / 107) | 24.7% (1,265 runs) |
| Necrobinder | 85.8% (91 / 106) | 21.1% (1,797 runs) |
| Fool | 74.8% (80 / 107) | 12.9% (2,172 runs) |

### Speed (v0.115.0)

Time from the moment the player can act until the ★ appears, measured in simulated games on the slow cores of one laptop at 60 frames per second.

| Mode | Median | 95% below | Longest |
|---|---|---|---|
| Single player (451 cases) | 0.019 s | 0.042 s | 0.072 s |
| Four players (133 cases) | 0.034 s | 0.067 s | 0.213 s |

After a card has been played, the next ★ appears once that card has been carried out. In co-op the ★ turns pale while a teammate's action is being carried out, until the new evaluation is ready. These waits are not included in the table.

### Notes and limits

- These win rates come from simulated games played by the network itself. **They are not the win rate of players who consult its advice.** Recommendations are estimates, can be wrong and do not guarantee a win.
- The evaluation ran in the training environment. In a check of 4,000 situations, the C# version inside the mod chose the same best action every time.
- Tests in the real game were automated and ran on Windows: single player, and co-op with two players on a single computer. Three and four players have been tested in simulation only.
- There is no advice for the card choice of Nightmare and for the Crystal Sphere divination; "No advice here" is shown at the top right. Card bundles were rare in training, so the advice on them is less certain.
- The network was trained on standard Ascension 10 runs of game version v0.115.0. It was not trained for other modes or for content added by other mods.
- Public player data is based on v0.115.0 runs exported from [Spire Codex](https://spire-codex.com): standard mode, Ascension 10, official characters, runs that passed the first floor; a run submitted by several of its players counts once. Skill levels and play styles vary; the figures are given for reference and are not a like-for-like comparison.

## Acknowledgements and third-party components

This project is built on the open-source work of [YuuLuo](https://github.com/YuuLuo), which is gratefully acknowledged.

| Component | Source | License |
|---|---|---|
| Base models, network architecture, and training code | [SpireNet](https://github.com/YuuLuo/spirenet), [SpireAdvisor](https://github.com/YuuLuo/spire-advisor) | MIT, Copyright (c) 2026 YuuLuo |
| Game-state reading components (SpireHost) and the build tool Publicizer | [SpireNet](https://github.com/YuuLuo/spirenet) | MIT, Copyright (c) 2026 YuuLuo |
| Statistics on player card picks and upgrades, and the small network in `side.bin` trained on public run records | [Spire Codex](https://spire-codex.com) | Subject to the terms of use of that site |

## Citation

If you use this project in research or derivative work, please also cite:

```bibtex
@software{spirenet2026,
  author = {YuuLuo},
  title  = {SpireNet: a reinforcement-learning agent for Slay the Spire 2},
  year   = {2026},
  url    = {https://github.com/YuuLuo/spirenet}
}

@software{spireadvisor2026,
  author = {YuuLuo},
  title  = {SpireAdvisor},
  year   = {2026},
  url    = {https://github.com/YuuLuo/spire-advisor}
}
```

## Feedback

Please submit bug reports and feature requests through [Issues](https://github.com/zhangandy43/spire-lodestar/issues) and state the game version, the mod version, the number of players and the situation in which the problem occurred.

The mod keeps the logs of the last 20 sessions, named by the time each session began; a new start does not overwrite them. "Save log" in the settings (Ctrl+F12) updates the log of the current session and opens the folder. Steam numbers and the path of the user folder are replaced, but the file still holds times, the graphics card, the system language, the installed mods and the course of the run, and other mods may have written player names. Issues are public: open the file and check it for personal information before attaching it.

## License

This project is released under the [MIT License](LICENSE). Portions derived from SpireNet and SpireAdvisor are copyright YuuLuo.

## Disclaimer

This is an unofficial community project. It is not affiliated with, endorsed by, or sponsored by Mega Crit. *Slay the Spire 2* and all related content are the property of Mega Crit. This repository contains no game files, game source code, or personal data of players; the game shown in the screenshots belongs to Mega Crit.

This project is maintained independently and is not an official version of SpireNet or SpireAdvisor. Model recommendations are provided for reference only.
