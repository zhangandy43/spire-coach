# 更新日志 / Changelog

[简体中文](#简体中文) | [English](#english)

## 简体中文

### v1.0.1

适用于游戏版本 v0.111.1（正式版）与 v0.115.0（测试版）。

- 药水栏已满时，★ 标在需要处理的药水上，并以文字注明丢掉或先喝掉哪一瓶、换取哪一瓶。
- 不再推荐当下没有任何效果的药水：手牌本就会保留时的稳定血清、没有格挡时的固化药水、手牌中没有可升级的牌时的熔炉的祝福。
- 修正一处画面更新错误：在弃牌堆为空时打出从弃牌堆选牌的卡牌，★ 会延迟出现。
- 日志：奖励列表注明推荐选项在其余选项中的占比；地图上只有一条路时如实注明。
- 首次使用模组时，避免游戏复制的存档在开启 Steam 云时被移除，无需重开存档。
- 自动保留最近 20 次游戏的日志，重新打开游戏不会覆盖；设置中的“保存日志”可打开所在文件夹。
- 说明中新增存档的处理方式与手动复制的步骤。

### v1.0.0

首个公开版本，适用于游戏版本 v0.111.1（正式版）与 v0.115.0（测试版）。

**功能**

- 战斗：★ 标示推荐的下一步行动，包括打出的卡牌、使用的药水或结束回合；“▼ 目标”标示推荐目标；☆ 标示模型预计本回合还会打出的所有卡牌，数量不设上限，相同的卡牌可能全部标出。
- 卡牌奖励、升级、移除与商店：标示推荐选项并显示评估数值；多个 ★ 表示这些选项相差不大。
- 选牌界面、地图、事件与休息处：标示推荐选项。
- 卡牌包与奖励列表：标示推荐拿取的卡牌包与下一项应拿取的奖励；药水栏已满时提示使用、丢弃或放弃药水。
- 宝箱遗物：标示推荐拿取的遗物；单人模式下也可能建议跳过。
- 掉血提醒：显示此刻结束回合将损失的生命；有玩家会因此死亡时，显示其缺少的格挡。
- 详细面板：队伍状态、推荐列表、敌人意图与后续路线；单人与双人模式下另显示由模型自行操作时的估计胜率。
- 重来提醒：默认关闭，可在设置中开启。
- 支持两个版本的全部官方角色、单人模式与二至四人联机模式。
- 提供中文与英文界面，随游戏语言切换。
- 神经网络在游戏进程内以本机处理器计算，不访问网络，不启动其他程序。

**已知限制**

- 夜魇的选牌与水晶球占卜不提供建议，右上角显示“这里没有建议”。卡牌包在训练中出现较少，相应建议的把握较低。
- 三人与四人模式不显示估计胜率。
- 模型以进阶 10 的标准对局训练，未针对其他模式或其他模组新增的内容训练。
- 实际游戏中的测试以自动操作在 Windows 上进行，包括单人模式与双人联机；三人与四人模式仅在模拟环境中测试。尚未在 macOS 与 Linux 上测试。
- 不能与旧版 SpireNet Advisor 同时使用；检测到旧版时，本模组不启用，并在主菜单说明原因。
- 游戏更新后，模组自动停用，直至完成适配。

## English

### v1.0.1

For game versions v0.111.1 (default version) and v0.115.0 (beta version).

- With a full potion belt, the ★ is placed on the potion concerned, and a line below names the potion to discard or to use first and the one to take.
- Potions that would have no effect at the moment are no longer recommended: Stable Serum when the hand is kept anyway, Fortifier without Block, Blessing of the Forge when no card in the hand can be upgraded.
- Fixed an error that delayed the ★ after a card that takes a card from the discard pile was played while that pile was empty.
- The logs of the last 20 sessions are kept; a new start does not overwrite them. "Save log" in the settings opens their folder.
- Log: in the list of rewards, the share of the recommended option among the remaining ones is noted; on the map, a step without a choice is noted as such.
- When mods are used for the first time, the saves copied by the game are no longer lost with Steam Cloud on, so there is no need to start over.
- The instructions now explain how save files are handled and how to copy them by hand.

### v1.0.0

First public release, for game versions v0.111.1 (default version) and v0.115.0 (beta version).

**Features**

- Combat: a ★ marks the recommended next action, that is the card to play, the potion to use, or ending the turn; "▼ Target" marks the recommended target; a ☆ marks every other card the model expects to be played this turn, without an upper limit; equal cards can all be marked.
- Card rewards, upgrades, card removal and shops: the recommended option is marked and ratings are shown; several ★ mean that the options are about equal.
- Card selection screens, map, events and rest sites: the recommended option is marked.
- Card bundles and the list of rewards: the bundle to take and the next reward to take are marked; with a full potion belt also whether to use, discard or leave a potion.
- Chest relics: the relic to take is marked; in single player the advice can also be to skip it.
- Damage warning: the HP that would be lost if the turn ended now; if a player would die, the Block that player is missing.
- Details panel: team status, list of recommendations, enemy intents and the road ahead; with one or two players also the win chance the model estimates for its own play.
- Reload hints: off by default, available in the settings.
- All official characters of both versions, single player and co-op with two to four players.
- Interface in English and Chinese, following the language of the game.
- The neural network runs inside the game on the user's own processor, without network access and without other programs.

**Known limits**

- There is no advice for the card choice of Nightmare and for the Crystal Sphere divination; "No advice here" is shown at the top right. Card bundles were rare in training, so the advice on them is less certain.
- No estimated win chance with three or four players.
- The model was trained on standard runs at Ascension 10. It was not trained for other modes or for content added by other mods.
- Tests in the real game were automated and ran on Windows, in single player and in co-op with two players. Three and four players have been tested in simulation only. Not yet tested on macOS and Linux.
- Not compatible with the older SpireNet Advisor. If the older mod is loaded, this mod stays off and gives the reason in the main menu.
- After a game update the mod switches itself off until it has been updated.
