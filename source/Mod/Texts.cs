// The two languages of the mod: Chinese and English.
#nullable disable
using System.Collections.Generic;
using System.Globalization;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;

namespace SpireCoach;

/// <summary>
/// Every text the player can read goes through T. The Chinese text itself is the key, so the code stays readable and a forgotten translation
/// is only a Chinese text and never an empty place. Names of cards, relics, potions and enemies are not in here: they come from the game.
/// </summary>
internal static class Texts
{
    private static readonly HashSet<string> Missing = new HashSet<string>();

    /// <summary>
    /// True when the game is set to Chinese (simplified or traditional). Asked every time, because the language can be changed while the game runs
    /// and is not known yet while mods are being loaded: a text that is made once and kept would stay in the wrong language.
    /// </summary>
    internal static bool Chinese => LocManager.Instance?.Language is "zhs" or "zht";

    /// <summary>The text in the language of the game; {0}, {1} ... are replaced by the values.</summary>
    internal static string T(string chinese, params object[] values)
    {
        string text = chinese;
        if (!Chinese && !English.TryGetValue(chinese, out text))
        {
            text = chinese;
            Report(chinese);
        }
        // without values the text is taken as it is, so that a brace in it can do no harm
        return values == null || values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values);
    }

    /// <summary>Once per text, otherwise a text drawn in every frame would fill the log.</summary>
    private static void Report(string chinese)
    {
        lock (Missing)
        {
            if (!Missing.Add(chinese))
            {
                return;
            }
        }
        Log.Warn($"[{Entry.Id}] no English text for: {chinese}");
    }

    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        // lists and small words
        ["、"] = ", ",
        ["你"] = "You",
        ["自己"] = "yourself",
        ["队友{0}"] = "Teammate {0}",
        ["无"] = "none",
        ["未知"] = "Unknown",

        // where an enemy stands, or which of several places on the map
        ["（左）"] = " (left)",
        ["（中）"] = " (middle)",
        ["（右）"] = " (right)",
        ["（左起第{0}个）"] = " (no. {0} from the left)",

        // places on the map
        ["普通战斗"] = "Enemy",
        ["精英"] = "Elite",
        ["休息处"] = "Rest Site",
        ["商店"] = "Shop",
        ["宝箱"] = "Treasure",
        ["问号"] = "Unknown",
        ["先古之民"] = "Ancient",
        ["BOSS"] = "Boss",

        // what is recommended
        ["结束回合"] = "End turn",
        ["先等队友，暂时不用出牌"] = "Wait for your teammates, no card for now",
        ["拿 {0}"] = "Take {0}",
        ["药水 {0}"] = "Potion: {0}",
        ["丢掉药水 {0}"] = "Discard potion: {0}",
        ["买 {0}"] = "Buy {0}",
        ["牌"] = "card",
        ["删一张牌"] = "Remove a card",
        ["{0}（{1} 金）"] = "{0} ({1} gold)",
        ["不买了，离开"] = "Buy nothing more, leave",
        ["离开"] = "Leave",
        ["弃掉 {0}"] = "Discard {0}",
        ["升级 {0}"] = "Upgrade {0}",
        ["删除 {0}"] = "Remove {0}",
        ["变化 {0}"] = "Transform {0}",
        ["附魔 {0}"] = "Enchant {0}",
        ["选 {0}"] = "Choose {0}",
        ["不选（跳过）"] = "Skip",
        ["确认"] = "Confirm",
        ["取消"] = "Cancel",
        ["赢家常拿"] = "Winners often take it",
        ["赢家常跳过"] = "Winners often skip it",
        ["常见误选"] = "common mistake",

        ["这里没有建议"] = "No advice here",

        // curses
        ["带诅咒"] = "Curse",
        ["有诅咒"] = "has a Curse",
        ["（不能删）"] = " (cannot be removed)",
        ["随机 {0} 张"] = "{0} random",
        ["得到诅咒："] = "Adds Curses: ",

        // the marks on the screen
        ["★ 现在喝"] = "★ Use now",
        ["丢掉「{0}」，换「{1}」"] = "Discard {0}, take {1}",
        ["丢掉「{0}」，腾出位置"] = "Discard {0} to make room",
        ["先喝掉「{0}」，再拿「{1}」"] = "Use {0} first, then take {1}",
        ["先喝掉「{0}」"] = "Use {0} first",
        ["▼ 目标"] = "▼ Target",
        ["先打"] = "first",
        ["也打"] = "then",

        // switches and settings
        ["开"] = "On",
        ["关"] = "Off",
        ["{0}：{1}"] = "{0}: {1}",
        ["战斗出牌"] = "Combat",
        ["推荐出哪张牌、打谁"] = "Which card to play, and at whom",
        ["抓牌升级删牌"] = "Cards for your deck",
        ["按胜率 / 高手 / 关"] = "Rewards, upgrades, removal",
        ["按胜率"] = "By win chance",
        ["★ 之间差得很少"] = "Options with a ★ are nearly equal",
        ["高手风格"] = "Winners' style",
        ["学通关玩家的选法"] = "Picks like players who won",
        ["缺少数据文件，先用高手风格"] = "Data file missing, using winners' style",
        ["选牌弹窗"] = "Card selection",
        ["弃牌、变化、附魔等"] = "Discard, transform, enchant and so on",
        ["地图路线"] = "Map",
        ["下一个节点"] = "The next room",
        ["买什么，或者不买"] = "What to buy, or nothing",
        ["宝箱遗物"] = "Treasure relics",
        ["拿哪件，或者不拿"] = "Which relic to take, or none",
        ["事件"] = "Events",
        ["选哪个选项"] = "Which option to choose",
        ["休息、锻造或别的"] = "Rest, smith or something else",
        ["不推荐拿诅咒"] = "Avoid Curses",
        ["事件里改推荐别的选项"] = "In events, recommend another option",
        ["★ 和数字"] = "★ and numbers",
        ["标在牌、节点、商品上"] = "Shown on cards, rooms and goods",
        ["战斗里显示百分比"] = "Percentages in combat",
        ["右上角的建议列表"] = "List of advice at the top right",
        ["显示胜率"] = "Show win chance",
        ["右上角，战斗外；是 AI 接着打的胜率"] = "At the top right, outside combat; as if the AI played on",
        ["掉血提醒"] = "Damage warning",
        ["掉多少血、差几点格挡"] = "HP you will lose, Block you are missing",
        ["顶栏“详细”按钮"] = "“Details” button on the top bar",
        ["关掉后用 Shift+F12"] = "When off, use Shift+F12",
        ["重来提醒"] = "Reload hints",
        ["重打时换一种打法；血掉太多会提醒先别打完"] = "Another way when you replay a fight; says when to reload instead",
        ["全部打开"] = "All on",
        ["全部关闭"] = "All off",
        ["给哪些决定出建议"] = "Decisions to get advice for",
        ["游戏画面上显示什么"] = "What to show on screen",
        ["关闭 ×"] = "Close ×",
        ["正在保存…"] = "Saving…",
        ["已保存：{0}"] = "Saved: {0}",
        ["日志没有保存成功。"] = "The log could not be saved.",
        ["保存日志"] = "Save log",
        ["尖塔教练设置"] = "Spire Coach settings",
        ["点一下切换，关掉的不会送去模型计算"] = "Click to switch. What is off is not computed at all.",
        ["设置会马上保存，下次开游戏照旧。F12：临时隐藏 / 显示提示；Shift+F12：详细面板；Ctrl+F12：本设置。完全关闭后，顶栏只留一个灰色的“提示·关”按钮，点它就能重新开启。"] = "Settings are saved at once and kept for the next time. F12: hide / show hints for now; Shift+F12: details panel; Ctrl+F12: these settings. When everything is off, only a gray “Hints: off” button stays on the top bar; click it to switch on again.",
        ["出了问题、想发给别人看时用。最近20次游戏的日志会自动保留在同一个文件夹，重开游戏不会覆盖。Steam号码和用户文件夹的路径会先换掉，但仍可能含有玩家名称，公开前请先检查。日志只存在本机，不会发送到任何地方。"] = "For showing a problem to somebody else. The logs of the last 20 sessions are kept in the same folder by themselves; a new start does not overwrite them. Steam numbers and the path of the user folder are replaced first, but player names may remain: check a log before you post it. Logs stay on this computer and are never sent anywhere.",
        ["已完全关闭：不计算，也不记录。"] = "Switched off completely: nothing is computed and nothing is recorded.",
        ["神经网络运行中"] = "Neural network is running",
        ["（提示已用 F12 临时隐藏）"] = "(hints hidden for now with F12)",
        ["尖塔教练：开启中 —— 点这里完全关闭"] = "Spire Coach: on. Click here to switch it off completely",
        ["尖塔教练：已关闭 —— 点这里重新开启"] = "Spire Coach: off. Click here to switch it on again",

        // the small panels and the details panel
        ["提示"] = "Hints",
        ["提示·关"] = "Hints: off",
        ["详细"] = "Details",
        ["尖塔教练设置：开关每一项提示，或整个关掉（Ctrl+F12）"] = "Spire Coach settings: switch each hint, or everything, on or off (Ctrl+F12)",
        ["尖塔教练详细面板：全队状态、模型建议、敌人（Shift+F12）"] = "Spire Coach details: team status, advice, enemies (Shift+F12)",
        ["关闭详细面板（Shift+F12，或点面板外面）"] = "Close the details panel (Shift+F12, or click outside it)",
        ["尖塔教练 · 详细"] = "Spire Coach · Details",
        ["Shift+F12 / 点外面关闭"] = "Shift+F12 / click outside to close",
        ["尖塔教练：提示已打开"] = "Spire Coach: hints on",
        ["（全部信息：顶栏“详细”或 Shift+F12）"] = "(everything: “Details” on the top bar, or Shift+F12)",
        ["尖塔教练：提示已收起（按 F12 打开）"] = "Spire Coach: hints hidden (F12 to show)",
        ["尖塔教练建议"] = "Spire Coach",
        ["AI 接着打的胜率约 {0}"] = "AI win chance about {0}",
        ["第 {0} 层"] = "Floor {0}",
        ["{0}层"] = "Floor {0}",
        ["战斗中"] = "In combat",
        ["已倒下"] = "Down",
        ["格挡"] = "Block",
        ["来袭"] = "Incoming",
        ["现在结束"] = "End turn now",
        ["不掉血"] = "no HP lost",
        ["掉 {0} 血"] = "lose {0} HP",
        ["会死，差 {0} 格挡"] = "will die, {0} Block missing",
        ["差 {0} 格挡"] = "{0} Block missing",
        ["{0} 差 {1} 格挡"] = "{0}: {1} Block missing",
        ["会死"] = "will die",
        ["你会死"] = "you will die",
        ["{0} 会死"] = "{0} will die",
        ["安全"] = "Safe",
        ["能量"] = "Energy",
        ["✓ 已结束回合"] = "✓ Turn ended",
        ["牌堆"] = "Piles",
        ["手{0} 抽{1} 弃{2} 耗{3}"] = "Hand {0} Draw {1} Disc. {2} Exh. {3}",
        ["金币"] = "Gold",
        ["遗物"] = "Relics",
        ["牌组"] = "Deck",
        ["{0} 张"] = "{0} cards",
        ["构成"] = "Made of",
        ["攻{0} 技{1} 能{2}"] = "Att. {0} Skill {1} Power {2}",
        ["咒{0}"] = "Curse {0}",
        ["升{0}"] = "Upg. {0}",
        ["状态"] = "Status",
        ["手牌"] = "Hand",
        ["选牌奖励"] = "Card reward",
        ["卡牌包"] = "Card bundles",
        ["奖励"] = "Rewards",
        ["选牌"] = "Card selection",
        ["决定"] = "Decision",
        ["模型建议"] = "Advice",
        ["等你做下一个决定…"] = "Waiting for your next decision…",
        ["神经网络加载中…"] = "Loading the neural network…",
        ["读取游戏状态的部分没有启动，现在没有建议。原因写在游戏日志里。"] = "The part that reads the state of the game did not start, so there is no advice. The reason is in the game log.",
        ["这几张都差不多：{0}"] = "Nearly equal: {0}",
        ["推荐选：{0}"] = "Choose: {0}",
        ["（高手风格）"] = " (winners' style)",
        ["（按胜率）"] = " (by win chance)",
        ["模型更想选带诅咒的那个；按设置改推荐这个，胜率差不多"] = "The network would rather take the option with a Curse. Your setting avoids it; the win chance is nearly the same.",
        ["按战绩推荐颜色，差别不大，只作参考"] = "Color chosen from past results. The differences are small.",
        ["按战绩推荐颜色，差别不大，只作参考；读档看过的牌已经算进去"] = "Color chosen from past results. The differences are small. Cards seen before a reload are included.",
        ["数字是比最好的选项少赢多少（百分点），★ 之间差得很少"] = "Numbers: win chance lost against the best option, in percentage points. Options with a ★ are nearly equal.",
        ["数字是推荐度，照通关玩家的习惯估的，按你喜欢的来"] = "Numbers: how well an option fits the habits of players who won. Choose what you like.",
        ["模型很有把握"] = "The network is confident",
        ["模型比较倾向第一项"] = "The network leans towards the first",
        ["几个选项差不多，按你的想法来"] = "Several options are close, choose what you like",
        ["敌人"] = "Enemies",
        ["不在战斗中"] = "Not in combat",
        ["挡{0}"] = "Block {0}",
        ["无意图"] = "no intent",
        ["意图 {0}"] = "Intent {0}",
        ["攻击 {0}"] = "Attack {0}",
        ["你能打死：{0}"] = "You can kill it: {0}",
        ["{0}能打死：{1}"] = "{0} can kill it: {1}",
        ["还有 {0} 个敌人"] = "Enemies not shown: {0}",
        ["这一幕"] = "This Act",
        ["还有 {0} 层"] = "Floors left: {0}",
        ["还没有地图"] = "No map yet",
        ["（最少–最多）"] = "(fewest–most)",
        ["胜率走势"] = "Win chance",
        ["最高 {0} · 最低 {1} · 现在 {2}"] = "High {0} · Low {1} · Now {2}",
        ["第一场战斗后开始记录"] = "Recorded from the first fight on",
        ["这个人数的胜率还没校准，先不显示"] = "Not calibrated for this number of players, so not shown",
        ["队友出牌中，会随时更新"] = "Teammates are playing, this may change",
        ["局面变了，更新中…"] = "Things have changed, updating…",

        // what an enemy intends
        ["增益"] = "Buff",
        ["减益"] = "Debuff",
        ["强力减益"] = "Strong debuff",
        ["逃跑"] = "Escape",
        ["回血"] = "Heal",
        ["召唤"] = "Summon",
        ["睡觉"] = "Sleep",
        ["眩晕"] = "Stunned",
        ["塞状态牌"] = "Adds Status cards",
        ["塞负面牌"] = "Harms your cards",
        ["致命一击"] = "Death Blow",

        // playing a fight again after a reload
        ["先别补最后一刀：血掉太多了，现在重来更划算"] = "Do not finish the fight yet: too much HP lost, reloading now is better",
        ["照最好的那次打：第 {0}/{1} 步，按 ★ 来"] = "Following your best attempt: step {0}/{1}, follow the ★",
        ["照最好的那次打：第 {0}/{1} 步，等队友先出"] = "Following your best attempt: step {0}/{1}, let your teammates go first",
        ["第 {0} 次打这间：★ 换了一条路"] = "Attempt {0} in this room: the ★ suggests another way",
        ["第 {0} 次打这间：照 ★ 打，药水别省"] = "Attempt {0} in this room: follow the ★, do not save potions",
        ["第 {0} 次打这间：照 ★ 打"] = "Attempt {0} in this room: follow the ★",

        // why nothing is shown
        ["缺少神经网络的文件，现在没有建议。请重新安装模组（创意工坊：取消订阅后重新订阅；手动安装：重新下载并替换全部文件）。"] = "The files of the neural network are missing, so there is no advice. Please install the mod again (Workshop: unsubscribe and subscribe again; manual installation: download it again and replace all files).",
        ["神经网络的文件损坏了，现在没有建议。请重新安装模组（创意工坊：取消订阅后重新订阅；手动安装：重新下载并替换全部文件）。"] = "The files of the neural network are damaged, so there is no advice. Please install the mod again (Workshop: unsubscribe and subscribe again; manual installation: download it again and replace all files).",
        ["这一步没有算出来，暂时没有建议。"] = "This step could not be worked out, so there is no advice for the moment.",
        ["尖塔教练没有开启：它是为游戏版本 {0} 做的，现在的版本是 {1}。"] = "Spire Coach is off: it was made for game version {0}, this is version {1}.",
        ["尖塔教练没有开启：旧的提示器 {0} 也在运行。请在模组列表里只保留一个。"] = "Spire Coach is off: the older mod {0} is running as well. Please keep only one of them in the mod list.",
        ["尖塔教练没有开启：{0}"] = "Spire Coach is off: {0}",
        ["尖塔教练没有开启：启动时出了错。原因写在游戏日志里。"] = "Spire Coach is off: there was an error at the start. The reason is in the game log.",
        ["尖塔教练连续出错，这一局先关掉了。下一局会再试一次。"] = "Spire Coach is off for this run after several errors in a row. It tries again with the next run.",
        ["尖塔教练第三次因为连续出错而关掉，这次游戏里不再开启。重新打开游戏会再试一次。"] = "Spire Coach is off after errors in three runs. It tries again when you restart the game.",
        ["没有找到游戏日志。"] = "No game log was found.",
        ["日志没有写进文件夹。"] = "The log could not be written to the folder.",
    };
}
