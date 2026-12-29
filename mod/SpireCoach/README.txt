尖塔教练 1.0.1
==============

《杀戮尖塔 2》决策辅助模组，适用于游戏版本 v0.111.1（正式版）与 v0.115.0（测试版）。

游戏版本
  同一安装包支持 v0.111.1（正式版）与 v0.115.0（测试版），无需另行选择。在其他版本中，本模组不启用。
  联机时，所有玩家的游戏版本必须相同；其他玩家无需安装本模组。

不用重开存档
  本模组不会改动或删除原有存档。使用任何模组时，游戏采用独立的存档，与不使用模组时的存档分开。
  首次使用模组：游戏会复制原有存档，包括进度、对局记录与未完成的对局，并在主菜单说明。开启 Steam 云时，游戏可能在同一次启动中移除刚复制的存档，使主菜单中没有原有进度。自 v1.0.1 起，本模组会避免这种情况：保留复制的存档，并由游戏将其上传至 Steam 云；云端已有模组存档时，仍以云端为准。此功能已在模拟的云环境中测试，尚未在实际的 Steam 云上测试。
  曾使用过模组：游戏不再复制，显示此前使用模组时的存档。原有存档仍在，停用全部模组后即可看到。
  如未见原有进度，可手动复制：
    1. 退出游戏。在 Steam 库中右键单击《杀戮尖塔 2》，选择“属性”，关闭 Steam 云；否则游戏启动时会以云端的内容为准，复制的文件将被移除或替换。
    2. 打开 %APPDATA%\SlayTheSpire2\steam，找到以数字命名的文件夹，先将其整个复制到别处，作为备份。
    3. 在该文件夹中，将 profile1 复制到 modded 文件夹中，并替换同名文件。此前使用模组时的进度此后只保留在备份中。第二、第三个存档位对应 profile2 与 profile3。
    4. 启动游戏，确认进度后退出，再重新开启 Steam 云。

用途
  以 ★ 标示推荐的行动：战斗、卡牌奖励、卡牌包、奖励列表、升级与移除、商店、地图、事件、休息处与宝箱遗物。
  ☆ 标示模型预计本回合还会打出的所有卡牌。
  仅提供建议，不代替玩家操作，不修改游戏内容。推荐结果为估计，不保证获胜。

重来提醒（默认关闭）
  在设置中开启后，模组会记录一场战斗的打法；重打同一场战斗时，建议换一种打法；损失生命过多时，提示此时重来更为有利。

手动安装
  关闭游戏，将 SpireCoach 文件夹放入游戏目录下的 mods 文件夹；mods\SpireCoach 中应直接包含 SpireCoach.dll 与 SpireCoach.json。
  首次使用模组时，游戏会询问是否加载模组；确认后游戏自行关闭，请再次启动。

兼容性
  游戏更新后，模组自动停用，直至完成适配。
  与旧版 SpireNet Advisor 不兼容；检测到旧版时，本模组不启用，并在主菜单说明原因。
  夜魇的选牌与水晶球占卜不提供建议，右上角显示“这里没有建议”。卡牌包在训练中出现较少，相应建议的把握较低。

快捷键
  F12            显示或隐藏提示（F12 也是 Steam 默认的截图键，可能同时截图）
  Shift + F12    详细面板
  Ctrl + F12     设置

文件
  SpireCoach.dll    模组程序（C#）
  SpireCoach.json   模组清单
  net-*.bin         神经网络的参数，格式在文件开头以文本说明
  side.bin          其他小型网络的参数：玩家选牌与升级的习惯、本回合还会打出的牌、估计胜率的换算
  names.txt         卡牌、遗物等的内部名称编号
  points.txt        评估卡牌奖励、升级与移除所用的数值
  LICENSE.txt       许可证与致谢

隐私
  不访问网络，不启动其他程序（保存日志后，由游戏自带的功能打开所在文件夹），不收集、不上传任何数据。
  设置与记录保存在游戏为模组提供的文件夹中；建议与操作会记录在游戏自身的日志中，最近 20 次游戏的日志会在该文件夹中保留副本。
  保存的日志会替换 Steam 账号编号与用户文件夹的路径，但仍包含时间、硬件、已安装的模组与对局过程，也可能含有玩家名称。公开发布前请先检查。

移除
  创意工坊：取消订阅。手动安装：关闭游戏，删除 mods 中的 SpireCoach 文件夹。
  设置与记录不会随之删除。

项目主页与问题反馈
  https://github.com/zhangandy43/spire-coach


Spire Coach 1.0.1
=================

A decision support mod for Slay the Spire 2, for game versions v0.111.1 (default version) and v0.115.0 (beta version).

Game version
  One package supports both v0.111.1 (default version) and v0.115.0 (beta version). With any other version the mod stays off.
  In co-op all players need the same game version. The other players do not need the mod.

No need to start over
  This mod does not change or delete existing saves. With any mod loaded, the game uses separate save files, apart from those used without mods.
  First time with mods: the game copies the existing saves, including progress, run history and an unfinished run, and says so in the main menu. With Steam Cloud on, the game may remove the files just copied during the same start, and the main menu then does not show your progress. From v1.0.1 on, this mod prevents that: the copied files are kept, and the game uploads them to Steam Cloud. If the cloud already holds saves with mods, those take precedence. This was tested with a simulated cloud, not yet with Steam Cloud itself.
  Mods used before: the game does not copy again and shows the saves from the earlier use of mods. The other saves are still there and can be seen when all mods are switched off.
  If your progress is missing, it can be copied by hand:
    1. Close the game. In the Steam library, right-click Slay the Spire 2, choose Properties and switch Steam Cloud off. Otherwise the cloud decides when the game starts, and the copied files are removed or replaced.
    2. Open %APPDATA%\SlayTheSpire2\steam and find the folder whose name is a number. First copy this whole folder to another place as a backup.
    3. Inside that folder, copy profile1 into the folder modded and replace the files of the same name. Progress made with mods before is then only in the backup. The second and third save slots are profile2 and profile3.
    4. Start the game, check the progress, close the game and switch Steam Cloud on again.

Purpose
  A ★ marks the recommended action: combat, card rewards, card bundles, the list of rewards, upgrades and removals, shops, map, events, rest sites and chest relics.
  A ☆ marks every other card the model expects to be played this turn.
  It only gives advice, does not play for you and does not change the game. Recommendations are estimates and do not guarantee a win.

Reload hints (off by default)
  When switched on in the settings, the mod notes how a fight was played and suggests another way if you replay that fight; when a fight has cost too much HP, it also says that reloading now is better than finishing it.

Installation by hand
  Close the game and put the folder SpireCoach into the folder mods of the game; mods\SpireCoach must directly contain SpireCoach.dll and SpireCoach.json.
  When mods are used for the first time, the game asks whether to load them. After confirmation the game closes; start it again.

Compatibility
  After a game update the mod switches itself off until it has been updated.
  Not compatible with the older SpireNet Advisor; if it is loaded, this mod stays off and gives the reason in the main menu.
  There is no advice for the card choice of Nightmare and for the Crystal Sphere divination; "No advice here" is shown at the top right. Card bundles were rare in training, so the advice on them is less certain.

Keys
  F12            show or hide the hints (also the usual Steam screenshot key, so it may take a screenshot as well)
  Shift + F12    details panel
  Ctrl + F12     settings

Files
  SpireCoach.dll    the mod (C#)
  SpireCoach.json   the mod's manifest
  net-*.bin         parameters of the neural network; the format is described in plain text at the start of each file
  side.bin          parameters of smaller parts: how players pick and upgrade cards, the cards still to be played this turn, the win chance
  names.txt         internal names of cards, relics and so on, with their numbers
  points.txt        numbers used to rate card rewards, upgrades and removals
  LICENSE.txt       licence and credits

Privacy
  No network access, no other programs (after you save the log, the game's own function opens the folder), no data collected or uploaded.
  Settings and records are kept in the folder that the game provides for the mod; advice and actions are noted in the game's own log, and copies of the logs of the last 20 sessions are kept in that folder.
  In a saved log, Steam numbers and the path of your user folder are replaced, but it still holds times, hardware, installed mods and the course of the run, and may hold player names. Check it before you post it in public.

Removal
  Workshop: unsubscribe. Manual installation: close the game and delete the folder SpireCoach inside mods.
  Settings and records are not deleted with it.

Project page and issue reports
  https://github.com/zhangandy43/spire-coach
