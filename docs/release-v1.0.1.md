*The English text follows below the Chinese one.*

# 尖塔教练 v1.0.1

尖塔教练（Spire Coach）是《杀戮尖塔 2》的决策辅助模组。模组以神经网络评估当前局面，并以 ★ 标示推荐的行动。

本版更新：药水栏已满时，注明丢掉或先喝掉哪一瓶、换取哪一瓶；不再推荐当下没有任何效果的药水；修正一处使 ★ 延迟出现的错误；首次使用模组时，避免游戏复制的存档在开启 Steam 云时被移除；自动保留最近 20 次游戏的日志；说明中新增存档的处理方式。详见[更新日志](https://github.com/zhangandy43/spire-coach/blob/v1.0.1/CHANGELOG.md)。

**不用重开存档：** 本模组不会改动或删除原有存档。首次使用模组时，游戏会复制原有存档，包括未完成的对局；曾使用过模组时，游戏显示此前的模组存档，原有存档仍在。如未见原有进度，可手动复制，步骤见 [README](https://github.com/zhangandy43/spire-coach/blob/v1.0.1/README.md)。

**适用于游戏版本 v0.111.1（正式版）与 v0.115.0（测试版）。**

同一安装包支持以上两个版本。游戏更新到其他版本后，模组自动停用，并在主菜单说明原因。

## 主要功能

- 战斗：★ 标示推荐的下一步行动，“▼ 目标”标示推荐目标，☆ 标示模型预计本回合还会打出的所有卡牌，相同的卡牌可能全部标出。
- 卡牌奖励、升级、移除、商店、选牌界面、地图、事件与休息处：标示推荐选项。卡牌包、奖励列表与宝箱遗物亦提供建议；药水栏已满时提示使用、丢弃或放弃药水。
- 右上角显示此刻结束回合将损失的生命；有玩家会因此死亡时，显示其缺少的格挡。
- 支持两个版本的全部官方角色、单人模式与二至四人联机模式；其他玩家无需安装，但游戏版本须相同。
- 提供中文与英文界面。

快捷键：F12 显示或隐藏提示（也是 Steam 默认的截图键），Shift + F12 打开详细面板，Ctrl + F12 打开设置。

## 安装

### Windows

1. 确认游戏版本为 v0.111.1 或 v0.115.0，然后关闭游戏。
2. 从本页下方的 Assets 下载 `SpireCoach-v1.0.1.zip` 并解压，得到 `SpireCoach` 文件夹。“Source code”为源代码，不能直接安装。
3. 在 Steam 库中右键单击《杀戮尖塔 2》，选择“管理”→“浏览本地文件”。
4. 在打开的文件夹中找到 `mods` 文件夹；如不存在，请新建。
5. 将 `SpireCoach` 文件夹放入 `mods`。完成后，`mods\SpireCoach` 中应直接包含 `SpireCoach.dll`、`SpireCoach.json` 及其余全部文件。
6. 启动游戏。首次使用模组时，游戏会询问是否加载模组；确认后游戏自行关闭，请再次启动。

安装成功后，进入一局游戏时，顶栏显示“详细”与“提示”两个按钮。

### macOS

本版本尚未在 macOS 上测试，不保证可用。游戏在 macOS 上从 `SlayTheSpire2.app/Contents/MacOS/mods` 读取模组；如自行尝试，请将 `SpireCoach` 文件夹放入该处，并从 Steam 启动游戏。

### Linux

本版本尚未在 Linux 上测试，暂不提供安装说明。

### 说明

- 使用任何模组时，游戏采用独立的存档。首次加载模组时，游戏会复制原有存档；此后，使用模组与不使用模组时的进度分别保存。这是游戏自身的机制。
- 请勿同时保留手动安装与创意工坊两种安装方式。
- 请勿与旧版 SpireNet Advisor 同时启用。检测到旧版时，本模组不启用。

## 移除

1. 关闭游戏。
2. 删除 `mods` 中的 `SpireCoach` 文件夹。

模组的设置与记录保存在游戏为模组提供的文件夹中，不会随之删除。如需一并清除，请在移除前通过设置中的“保存日志”打开该文件夹，关闭游戏后将其删除。

## 本模组不做的事

- 不代替玩家操作，不修改游戏内容。
- 不访问网络，不收集、不上传数据。
- 不启动其他程序；保存日志后，由游戏自带的功能打开所在文件夹。

## 已知限制

- 推荐结果为模型的估计，可能有误，不保证获胜。
- 夜魇的选牌与水晶球占卜不提供建议，右上角显示“这里没有建议”。卡牌包在训练中出现较少，相应建议的把握较低。
- 估计胜率仅适用于单人与双人模式，表示由模型自行操作时的胜率，并非玩家的胜率。详细面板中会显示该数值；屏幕右上角的显示默认关闭。
- 重来提醒默认关闭。
- 队友行动期间，★ 暂时变淡，待新的评估完成后恢复。
- 模型以进阶 10 的标准对局训练，未针对其他模式或其他模组新增的内容训练。
- 实际游戏中的测试以自动操作在 Windows 上进行，包括单人模式，以及在同一台电脑上进行的双人联机；三人与四人模式仅在模拟环境中测试。

评测方法与结果见 [README](https://github.com/zhangandy43/spire-coach/blob/v1.0.1/README.md)。

## 问题反馈

请提交至 [Issues](https://github.com/zhangandy43/spire-coach/issues)，并注明游戏版本、操作系统、玩家人数与发生问题的场景。模组自动保留最近 20 次游戏的日志，设置中的“保存日志”可打开所在文件夹。Steam 账号编号与用户文件夹的路径会被替换，但日志中仍包含时间、硬件、已安装的模组与对局过程，也可能含有玩家名称。Issues 对所有人公开，附上日志前请先打开文件检查。

## 致谢

本项目基于 [YuuLuo](https://github.com/YuuLuo) 的开源项目 [SpireNet](https://github.com/YuuLuo/spirenet) 与 [SpireAdvisor](https://github.com/YuuLuo/spire-advisor)（MIT 许可证）开发。玩家选牌与升级的统计数据来自 [Spire Codex](https://spire-codex.com)。谨此致谢。

本项目采用 MIT 许可证，全文见压缩包中的 `LICENSE.txt`。

本项目为非官方社区作品，与 Mega Crit 不存在隶属关系，亦未获其认可或赞助；亦非 SpireNet 或 SpireAdvisor 的官方版本。

---

# Spire Coach v1.0.1

Spire Coach (尖塔教练) is a decision support mod for *Slay the Spire 2*. A neural network evaluates the current situation, and a ★ marks the recommended action.

New in this version: with a full potion belt, the potion to discard or to use first and the one to take are named; potions that would have no effect at the moment are no longer recommended; an error that delayed the ★ is fixed; the saves copied by the game when mods are used for the first time are no longer lost with Steam Cloud on; the logs of the last 20 sessions are kept; the instructions explain how save files are handled. See the [changelog](https://github.com/zhangandy43/spire-coach/blob/v1.0.1/CHANGELOG.md).

**No need to start over:** the mod does not change or delete existing saves. When mods are used for the first time, the game copies the existing saves, including an unfinished run. If mods have been used before, the game shows the saves from that time; the others are still there. If your progress is missing, it can be copied by hand: see the [README](https://github.com/zhangandy43/spire-coach/blob/v1.0.1/README.en.md).

**For game versions v0.111.1 (default version) and v0.115.0 (beta version).**

One package supports both versions. After a game update the mod switches itself off and gives the reason in the main menu.

## Main features

- Combat: a ★ marks the recommended next action, "▼ Target" the recommended target, and a ☆ every other card the model expects to be played this turn; equal cards can all be marked.
- Card rewards, upgrades, card removal, shops, card selection screens, map, events and rest sites: the recommended option is marked. There is also advice for card bundles, the list of rewards and chest relics; with a full potion belt it says whether to use, discard or leave a potion.
- The top right corner shows the HP that would be lost if the turn ended now; if a player would die, the Block that player is missing.
- All official characters of both versions, single player and co-op with two to four players. Other players need the same game version, but not the mod.
- Interface in English and Chinese.

Keys: F12 shows or hides the hints (also the usual Steam screenshot key), Shift + F12 opens the details panel, Ctrl + F12 opens the settings.

## Installation

### Windows

1. Check that the game version is v0.111.1 or v0.115.0, then close the game.
2. Download `SpireCoach-v1.0.1.zip` from the Assets below and extract it. The result is a folder `SpireCoach`. "Source code" cannot be installed directly.
3. In the Steam library, right-click *Slay the Spire 2* and choose Manage, Browse local files.
4. In the folder that opens, find the folder `mods`. Create it if there is none.
5. Put the folder `SpireCoach` into `mods`. Afterwards `mods\SpireCoach` must directly contain `SpireCoach.dll`, `SpireCoach.json` and all other files.
6. Start the game. When mods are used for the first time, the game asks whether to load them. After confirmation the game closes; start it again.

When the mod is installed correctly, the top bar shows the two buttons "Details" and "Hints" during a run.

### macOS

This release has not been tested on macOS and may not work there. On macOS the game reads mods from `SlayTheSpire2.app/Contents/MacOS/mods`. To try it, place the folder `SpireCoach` there and start the game from Steam.

### Linux

This release has not been tested on Linux. No installation instructions are provided yet.

### Notes

- With any mod loaded, the game uses separate save files. When mods are loaded for the first time, the game copies the existing saves; from then on, progress with and without mods is kept separately. This is a function of the game itself.
- Do not keep a manual installation and a Workshop subscription at the same time.
- Do not enable this mod together with the older SpireNet Advisor. If the older mod is loaded, Spire Coach stays off.

## Removal

1. Close the game.
2. Delete the folder `SpireCoach` inside `mods`.

Settings and records are kept in the folder that the game provides for the mod and are not deleted with it. To remove them as well, open that folder through "Save log" in the settings before removing the mod, close the game, and delete the folder.

## What the mod does not do

- It does not play for the user and does not change the content of the game.
- It does not access the network and does not collect or upload data.
- It does not start other programs. After a log has been saved, the game's own function opens the folder.

## Known limits

- Recommendations are estimates of a model. They can be wrong and do not guarantee a win.
- There is no advice for the card choice of Nightmare and for the Crystal Sphere divination; "No advice here" is shown at the top right. Card bundles were rare in training, so the advice on them is less certain.
- The estimated win chance is available with one or two players only. It refers to the model playing by itself, not to the user. The details panel shows it; the display in the top right corner is off by default.
- Reload hints are off by default.
- While a teammate's action is being carried out, the ★ turns pale until the new evaluation is ready.
- The model was trained on standard runs at Ascension 10. It was not trained for other modes or for content added by other mods.
- Tests in the real game were automated and ran on Windows: single player, and co-op with two players on a single computer. Three and four players have been tested in simulation only.

For the evaluation method and results, see the [README](https://github.com/zhangandy43/spire-coach/blob/v1.0.1/README.en.md).

## Feedback

Please use [Issues](https://github.com/zhangandy43/spire-coach/issues) and state the game version, the operating system, the number of players and the situation in which the problem occurred. The mod keeps the logs of the last 20 sessions; "Save log" in the settings opens their folder. Steam numbers and the path of the user folder are replaced, but the file still holds times, hardware, installed mods and the course of the run, and may hold player names. Issues are public: open the file and check it before attaching it.

## Credits

This project is built on the open-source projects [SpireNet](https://github.com/YuuLuo/spirenet) and [SpireAdvisor](https://github.com/YuuLuo/spire-advisor) by [YuuLuo](https://github.com/YuuLuo) (MIT License). Statistics on how players pick and upgrade cards come from [Spire Codex](https://spire-codex.com). Their work is gratefully acknowledged.

This project is released under the MIT License. The full text is in `LICENSE.txt` inside the archive.

This is an unofficial community project. It is not affiliated with, endorsed or sponsored by Mega Crit, and it is not an official version of SpireNet or SpireAdvisor.
