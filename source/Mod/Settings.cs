using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Logging;
using SpireHost.Driver;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>What the player has chosen; "settings.json" in the mod's storage. At the first start there is no such file: then it is written with these values.</summary>
internal static class Settings
{
    private const string File = "settings.json";

    /// <summary>F12: the marks and lines on the game screen.</summary>
    internal static bool Show = true;

    /// <summary>The master switch: off = nothing is computed, shown or written down; only the "提示" button on the top bar stays, to turn it back on.</summary>
    internal static bool Enabled; // false until the file has been read

    /// <summary>"second_mark", only in the file: in a fight a small mark on the best other card while the star stands on one the player has passed over this turn.</summary>
    internal static bool SecondMark { get; private set; }

    /// <summary>One switch of the settings panel. The texts are functions because the language is known only when they are drawn.</summary>
    internal sealed class Feature
    {
        internal readonly string Key;
        internal readonly Func<string> Label, Hint;
        internal bool On = true;

        /// <summary>Card rewards and upgrades can be rated in more than one way: (name in the file, name and hint in the panel), the default first.</summary>
        internal (string Id, Func<string> Name, Func<string> Hint)[] Ways = Array.Empty<(string, Func<string>, Func<string>)>();
        internal int Way;

        /// <summary>Does this network have what the switch is about? If not it is not in the panel.</summary>
        internal Func<bool> There = static () => true;

        internal string State => !On ? T("关") : Ways.Length == 0 ? T("开") : Ways[Way].Name();

        internal string HintNow => Ways.Length == 0 || !On ? Hint() : Ways[Way].Hint();

        internal Feature(string key, Func<string> label, Func<string> hint) => (Key, Label, Hint) = (key, label, hint);

        /// <summary>One click: on / off; where there are several ways: off, the first, the next, off.</summary>
        internal void Next()
        {
            if (On && Way + 1 < Ways.Length)
            {
                Way++;
                return;
            }
            On = !On;
            Way = 0;
        }

        /// <summary>From the file; a name that does not exist is the default.</summary>
        internal void Choose(string id) => Way = Math.Max(0, Array.FindIndex(Ways, w => w.Id == id));
    }

    /// <summary>Which decisions get advice. The network is not even asked about a kind that is switched off.</summary>
    internal static readonly Feature[] KindFeatures =
    {
        new Feature("combat", () => T("战斗出牌"), () => T("推荐出哪张牌、打谁")),
        new Feature("deck", () => T("抓牌升级删牌"), () => T("按胜率 / 高手 / 关"))
        {
            Ways = new (string, Func<string>, Func<string>)[]
            {
                ("points", () => T("按胜率"), () => Brain.NoPoints ? T("缺少数据文件，先用高手风格") : T("★ 之间差得很少")),
                ("winners", () => T("高手风格"), () => T("学通关玩家的选法")),
            },
        },
        new Feature("card_select", () => T("选牌弹窗"), () => T("弃牌、变化、附魔等")),
        new Feature("map", () => T("地图路线"), () => T("下一个节点")),
        new Feature("shop", () => T("商店"), () => T("买什么，或者不买")),
        new Feature("treasure", () => T("宝箱遗物"), () => T("拿哪件，或者不拿")),
        new Feature("event", () => T("事件"), () => T("选哪个选项")),
        new Feature("rest", () => T("休息处"), () => T("休息、锻造或别的")),
        new Feature("no_curse", () => T("不推荐拿诅咒"), () => T("事件里改推荐别的选项")),
    };

    /// <summary>What is drawn on the game screen.</summary>
    internal static readonly Feature[] ViewFeatures =
    {
        new Feature("marks", () => T("★ 和数字"), () => T("标在牌、节点、商品上")),
        new Feature("fight_percent", () => T("战斗里显示百分比"), () => T("右上角的建议列表")) { On = false },
        new Feature("show_win", () => T("显示胜率"), () => T("右上角，战斗外；是 AI 接着打的胜率")) { On = false, There = static () => Brain.KnowsWinChance },
        new Feature("danger", () => T("掉血提醒"), () => T("掉多少血、差几点格挡")),
        new Feature("board_button", () => T("顶栏“详细”按钮"), () => T("关掉后用 Shift+F12")),
        new Feature("reload", () => T("重来提醒"), () => T("重打时换一种打法；血掉太多会提醒先别打完")) { On = false },
    };

    private static IEnumerable<Feature> All => KindFeatures.Concat(ViewFeatures);

    private static readonly Dictionary<string, Feature> ByKey = All.ToDictionary(static f => f.Key);

    internal static bool On(string key) => ByKey[key] is var f && f.On && f.There();

    private static Feature Deck => ByKey["deck"];

    /// <summary>Card rewards, upgrades and removals: in points of win chance ("按胜率", the default), or the way people who won choose ("高手风格"; removals then have the
    /// network's own numbers: nobody has counted what people remove).</summary>
    internal static bool DeckByPoints => Deck.Ways[Deck.Way].Id == "points";

    internal static bool KindOn(DecisionKind k) => k switch
    {
        DecisionKind.Combat => On("combat"),
        DecisionKind.CardReward or DecisionKind.Bundle or DecisionKind.Reward => On("deck"), // whole bundles of cards and the list the card rewards lie in belong to them
        DecisionKind.CardSelect => On("card_select"),
        DecisionKind.Map => On("map"),
        DecisionKind.Shop => On("shop"),
        DecisionKind.Treasure => On("treasure"),
        DecisionKind.Event => On("event"),
        DecisionKind.Rest => On("rest"),
        _ => true,
    };

    /// <summary>Up to where an option is as good as the best one, and from where on it costs much (0.01 = one point of win chance), alone and in a
    /// team: "star" and "warn" of the file with the points; these values when it does not have them.</summary>
    internal static (double StarSolo, double StarMulti, double WarnSolo, double WarnMulti) PointLimits { get; private set; } = (0.01, 0.005, 0.03, 0.015);

    internal static void Load()
    {
        LoadPointLimits();
        Enabled = true;
        string text = Store.Text(File);
        if (text == null)
        {
            Save(); // the first start
            return;
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            JsonElement r = doc.RootElement;
            Show = Bool(r, "show", Show);
            Enabled = Bool(r, "enabled", true);
            SecondMark = Bool(r, "second_mark", SecondMark);
            Deck.Choose(r.TryGetProperty("deck_style", out JsonElement style) && style.ValueKind == JsonValueKind.String ? style.GetString() : "");
            if (r.TryGetProperty("features", out JsonElement features) && features.ValueKind == JsonValueKind.Object)
            {
                foreach (Feature f in All)
                {
                    f.On = Bool(features, f.Key, f.On);
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) // cut off, or something else altogether
        {
            Log.Warn($"[{Entry.Id}] the settings could not be read, the usual ones are used: {e.Message}", 1);
        }
    }

    internal static void Save()
    {
        var features = new JsonObject();
        foreach (Feature f in All)
        {
            features[f.Key] = f.On;
        }
        var all = new JsonObject
        {
            ["show"] = Show,
            ["enabled"] = Enabled,
            ["second_mark"] = SecondMark,
            ["deck_style"] = Deck.Ways[Deck.Way].Id,
            ["features"] = features,
        };
        Store.Save(File, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void LoadPointLimits()
    {
        try
        {
            if (Store.ShippedText(Brain.PointsFile) is not { } text)
            {
                return;
            }
            using JsonDocument doc = JsonDocument.Parse(text);
            double Read(string what, string who, double usual) => doc.RootElement.TryGetProperty(what, out JsonElement o) && o.ValueKind == JsonValueKind.Object
                && o.TryGetProperty(who, out JsonElement v) && v.TryGetDouble(out double x) && x > 0 && x < 1 ? x : usual;
            var d = PointLimits;
            PointLimits = (Read("star", "solo", d.StarSolo), Read("star", "multi", d.StarMulti), Read("warn", "solo", d.WarnSolo), Read("warn", "multi", d.WarnMulti));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            Log.Warn($"[{Entry.Id}] the limits in {Brain.PointsFile} could not be read: {e.Message}", 1);
        }
    }

    private static bool Bool(JsonElement r, string name, bool usual) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(name, out JsonElement v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : usual;
}
