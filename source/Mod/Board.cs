using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// The detailed view: a pop-up in the middle of the screen (a 1600×900 stage
/// scaled to the window), opened from the "详细" button on the game's top bar (next to the map button) or with Shift+F12. One column per player (HP, defence, energy, piles, powers, hand, potions, deck),
/// and below them the model's advice, the enemies (can the team kill them this turn) and the win-rate chart. It updates
/// live while open. Only reads the game; the top-bar button is the mod's own node added to the bar's container.
/// </summary>
internal static class Board
{
    internal static bool Open;

    private const float W = 1600, H = 900;
    private const int Pad = 24, Gap = 16;
    private const float SeatH = 420;

    private static CanvasLayer _layer;
    private static Control _root, _stage;
    private static ColorRect _backdrop;
    private static RichTextLabel _header;
    private static Button _close;
    private static readonly List<PanelContainer> SeatBoxes = new List<PanelContainer>();
    private static readonly List<RichTextLabel> SeatTexts = new List<RichTextLabel>();
    private static RichTextLabel _advice, _foes, _trendTitle, _map;
    private static Control _chart;
    private static Line2D _line;
    private static readonly List<Control> ChartBits = new List<Control>();
    private static string _chartKey = "";
    private static long _nextMs;
    private static (string Language, bool Chart) _builtFor;
    private static readonly Dictionary<RichTextLabel, string> Shown = new Dictionary<RichTextLabel, string>();

    private static readonly Color Gold = new Color(1f, 0.85f, 0.35f);

    internal static void Toggle()
    {
        Open = !Open;
        Log.Info($"[{Entry.Id}] detail board {(Open ? "opened" : "closed")}.", 1);
    }

    internal static void Hide()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            _layer.Visible = false;
        }
    }

    private static StyleBoxFlat Box(Color bg, Color border, int radius, int pad)
    {
        var s = new StyleBoxFlat { BgColor = bg, BorderColor = border };
        s.SetBorderWidthAll(border.A > 0 ? 2 : 0);
        s.SetCornerRadiusAll(radius);
        s.SetContentMarginAll(pad);
        return s;
    }

    private static RichTextLabel Text(Control parent, float x, float y, float w, float h, int size)
    {
        var t = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = false,
            ScrollActive = false,
            ClipContents = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(x, y),
            Size = new Vector2(w, h),
        };
        t.AddThemeColorOverride("default_color", new Color(0.92f, 0.92f, 0.92f));
        t.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        t.AddThemeConstantOverride("outline_size", 5);
        t.AddThemeConstantOverride("table_h_separation", 12);
        t.AddThemeConstantOverride("table_v_separation", 4);
        t.AddThemeFontSizeOverride("normal_font_size", size);
        t.AddThemeFontSizeOverride("bold_font_size", size);
        if (Fonts.OfTheGame() is { } font)
        {
            t.AddThemeFontOverride("normal_font", font);
            t.AddThemeFontOverride("bold_font", Fonts.OfTheGame(bold: true));
        }
        parent.AddChild(t);
        return t;
    }

    /// <summary>A section: a dark rounded box at (x, y) with its text label inside.</summary>
    private static PanelContainer AddPanel(float x, float y, float w, float h, out RichTextLabel text, int size)
    {
        var box = new PanelContainer
        {
            Position = new Vector2(x, y),
            Size = new Vector2(w, h),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        box.AddThemeStyleboxOverride("panel", Box(new Color(0.09f, 0.1f, 0.13f, 0.96f), new Color(1f, 1f, 1f, 0.12f), 10, 0));
        _stage.AddChild(box);
        text = Text(_stage, x + 16, y + 12, w - 32, h - 24, size);
        return box;
    }

    private static bool Ensure()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
        {
            return false;
        }
        (string, bool chart) want = (Fonts.Key, Brain.KnowsWinChance);
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            if (_builtFor == want)
            {
                return _layer.IsInsideTree();
            }
            _layer.QueueFree(); // another language, or the network has been loaded in the meantime
        }
        _builtFor = want;
        _layer = new CanvasLayer { Layer = 122, Name = Entry.Id + "Board", Visible = false };
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.6f), MouseFilter = Control.MouseFilterEnum.Stop };
        _backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _backdrop.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                Open = false; // a click outside the stage closes it
            }
        };
        _root.AddChild(_backdrop);
        _stage = new Panel { Size = new Vector2(W, H), MouseFilter = Control.MouseFilterEnum.Stop };
        _stage.AddThemeStyleboxOverride("panel", Box(new Color(0.04f, 0.045f, 0.06f, 0.97f), new Color(1f, 0.85f, 0.35f, 0.55f), 14, 0));
        _root.AddChild(_stage);

        _header = Text(_stage, Pad, 16, W - 2 * Pad - 200, 56, 30);
        _close = new Button
        {
            Text = T("关闭 ×"),
            TooltipText = T("关闭详细面板（Shift+F12，或点面板外面）"),
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            Position = new Vector2(W - Pad - 170, 18),
            Size = new Vector2(170, 46),
        };
        _close.AddThemeStyleboxOverride("normal", Box(new Color(0.12f, 0.12f, 0.15f, 1f), new Color(1f, 1f, 1f, 0.25f), 8, 6));
        _close.AddThemeStyleboxOverride("hover", Box(new Color(0.18f, 0.16f, 0.12f, 1f), new Color(1f, 0.85f, 0.35f, 0.9f), 8, 6));
        _close.AddThemeStyleboxOverride("pressed", Box(new Color(0.18f, 0.16f, 0.12f, 1f), new Color(1f, 0.85f, 0.35f, 1f), 8, 6));
        _close.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _close.AddThemeFontSizeOverride("font_size", 24);
        _close.AddThemeColorOverride("font_hover_color", Gold);
        _close.Pressed += () => Open = false;
        if (Fonts.OfTheGame(bold: true) is { } font)
        {
            _close.AddThemeFontOverride("font", font);
        }
        _stage.AddChild(_close);

        SeatBoxes.Clear();
        SeatTexts.Clear();
        for (int i = 0; i < 4; i++)
        {
            SeatBoxes.Add(AddPanel(0, 84, 100, SeatH, out RichTextLabel t, 18));
            t.AddThemeConstantOverride("table_v_separation", 1);
            SeatTexts.Add(t);
        }
        // Below the players: advice | enemies (the widest) | map look-ahead over the win-rate chart, if there is one for this network.
        float lowY = 84 + SeatH + Gap, lowH = H - lowY - Pad;
        float adviceW = 470, foesW = 640, rightW = W - 2 * Pad - adviceW - foesW - 2 * Gap;
        float rightX = Pad + adviceW + foesW + 2 * Gap;
        float mapH = want.chart ? 136 : lowH, trendY = lowY + mapH + Gap, trendH = lowH - mapH - Gap;
        AddPanel(Pad, lowY, adviceW, lowH, out _advice, 20);
        AddPanel(Pad + adviceW + Gap, lowY, foesW, lowH, out _foes, 19);
        AddPanel(rightX, lowY, rightW, mapH, out _map, 17);
        ChartBits.Clear();
        _chart = null;
        if (want.chart)
        {
            AddPanel(rightX, trendY, rightW, trendH, out _trendTitle, 17);
            _chart = new Control
            {
                Position = new Vector2(rightX + 64, trendY + 52),
                Size = new Vector2(rightW - 96, trendH - 52 - 38),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            _stage.AddChild(_chart);
            _line = new Line2D { Width = 3f, DefaultColor = Gold, Antialiased = true, JointMode = Line2D.LineJointMode.Round };
            _chart.AddChild(_line);
        }

        _layer.AddChild(_root);
        Shown.Clear();
        _chartKey = "";
        tree.Root.CallDeferred(Node.MethodName.AddChild, _layer);
        return false; // in the next picture it is there
    }

    internal static void Update(long now)
    {
        if (!Open || RunManager.Instance?.State is not RunState run)
        {
            Open = Open && RunManager.Instance?.State != null;
            Hide();
            return;
        }
        if (!Ensure())
        {
            return;
        }
        _layer.Visible = true;
        // A fixed design stage, scaled to fit the window, centred (with a small margin).
        Vector2 screen = _root.GetViewportRect().Size;
        float s = Math.Min(screen.X / (W + 80), screen.Y / (H + 60));
        _stage.Scale = new Vector2(s, s);
        _stage.Position = (screen - new Vector2(W, H) * s) / 2f;
        if (now < _nextMs)
        {
            return;
        }
        _nextMs = now + 250;
        Set(_header, HeaderText(run));
        LayoutSeats();
        Set(_advice, AdviceText());
        Set(_foes, FoesText());
        Set(_map, MapText(run));
        if (_chart != null)
        {
            UpdateChart();
        }
    }

    private static void Set(RichTextLabel t, string text)
    {
        if (Shown.TryGetValue(t, out string old) && old == text)
        {
            return;
        }
        Shown[t] = text;
        t.Text = text;
    }

    private static string Pct(float p, bool colour = true)
    {
        int pct = (int)Math.Round(100.0 * p);
        string col = pct >= 70 ? "#7ee07e" : pct >= 40 ? "#ffd95a" : "#ff7b7b";
        return colour ? $"[color={col}]{pct}%[/color]" : $"{pct}%";
    }

    private static string HeaderText(RunState run)
    {
        string s = $"[color=#ffd95a]{T("尖塔教练 · 详细")}[/color]";
        if (WinRate.Known)
        {
            s += "    " + T("AI 接着打的胜率约 {0}", $"[font_size=36]{Pct(WinRate.Now)}[/font_size]");
            if (WinRate.Delta is float d && Math.Round(100.0 * d) != 0)
            {
                int dd = (int)Math.Round(100.0 * d);
                s += dd > 0 ? $" [color=#7ee07e]↑{dd}[/color]" : $" [color=#ff7b7b]↓{-dd}[/color]";
            }
        }
        s += $"    [color=#c8c8c8]{T("第 {0} 层", run.TotalFloor)}[/color]";
        s += Team.InCombat ? $"  [color=#c8c8c8]· {T("战斗中")}[/color]" : "";
        s += $"   [font_size=18][color=#7a7a7a]{T("Shift+F12 / 点外面关闭")}[/color][/font_size]";
        return s;
    }

    /// <summary>One column per player: as wide as four fit, centred when fewer play.</summary>
    private static void LayoutSeats()
    {
        int n = Math.Clamp(Team.Seats.Count, 1, 4);
        float colW = Math.Min(480f, (W - 2 * Pad - (n - 1) * Gap) / n);
        float x0 = (W - (n * colW + (n - 1) * Gap)) / 2f;
        for (int i = 0; i < 4; i++)
        {
            bool on = i < Team.Seats.Count;
            SeatBoxes[i].Visible = SeatTexts[i].Visible = on;
            if (!on)
            {
                continue;
            }
            float x = x0 + i * (colW + Gap);
            SeatBoxes[i].Position = new Vector2(x, SeatBoxes[i].Position.Y);
            SeatBoxes[i].Size = new Vector2(colW, SeatBoxes[i].Size.Y);
            SeatTexts[i].Position = new Vector2(x + 16, SeatTexts[i].Position.Y);
            SeatTexts[i].Size = new Vector2(colW - 32, SeatTexts[i].Size.Y);
            SeatStatus st = Team.Seats[i];
            var border = st.Me ? new Color(1f, 0.85f, 0.35f, 0.7f) : new Color(1f, 1f, 1f, 0.12f);
            if (st.Loss >= st.Hp)
            {
                border = new Color(1f, 0.3f, 0.3f, 0.9f);
            }
            SeatBoxes[i].AddThemeStyleboxOverride("panel", Box(new Color(0.09f, 0.1f, 0.13f, 0.96f), border, 10, 0));
            Set(SeatTexts[i], SeatText(st));
        }
    }

    private static string HpBar(SeatStatus s, int cells)
    {
        if (s.MaxHp <= 0)
        {
            return "";
        }
        int loss = Math.Max(0, s.Loss);
        int keep = Math.Max(0, s.Hp - loss);
        int nKeep = (int)Math.Round((double)keep / s.MaxHp * cells);
        int nLoss = Math.Max(0, (int)Math.Round((double)s.Hp / s.MaxHp * cells) - nKeep);
        if (s.Hp > 0 && nKeep + nLoss == 0)
        {
            if (loss > 0) nLoss = 1; else nKeep = 1;
        }
        int nEmpty = Math.Max(0, cells - nKeep - nLoss);
        double ratio = (double)s.Hp / s.MaxHp;
        string fill = ratio >= 0.6 ? "#5cc85c" : ratio >= 0.3 ? "#e0b040" : "#e05050";
        return Hud.Segments((nKeep, fill), (nLoss, "#ff3030"), (nEmpty, "#ffffff30"));
    }

    private static string Row(string label, string value) => $"[cell][color=#8a8a8a]{label}[/color][/cell][cell]{value}[/cell]";

    private static string SeatText(SeatStatus s)
    {
        var lines = new List<string>();
        string who = s.Me ? $"[color=#ffd95a]{s.Who}[/color]" : s.Who;
        lines.Add($"[font_size=24]{who}[/font_size]  [color=#9a9a9a]{s.Character}[/color]");
        if (!s.Alive)
        {
            lines.Add($"[color=#9a9a9a]{T("已倒下")}[/color]");
            return string.Join("\n", lines);
        }
        lines.Add($"[font_size=22]{s.Hp}[/font_size][color=#9a9a9a]/{s.MaxHp}[/color]  {HpBar(s, 10)}");
        var rows = new List<string>();
        if (Team.InCombat)
        {
            SeatCalc c = s.Calc;
            rows.Add(Row(T("格挡"), s.Block > 0 ? $"[color=#8cc8ff]{s.Block}[/color]" : "0"));
            if (c != null)
            {
                rows.Add(Row(T("来袭"), c.Incoming > 0 || c.Unknown ? $"{c.Incoming}{(c.Unknown ? "+?" : "")}" : $"[color=#7a7a7a]{T("无")}[/color]"));
            }
            else if (s.Incoming >= 0)
            {
                rows.Add(Row(T("来袭"), $"{s.Incoming}{(s.UnknownIncoming ? "+?" : "")}"));
            }
            if (s.Loss >= 0)
            {
                string col = s.Loss >= s.Hp ? "#ff6b6b" : s.Loss * 100 >= s.Hp * 40 ? "#ffb15a" : s.Loss > 0 ? "#e0c080" : "#7ee07e";
                rows.Add(Row(T("现在结束"), $"[color={col}]{(s.Loss == 0 ? T("不掉血") : s.Loss < s.Hp ? T("掉 {0} 血", s.Loss) : s.BlockMissing > 0 ? T("会死，差 {0} 格挡", s.BlockMissing) : T("会死"))}[/color]"));
            }
            rows.Add(Row(T("能量"), s.Ended ? $"[color=#7ee07e]{T("✓ 已结束回合")}[/color]" : $"[color=#ffd95a]{s.Energy}[/color]/{s.MaxEnergy}"));
            rows.Add(Row(T("牌堆"), T("手{0} 抽{1} 弃{2} 耗{3}", s.Hand, s.Draw, s.Discard, s.Exhaust)));
        }
        else
        {
            rows.Add(Row(T("金币"), $"[color=#e8c860]{s.Gold}[/color]"));
            rows.Add(Row(T("遗物"), s.Relics.ToString()));
            rows.Add(Row(T("牌组"), T("{0} 张", s.Deck)));
            rows.Add(Row(T("构成"), T("攻{0} 技{1} 能{2}", s.Attacks, s.Skills, s.PowerCards) + (s.Curses > 0 ? $" [color=#ff9a9a]{T("咒{0}", s.Curses)}[/color]" : "") + " " + T("升{0}", s.Upgraded)));
        }
        lines.Add("[table=2]" + string.Concat(rows) + "[/table]");
        if (s.Powers.Count > 0)
        {
            lines.Add($"[color=#8a8a8a]{T("状态")}[/color] " + PowerList(s.Powers));
        }
        if (Team.InCombat && !s.Ended && s.HandCards.Count > 0)
        {
            lines.Add($"[color=#8a8a8a]{T("手牌")}[/color] [color=#c8c8c8]" + string.Join(T("、"), s.HandCards) + "[/color]");
        }
        lines.Add($"[color=#8a8a8a]{T("药水 {0}", $"{s.Potions}/{s.PotionSlots}")}[/color] " + (s.PotionNames.Count > 0
            ? "[color=#c8c8c8]" + string.Join(T("、"), s.PotionNames) + "[/color]" : $"[color=#6a6a6a]{T("无")}[/color]"));
        return string.Join("\n", lines);
    }

    private static string KindName(DecisionKind k) => k switch
    {
        DecisionKind.Combat => T("战斗出牌"),
        DecisionKind.CardReward => T("选牌奖励"),
        DecisionKind.Map => T("地图路线"),
        DecisionKind.Shop => T("商店"),
        DecisionKind.Event => T("事件"),
        DecisionKind.Rest => T("休息处"),
        DecisionKind.CardSelect => T("选牌"),
        DecisionKind.Treasure => T("宝箱"),
        DecisionKind.Bundle => T("卡牌包"),
        DecisionKind.Reward => T("奖励"),
        _ => T("决定"),
    };

    private static string AdviceText()
    {
        string status = Status.Now();
        var lines = new List<string>();
        if (status.Length > 0 || Advisor.Ranking.Count == 0 || Advisor.Outdated || Advisor.Old)
        {
            lines.Add($"[color=#d8d0b8]{T("模型建议")}[/color]");
            lines.Add($"[color=#9a9a9a]{(status.Length > 0 ? status : T("等你做下一个决定…"))}[/color]");
            return string.Join("\n", lines);
        }
        lines.Add($"[color=#d8d0b8]{T("模型建议")}[/color]  [color=#8a8a8a]{KindName(Advisor.Kind)}{((Advisor.Kind == DecisionKind.CardReward && Advisor.WinnersStyle) || (Advisor.Kind == DecisionKind.CardSelect && Advisor.UpgradeStyle) ? T("（高手风格）") : Advisor.ByPoints ? T("（按胜率）") : "")}[/color]");
        if (Advisor.Kind == DecisionKind.CardSelect && Advisor.Alike.Count > 1)
        {
            lines.Add("[color=#ffd95a]" + T("这几张都差不多：{0}", string.Join(T("、"), Advisor.Alike.Select(static r => Advisor.Esc(r.A.Source.Card.Title)))) + "[/color]");
        }
        if (Advisor.Kind == DecisionKind.CardSelect && Advisor.Plan.Count > 1)
        {
            lines.Add("[color=#ffd95a]" + T("推荐选：{0}", string.Join(T("、"), Advisor.Plan.Select(c => Advisor.Esc(c.Title)))) + "[/color]");
        }
        string[] marks = { "①", "②", "③", "④", "⑤" };
        var rows = new List<string>();
        bool upgrade = Advisor.Kind == DecisionKind.CardSelect && Advisor.UpgradeStyle;
        bool winners = upgrade || (Advisor.Kind == DecisionKind.CardReward && Advisor.WinnersStyle);
        foreach (Advisor.Ranked r in upgrade ? Advisor.UpgradeList() : Advisor.Ranking)
        {
            if (r.Lacks.Length > 0)
            {
                continue; // of no use to this player: no number here either (Choices.LeaveUseless)
            }
            int k = rows.Count;
            if (Advisor.ByPoints)
            {
                if (!float.IsNaN(r.Points) && k < 5)
                {
                    bool star = PointNumbers.Near(r.Points);
                    rows.Add($"[cell]{(star ? "[color=#ffd95a]★ " : "[color=#c8c8c8]　 ")}{Advisor.TextOf(r)}[/color][/cell][cell][/cell][cell][color=#c8c8c8]{(star ? "" : $"\u2212{100 * r.Points:0.0}%")}[/color][/cell]");
                }
                continue;
            }
            if (Philosophers.Rules && Advisor.Kind == DecisionKind.Event && k < 5)
            {
                // By results, not by the network: no numbers, they would say more than is known.
                rows.Add($"[cell]{(k == 0 ? "[color=#ffd95a]★ " : "[color=#c8c8c8]　 ")}{Advisor.TextWithCurse(r)}[/color][/cell][cell][/cell][cell][/cell]");
                continue;
            }
            if (k >= 5 || (k > 0 && !Advisor.CurseMoved && r.Number < 0.02f))
            {
                break;
            }
            if (Advisor.CurseMoved && Advisor.Kind == DecisionKind.Event)
            {
                // The recommended one and the one it replaces; no percentages, the network's own would point at the other.
                if (k < 2)
                {
                    rows.Add($"[cell]{(k == 0 ? "[color=#ffd95a]★ " : "[color=#c8c8c8]　 ")}{Advisor.TextWithCurse(r)}[/color][/cell][cell][/cell][cell][color=#c8c8c8]{(k == 0 ? "" : T("有诅咒"))}[/color][/cell]");
                }
                continue;
            }
            string name = k == 0 ? $"[color=#ffd95a]{marks[k]} {Advisor.TextWithCurse(r)}[/color]" : $"{marks[k]} {Advisor.TextWithCurse(r)}";
            rows.Add($"[cell]{name}[/cell][cell]{Hud.Bar(r.Number, 8, k == 0 ? "#ffd95a" : "#c8c8c8")}[/cell][cell][color=#c8c8c8]{Pct(r.Number, false)}[/color][/cell]");
        }
        lines.Add("[table=3]" + string.Concat(rows) + "[/table]");
        float top = Advisor.Ranking[0].P;
        lines.Add("[color=#9a9a9a]" + (Advisor.CurseMoved && Advisor.Kind == DecisionKind.Event ? T("模型更想选带诅咒的那个；按设置改推荐这个，胜率差不多") : Philosophers.Rules && Advisor.Kind == DecisionKind.Event ? (Philosophers.Knows ? T("按战绩推荐颜色，差别不大，只作参考；读档看过的牌已经算进去") : T("按战绩推荐颜色，差别不大，只作参考")) : Advisor.ByPoints ? T("数字是比最好的选项少赢多少（百分点），★ 之间差得很少") : winners ? T("数字是推荐度，照通关玩家的习惯估的，按你喜欢的来") : top >= 0.7f ? T("模型很有把握") : top >= 0.4f ? T("模型比较倾向第一项") : T("几个选项差不多，按你的想法来")) + "[/color]");
        return string.Join("\n", lines);
    }

    /// <summary>"虚弱4 易伤4" in Chinese, "Weak 4, Vulnerable 4" in English.</summary>
    private static string PowerList(List<(string Name, int Amount, bool Debuff)> powers) =>
        string.Join(Texts.Chinese ? " " : ", ", powers.OrderByDescending(p => p.Debuff)
            .Select(p => $"[color={(p.Debuff ? "#ff9a9a" : "#a8e0a8")}]{p.Name}{(p.Amount != 0 ? (Texts.Chinese ? "" : " ") + p.Amount : "")}[/color]"));

    /// <summary>Every enemy: HP, block, this turn's intents and powers, and who can kill it now with which cards (only
    /// when that is certain; it never says that an enemy cannot be killed).</summary>
    private static string FoesText()
    {
        var lines = new List<string> { $"[color=#d8d0b8]{T("敌人")}[/color]" };
        if (!Team.InCombat || Team.Foes.Count == 0)
        {
            lines.Add($"[color=#9a9a9a]{T("不在战斗中")}[/color]");
            return string.Join("\n", lines);
        }
        foreach (FoeStatus f in Team.Foes.Take(5))
        {
            string hp = $"[color=#ff8a8a]{f.Hp}[/color][color=#8a8a8a]/{f.MaxHp}[/color]" + (f.Block > 0 ? $" [color=#8cc8ff]{T("挡{0}", f.Block)}[/color]" : "");
            string intent = f.Intents.Count > 0 ? "[color=#ffd95a]" + string.Join(" + ", f.Intents) + "[/color]" : $"[color=#7a7a7a]{T("无意图")}[/color]";
            lines.Add($"[color=#e8e8e8]{f.Name}[/color]  {hp}   {T("意图 {0}", intent)}");
            var sub = new List<string>();
            if (f.Powers.Count > 0)
            {
                sub.Add(PowerList(f.Powers));
            }
            foreach ((MegaCrit.Sts2.Core.Entities.Players.Player who, string cards) in f.Kills)
            {
                SeatStatus s = Team.Seats.FirstOrDefault(x => ReferenceEquals(x.P, who));
                sub.Add($"[color=#7ee07e]{(s == null || s.Me ? T("你能打死：{0}", cards) : T("{0}能打死：{1}", s.Who, cards))}[/color]");
            }
            if (sub.Count > 0)
            {
                lines.Add("    " + string.Join("  ", sub));
            }
        }
        if (Team.Foes.Count > 5)
        {
            lines.Add($"[color=#8a8a8a]{T("还有 {0} 个敌人", Team.Foes.Count - 5)}[/color]");
        }
        return string.Join("\n", lines);
    }

    private static string MapText(RunState run)
    {
        var ahead = Team.MapAhead(run);
        if (ahead is not { } m)
        {
            return $"[color=#d8d0b8]{T("这一幕")}[/color]\n[color=#9a9a9a]{T("还没有地图")}[/color]";
        }
        var lines = new List<string>
        {
            $"[color=#d8d0b8]{(m.Act.Length > 0 ? m.Act : T("这一幕"))}[/color]  [color=#8a8a8a]{T("BOSS")}[/color] [color=#ff9a9a]{(m.Boss.Length > 0 ? m.Boss : "?")}[/color]  [color=#8a8a8a]{T("还有 {0} 层", $"[/color]{m.FloorsLeft}[color=#8a8a8a]")}[/color]",
        };
        if (m.Rooms.Count > 0)
        {
            var parts = m.Rooms.Where(r => r.Max > 0).Select(r => $"[color=#8a8a8a]{r.Kind}[/color] {(r.Min == r.Max ? r.Min.ToString() : $"{r.Min}–{r.Max}")}").ToList();
            for (int i = 0; i < parts.Count; i += 3)
            {
                lines.Add(string.Join("  ", parts.Skip(i).Take(3)) + (i + 3 >= parts.Count ? $"  [color=#6a6a6a]{T("（最少–最多）")}[/color]" : ""));
            }
        }
        return string.Join("\n", lines);
    }

    private static bool CanShow() => !double.IsNaN(Brain.WinShown(0, RunManager.Instance?.State?.Players.Count ?? 1));

    /// <summary>The win rate per floor as a line chart (gridlines at 25 / 50 / 75%), rebuilt when a floor is added.</summary>
    private static void UpdateChart()
    {
        var h = WinRate.History;
        string key = h.Count == 0 ? "-" + CanShow() : $"{h.Count}:{h[^1].Floor}:{h[^1].P:0.000}";
        if (key == _chartKey)
        {
            return;
        }
        _chartKey = key;
        string title = $"[color=#d8d0b8]{T("胜率走势")}[/color] ";
        title += h.Count > 0
            ? $"[color=#8a8a8a]{T("最高 {0} · 最低 {1} · 现在 {2}", Pct(h.Max(x => x.P), false), Pct(h.Min(x => x.P), false), "[/color]" + Pct(h[^1].P))}"
            : CanShow() ? $"[color=#9a9a9a]{T("第一场战斗后开始记录")}[/color]" : $"[color=#9a9a9a]{T("这个人数的胜率还没校准，先不显示")}[/color]";
        Set(_trendTitle, title);
        foreach (Control c in ChartBits)
        {
            c.QueueFree();
        }
        ChartBits.Clear();
        Vector2 size = _chart.Size;
        foreach (int g in new[] { 0, 25, 50, 75, 100 })
        {
            float y = size.Y * (1 - g / 100f);
            var line = new ColorRect { Color = new Color(1f, 1f, 1f, g == 50 ? 0.22f : 0.1f), Position = new Vector2(0, y), Size = new Vector2(size.X, 1), MouseFilter = Control.MouseFilterEnum.Ignore };
            _chart.AddChild(line);
            ChartBits.Add(line);
            ChartBits.Add(ChartLabel($"{g}%", new Vector2(-52, y - 12), 16, new Color(0.55f, 0.55f, 0.55f)));
        }
        var pts = new List<Vector2>();
        for (int i = 0; i < h.Count; i++)
        {
            float x = h.Count == 1 ? size.X / 2 : size.X * i / (h.Count - 1);
            pts.Add(new Vector2(x, size.Y * (1 - Math.Clamp(h[i].P, 0f, 1f))));
        }
        _line.Points = pts.ToArray();
        for (int i = 0; i < pts.Count; i++)
        {
            int pct = (int)Math.Round(100.0 * h[i].P);
            var dot = new ColorRect
            {
                Color = pct >= 70 ? new Color(0.5f, 0.88f, 0.5f) : pct >= 40 ? new Color(1f, 0.85f, 0.35f) : new Color(1f, 0.48f, 0.48f),
                Position = pts[i] - new Vector2(4, 4),
                Size = new Vector2(8, 8),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            _chart.AddChild(dot);
            ChartBits.Add(dot);
        }
        if (h.Count > 0)
        {
            ChartBits.Add(ChartLabel(T("{0}层", h[0].Floor), new Vector2(-10, size.Y + 4), 16, new Color(0.55f, 0.55f, 0.55f)));
            if (h.Count > 1)
            {
                ChartBits.Add(ChartLabel(T("{0}层", h[^1].Floor), new Vector2(size.X - (Chinese ? 30 : 50), size.Y + 4), 16, new Color(0.55f, 0.55f, 0.55f)));
            }
        }
    }

    private static Label ChartLabel(string text, Vector2 at, int size, Color color)
    {
        var l = new Label { Text = text, Position = at, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        if (Fonts.OfTheGame() is { } font)
        {
            l.AddThemeFontOverride("font", font);
        }
        _chart.AddChild(l);
        return l;
    }

}

/// <summary>
/// Two buttons on the game's top bar, right before the map button: "详细" opens
/// the detail board, "提示" the advisor's settings panel (every switch, and turning the whole advisor off / on). The
/// mod's own Buttons, added to the bar's container when the bar is set up for a run.
/// </summary>
internal static class TopBarButton
{
    private const string NodeName = "SpireCoachBoardButton";
    private const string SettingsNodeName = "SpireCoachSettingsButton";
    private static Button _button, _settings;
    private static string _settingsText = "";

    internal static void Install(Harmony h)
    {
        try
        {
            var target = AccessTools.Method(typeof(NTopBar), nameof(NTopBar.Initialize));
            if (target == null)
            {
                Log.Warn($"[{Entry.Id}] NTopBar.Initialize not found: no top-bar buttons (Shift+F12 / Ctrl+F12 still work).", 1);
                return;
            }
            h.Patch(target, postfix: new HarmonyMethod(typeof(TopBarButton), nameof(Postfix)));
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] top-bar buttons not installed ({e.Message}).", 1);
        }
    }

    private static Button Make(string name, string text, string tooltip)
    {
        var b = new Button
        {
            Name = name,
            Text = text,
            TooltipText = tooltip,
            FocusMode = Control.FocusModeEnum.None,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            CustomMinimumSize = new Vector2(80, 64),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        var normal = new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.1f, 0.55f), BorderColor = new Color(1f, 0.85f, 0.35f, 0.5f) };
        normal.SetBorderWidthAll(2);
        normal.SetCornerRadiusAll(10);
        normal.ContentMarginLeft = normal.ContentMarginRight = 16; // the button is as wide as its word and this
        var hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = new Color(0.16f, 0.14f, 0.08f, 0.85f);
        hover.BorderColor = new Color(1f, 0.85f, 0.35f, 1f);
        b.AddThemeStyleboxOverride("normal", normal);
        b.AddThemeStyleboxOverride("hover", hover);
        b.AddThemeStyleboxOverride("pressed", hover);
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        b.AddThemeFontSizeOverride("font_size", 24);
        b.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.35f));
        b.AddThemeColorOverride("font_hover_color", new Color(1f, 0.95f, 0.7f));
        b.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        b.AddThemeConstantOverride("outline_size", 6);
        if (Fonts.OfTheGame(bold: true) is { } font)
        {
            b.AddThemeFontOverride("font", font);
        }
        return b;
    }

    private static NTopBar _bar;

    /// <summary>The potion place with this number in the top bar; null when it is not on the screen.</summary>
    internal static Control Potion(int slot) =>
        _bar != null && GodotObject.IsInstanceValid(_bar) && _bar.PotionContainer is { } c && GodotObject.IsInstanceValid(c) && slot >= 0 && slot < c._holders.Count ? c._holders[slot] : null;

    private static void Postfix(NTopBar __instance)
    {
        _bar = __instance;
        try
        {
            if (!Entry.Active || Guard.ForGood)
            {
                return; // no buttons that do nothing
            }
            Control map = __instance.Map;
            Node parent = map?.GetParent();
            if (parent == null || parent.GetNodeOrNull<Node>(NodeName) != null)
            {
                return;
            }
            Button settings = Make(SettingsNodeName, T("提示"), T("尖塔教练设置：开关每一项提示，或整个关掉（Ctrl+F12）"));
            settings.Pressed += () => Advisor.RequestSettings();
            parent.AddChild(settings);
            parent.MoveChild(settings, map.GetIndex());
            Button b = Make(NodeName, T("详细"), T("尖塔教练详细面板：全队状态、模型建议、敌人（Shift+F12）"));
            b.Pressed += () => Advisor.RequestBoard();
            parent.AddChild(b);
            parent.MoveChild(b, settings.GetIndex());
            _button = b;
            _settings = settings;
            _settingsText = "";
            Refresh();
            Log.Info($"[{Entry.Id}] top-bar buttons added.", 1);
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] top-bar buttons could not be added ({e.Message}).", 1);
        }
    }

    /// <summary>Every frame: "详细" only while the advisor is on (and its switch is on); "提示" shows the master state.</summary>
    internal static void Refresh()
    {
        if (_button != null && GodotObject.IsInstanceValid(_button))
        {
            _button.Visible = Settings.Enabled && Settings.On("board_button");
        }
        if (_settings != null && GodotObject.IsInstanceValid(_settings))
        {
            _settings.Visible = true;
            string text = Settings.Enabled ? T("提示") : T("提示·关");
            if (text != _settingsText)
            {
                _settingsText = text;
                _settings.Text = text;
                _settings.AddThemeColorOverride("font_color", Settings.Enabled ? new Color(1f, 0.85f, 0.35f) : new Color(0.62f, 0.62f, 0.62f));
            }
        }
    }

    /// <summary>The mod is off because of errors: no buttons that do nothing.</summary>
    internal static void Hide()
    {
        foreach (Button b in new[] { _button, _settings })
        {
            if (b != null && GodotObject.IsInstanceValid(b))
            {
                b.Visible = false;
            }
        }
    }
}
