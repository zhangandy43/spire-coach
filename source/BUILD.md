# Building Spire Coach

The mod is one .NET 9 library (`SpireCoach.dll`) without packages, native code or unsafe code. It needs the player's own copy of *Slay the Spire 2* v0.115.0 (beta version) to compile; the finished library runs on v0.111.1 and v0.115.0 (`Host/Versions.cs`, `Host/OlderCards.cs`). No file of the game is part of this repository.

## Contents

| Folder or file | Contents |
|---|---|
| `Net` | The neural network: reading the number files, input rows, layers, scores |
| `Net/Mechs` | Input modules that work out facts about cards, relics and enemies from the rows |
| `Answer` | From the scores to a recommendation |
| `Host` | From the state of the game to a question for the network; based on SpireHost from [SpireNet](https://github.com/YuuLuo/spirenet) (MIT, Copyright (c) 2026 YuuLuo) |
| `Mod` | Entry point, display, settings, storage |
| `SpireCoach.json` | The manifest of the mod |
| `tools/Publicizer` | Makes a copy of the game's library for the compiler, in which every member is public (from SpireNet, MIT) |
| `tools/NetCheck` | Checks the network without the game |
| `tools/check_texts.py` | Checks that every text exists in both languages |

The numbers of the network (`net-*.bin`, `side.bin`, `names.txt`, `points.txt`) are not in this folder. They are part of the finished mod in `mod/SpireCoach` at the top of the repository.

## Requirements

- .NET SDK 9
- The game folder `data_sts2_windows_x86_64`, which holds `sts2.dll`, `GodotSharp.dll` and `0Harmony.dll`
- Python 3.10 or later, only for `check_texts.py`

## Build

Run the commands in this folder. `GAME` stands for the full path of `data_sts2_windows_x86_64`, `WORK` for an empty folder of your choice.

1. Make the reference for the compiler. It is a changed copy of a game file: never publish it and never load it.

       dotnet run --project tools/Publicizer -c Release -- "GAME/sts2.dll" "WORK/reference/sts2.dll"

2. Build the mod.

       dotnet build SpireCoach.csproj -c Release -p:Out=WORK/build -p:GameData=GAME -p:Sts2Ref=WORK/reference/sts2.dll

   Two warnings (CS0649) are expected. They concern fields that only checks use.

`WORK/build/SpireCoach.dll` is the mod. The same sources, SDK version and game version should give the same file.

## Check

    python tools/check_texts.py .
    dotnet run --project tools/NetCheck -c Release -- FOLDER

`FOLDER` is the folder of the finished mod with the number files (`mod/SpireCoach`).

## Install

Put `SpireCoach.dll`, `SpireCoach.json` and the number files into the folder `mods/SpireCoach` of the game.

## Notes for reviewers

- The mod has access to members of the game that are not public (`IgnoresAccessChecksTo`). It uses them to read the state of the game.
- Harmony patches observe the game: which cards a prompt offers, which rewards are shown, what is drawn.
- `WarmUp.cs` calls `RuntimeHelpers.PrepareMethod`, so that .NET compiles existing methods while the game loads. No code is created or loaded at run time.
- On v0.115.0 all files are read and written through the game's `ModStorage`. v0.111.1 has no such class: there `Mod/Storage.cs` writes with the game's own `GodotFileIo` into the same folder, and only reads the game's log and the files of the mod.
- `COACH_TEST` is only set for test builds.
