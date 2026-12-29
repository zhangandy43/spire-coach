using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// What the player sees during the game: at the top right a line about this turn (and what is switched on in the settings), and marks on the game's own objects: a star
/// on the card, relic, place on the map or purchase that is recommended, "▼ 目标" above its target. All on the mod's own CanvasLayer; the game's nodes are only read.
/// </summary>
internal static class Hud
{
    private static CanvasLayer _layer;
    private static VBoxContainer _root;
    private static PanelContainer _adviceBox, _teamBox;
    private static RichTextLabel _winLabel, _panel, _team;
    private static readonly List<Label> Marks = new List<Label>();
    private static string _builtFor;
    private static string _panelText = "", _teamText = "", _winText = "";

    private static readonly Color Gold = new Color(1f, 0.85f, 0.35f);
    private static readonly Color Orange = new Color(1f, 0.6f, 0.2f);
    private static readonly Color Grey = new Color(0.72f, 0.72f, 0.72f);
    private static readonly Color Red = new Color(1f, 0.42f, 0.42f);
    private static readonly Color Soft = new Color(0.92f, 0.92f, 0.92f);

    internal static void Hide()
    {
        MarksShown = 0;
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            _layer.Visible = false;
        }
    }

    private static StyleBoxFlat Box(float alpha, int pad)
    {
        var s = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.05f, 0.07f, alpha),
            BorderColor = new Color(1f, 0.85f, 0.35f, 0.35f),
        };
        s.SetBorderWidthAll(1);
        s.SetCornerRadiusAll(8);
        s.SetContentMarginAll(pad);
        return s;
    }

    private static RichTextLabel Text()
    {
        var t = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.Off,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        t.AddThemeColorOverride("default_color", Soft);
        t.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        t.AddThemeConstantOverride("outline_size", 6);
        t.AddThemeConstantOverride("table_h_separation", 14);
        t.AddThemeConstantOverride("table_v_separation", 5);
        t.AddThemeFontSizeOverride("normal_font_size", 21);
        t.AddThemeFontSizeOverride("bold_font_size", 21);
        if (Fonts.OfTheGame() is { } font)
        {
            t.AddThemeFontOverride("normal_font", font);
            t.AddThemeFontOverride("bold_font", Fonts.OfTheGame(bold: true));
        }
        return t;
    }

    private static PanelContainer Section(float alpha, int pad, out RichTextLabel text)
    {
        var box = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
        box.AddThemeStyleboxOverride("panel", Box(alpha, pad));
        text = Text();
        box.AddChild(text);
        _root.AddChild(box);
        return box;
    }

    private static bool Ensure()
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
        {
            return false;
        }
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
        {
            if (_builtFor == Fonts.Key)
            {
                return _layer.IsInsideTree();
            }
            _layer.QueueFree(); // another language, another font
        }
        _builtFor = Fonts.Key;
        _layer = new CanvasLayer { Layer = 121, Name = Entry.Id + "Hud" };
        // The column at the top right: the win chance, the advice, the line about this turn; right-aligned and placed every frame from its own size.
        _root = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.AddThemeConstantOverride("separation", 6);
        _winLabel = Text();
        _winLabel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _root.AddChild(_winLabel);
        _adviceBox = Section(0.45f, 10, out _panel);
        _teamBox = Section(0.55f, 9, out _team);
        _layer.AddChild(_root);
        Marks.Clear();
        _swap = default;
        _panelText = _teamText = _winText = "";
        tree.Root.CallDeferred(Node.MethodName.AddChild, _layer);
        return false; // in the next picture it is there; before that it has no size
    }

    /// <summary>How a mark looks: the large star of a fight ("now"), the small one ("also this turn"), a number (or a target) on a dark plate. A star for the board before is as large, only pale.</summary>
    private enum Look { Star, SmallStar, Number, Warning, CornerStar, CornerNumber }

    private enum Side { Above, Below, Left }

    private static readonly StyleBoxEmpty Bare = new StyleBoxEmpty();
    private static StyleBoxFlat _plate;

    private static void StyleMark(Label l)
    {
        if (_plate == null)
        {
            _plate = new StyleBoxFlat { BgColor = new Color(0.05f, 0.05f, 0.07f, 0.6f) };
            _plate.SetCornerRadiusAll(6);
            _plate.ContentMarginLeft = _plate.ContentMarginRight = 8;
            _plate.ContentMarginTop = _plate.ContentMarginBottom = 1;
        }
        l.AddThemeStyleboxOverride("normal", _plate);
        l.AddThemeFontSizeOverride("font_size", 22);
    }

    private static Label Mark(int i)
    {
        while (Marks.Count <= i)
        {
            var l = new Label
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Visible = false,
            };
            l.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
            l.AddThemeConstantOverride("outline_size", 8);
            StyleMark(l);
            if (Fonts.OfTheGame(bold: true) is { } font)
            {
                l.AddThemeFontOverride("font", font);
            }
            _layer.AddChild(l);
            Marks.Add(l);
        }
        return Marks[i];
    }

    /// <summary>A marker with its text, shrunk to fit it. Nothing is touched when it already looks like that: a deck can carry forty of them.</summary>
    private static Label MarkWith(int i, string text, Color color, Look look)
    {
        StarsShown += color == Gold && text.StartsWith('★') ? 1 : 0;
        Label l = Mark(i);
        int size = look switch { Look.Star => 52, Look.SmallStar => 34, Look.Warning => 30, Look.CornerStar => 46, Look.CornerNumber => 21, _ => 22 };
        bool resized = l.GetThemeFontSize("font_size") != size;
        if (l.GetThemeColor("font_color") != color)
        {
            l.AddThemeColorOverride("font_color", color);
        }
        if (resized)
        {
            l.AddThemeFontSizeOverride("font_size", size);
            l.AddThemeStyleboxOverride("normal", look is Look.Number or Look.Warning or Look.CornerNumber ? _plate : Bare);
        }
        if (resized || l.Text != text)
        {
            l.Text = text;
            l.Size = Vector2.Zero; // the label's minimum size for this text
        }
        return l;
    }

    private static bool SetText(RichTextLabel label, ref string shown, string text)
    {
        if (text == shown)
        {
            return false;
        }
        shown = text;
        label.Text = text;
        return true;
    }

    internal static void Update(long now)
    {
        if (!Ensure())
        {
            return;
        }
        _layer.Visible = true;
        RunState run = RunManager.Instance?.State;
        int used = 0;
        Main.Clear();
        _expected = false;
        bool open = Settings.Show;
        bool inRun = run != null;
        bool toggledRecently = now - Advisor.ToggledMs < 2500;
        bool covered = inRun && Covered();
        StarsShown = 0;
        bool percent = !Choices.InFight || Settings.On("fight_percent"); // in a fight nothing but stars
        bool changed = SetText(_winLabel, ref _winText, open && inRun && (!covered || MapOpen) && percent && Settings.On("show_win") ? WinText() : "");
        _winLabel.Visible = _winText.Length > 0;

        string text = "", team = "";
        if (open && (inRun || toggledRecently))
        {
            text = PanelText(run, covered, ref used);
            if (toggledRecently)
            {
                string note = $"[color=#ffd95a]{T("尖塔教练：提示已打开")}[/color] [color=#9a9a9a]{T("（全部信息：顶栏“详细”或 Shift+F12）")}[/color]";
                text = note + (text.Length > 0 ? "\n" + text : "");
            }
            if (inRun && !covered && Brain.Connected)
            {
                team = TeamText();
            }
        }
        else if (!open && toggledRecently)
        {
            text = $"[color=#d8d0b8]{T("尖塔教练：提示已收起（按 F12 打开）")}[/color]";
        }
        changed |= SetText(_panel, ref _panelText, text);
        changed |= SetText(_team, ref _teamText, team);
        _adviceBox.Visible = text.Length > 0;
        _teamBox.Visible = team.Length > 0;
        if (changed)
        {
            _root.Size = Vector2.Zero; // shrink to the new content
        }
        float w = _root.GetViewportRect().Size.X;
        float edge = Advisor.Kind == DecisionKind.CardSelect && Advisor.Ranking.Count > 0 && (!Choices.OfFight || GridOpen()) ? 0.065f * w : 16; // left of the scroll bar of a deck or a pile
        _root.Position = new Vector2(w - edge - _root.Size.X, 188);
        _root.Visible = !Board.Open; // the board covers the screen; its own texts replace this column
        for (int i = used; i < Marks.Count; i++)
        {
            Marks[i].Visible = false;
        }
        UnderTips(used);
        MarksShown = used;
        WatchStar(now, open && inRun && !covered, used);
    }

    /// <summary>The marks of this picture that are the recommendation itself, whatever their sign: the star, the hollow "wait" star, the mark on the target. They are never hidden.</summary>
    private static readonly HashSet<int> Main = new HashSet<int>();

    private static void IsMain(int from, int used)
    {
        for (int i = from; i < used; i++)
        {
            Main.Add(i);
        }
    }

    private static bool Star(string text) => text.StartsWith('★') || text.StartsWith('☆');

    private static long _starless = -1;
    private static bool _starlessSaid;

    /// <summary>A star was left out in this picture for a good reason: its thing is still fading in, or the enlarged neighbour covers the corner of its card.</summary>
    private static bool _expected;

    /// <summary>
    /// The worst fault there is: an answer is there, no window lies over the thing it is for, and no star is to be seen. It must not happen. If it does for more than 0.7 s, one line in the
    /// log says for what and why, so that it can be found afterwards. A card the player holds has no star, and one that is scrolled away has its name at the edge.
    /// This only looks: an error in here costs a line in the log and never a star.
    /// </summary>
    private static void WatchStar(long now, bool open, int used)
    {
        try
        {
            if (!open || !Missing(used))
            {
                _starless = -1;
                _starlessSaid = false;
                return;
            }
            if (_starless < 0)
            {
                _starless = now;
            }
            if (_starlessSaid || now - _starless < 700)
            {
                return;
            }
            _starlessSaid = true;
            LegalAction a = Advisor.Ranking[0].A;
            Control node = PlaceOf(a);
            string why = node == null || !GodotObject.IsInstanceValid(node) ? "its place was not found" : !node.IsVisibleInTree() ? "its place is hidden" : !Seen(node) ? "its place is see-through" : "its place is off the screen";
            // The move by its key: the words for the player can hold the name of a teammate.
            MegaCrit.Sts2.Core.Logging.Log.Info($"[{Entry.Id}] NO STAR for 0.7 s: {Advisor.Kind} {Advisor.ActionKey(RunManager.Instance.State, a)}: {why}; plan {Advisor.Plan.Count}, marks {used}, {(Advisor.Outdated || Advisor.Old ? "old" : "new")} answer {Advisor.Answers}", 1);
        }
        catch (Exception e)
        {
            if (!_watchFailed)
            {
                _watchFailed = true;
                MegaCrit.Sts2.Core.Logging.Log.Warn($"[{Entry.Id}] the look for missing stars failed: {e.GetType().Name}", 1);
            }
        }
    }

    private static bool _watchFailed;

    /// <summary>There is an answer that should be on the screen, and nothing of it is.</summary>
    private static bool Missing(int used)
    {
        if (!Brain.Connected || !Settings.On("marks") || Advisor.Ranking.Count == 0 || Advisor.Outdated && !Advisor.Dimmed || _expected)
        {
            return false;
        }
        for (int i = 0; i < used; i++)
        {
            if (Marks[i].Visible && Star(Marks[i].Text))
            {
                return false;
            }
        }
        return Advisor.Kind switch
        {
            DecisionKind.Combat => NPlayerHand.Instance is not { InCardPlay: true },
            // The choice is made and its window has closed, only the card behind it still waits for a teammate's: nothing is to be chosen.
            DecisionKind.CardSelect => !Prompts.Closing(Advisor.OpenPrompt) && !Prompts.Preview(Advisor.OpenPrompt) && !Prompts.Peeking(Advisor.OpenPrompt) && !(Unseen.Count > 0 && GridOpen())
                && !(Picks.Any && !Picks.Enough && Choices.Nothing(Advisor.Ranking[0])), // "none of these" after he has picked one: there is nothing it could stand on
            DecisionKind.Event => !Talking, // the options wait below the edge of the text
            DecisionKind.Treasure => TreasureCapture.Opened && !(Choices.Nothing(Advisor.Ranking[0]) && SkipRelic == null), // else the chest is closed; "skip" comes two and a half seconds after the relic
            DecisionKind.Bundle => !Windows.BundlesHidden,
            DecisionKind.Reward => !(Choices.Nothing(Advisor.Ranking[0]) && Windows.OpenRewards()?.Window?._proceedButton is { IsEnabled: false }),
            DecisionKind.Rest => !(RestButton(Advisor.Ranking[0].A) is { IsEnabled: false }),
            _ => true,
        };
    }

    /// <summary>What the star of this move stands on.</summary>
    private static Control PlaceOf(LegalAction a) => Advisor.Kind switch
    {
        DecisionKind.Combat when a.Verb == Verb.EndTurn => NCombatRoom.Instance?.Ui?.EndTurnButton,
        DecisionKind.Combat when a.Verb == Verb.PlayCard && a.Source.Card is CardModel card => NPlayerHand.Instance?.GetCardHolder(card),
        DecisionKind.CardReward when a.Verb == Verb.PickOfferCard && a.Source.Card is CardModel card => RewardScreen()?.GetCardHolder(card),
        DecisionKind.CardSelect when a.Verb == Verb.SelectCard && a.Source.Card is CardModel card => HolderOf(card),
        DecisionKind.Bundle when a.Source.Kind == RefKind.Bundle => BundleOf(a)?.Hitbox,
        _ => NodeOf(a).Node,
    };

    /// <summary>The game's own explanations ("Block: until next turn ...") lie over the cards beside them. A number or a small star that would stand in the middle of such a text belongs to a card below it: hidden while the text is there.
    /// The recommendation itself always stays (<see cref="Main"/>): it is what the player looks for.</summary>
    private static void UnderTips(int used)
    {
        if (used == 0 || MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet._activeHoverTips.Count == 0)
        {
            return;
        }
        foreach (var tip in MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet._activeHoverTips.Values)
        {
            if (tip == null || !GodotObject.IsInstanceValid(tip) || !tip.IsVisibleInTree())
            {
                continue;
            }
            foreach (Control box in new Control[] { tip._textHoverTipContainer, tip._cardHoverTipContainer })
            {
                foreach (Node child in box != null && GodotObject.IsInstanceValid(box) ? box.GetChildren() : new Godot.Collections.Array<Node>())
                {
                    if (child is not Control { Visible: true } text)
                    {
                        continue;
                    }
                    Rect2 area = Area(text);
                    for (int i = 0; i < used; i++)
                    {
                        if (Marks[i].Visible && !Main.Contains(i) && area.HasPoint(Marks[i].Position + Marks[i].Size / 2))
                        {
                            Marks[i].Visible = false;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// A window of the game lies over the thing the advice is for: the deck, a pile, the menu, the map, a card shown large, a message. Our marks are on a layer of their own above all of them,
    /// so nothing is drawn until the window is closed. The advice itself stays and is there again at once.
    /// </summary>
    private static bool Covered()
    {
        static bool Open(CanvasItem c) => c != null && GodotObject.IsInstanceValid(c) && c.Visible;
        if (MegaCrit.Sts2.Core.Nodes.NGame.Instance is { } game && (Open(game.InspectCardScreen) || Open(game.InspectRelicScreen) || Open(game.FeedbackScreen))
            || MegaCrit.Sts2.Core.Nodes.CommonUi.NModalContainer.Instance?.OpenModal != null)
        {
            return true;
        }
        if (MegaCrit.Sts2.Core.Nodes.NRun.Instance == null)
        {
            return false;
        }
        if (MegaCrit.Sts2.Core.Nodes.Screens.Capstones.NCapstoneContainer.Instance is { InUse: true }
            || Advisor.Kind != DecisionKind.Map && MapOpen)
        {
            return true;
        }
        // Windows that ask for cards or give rewards: they cover the room and the hand, and only their own cards have marks then.
        // A reward window from which everything is taken stays in the game's list, but nothing of it is to be seen any more.
        return MegaCrit.Sts2.Core.Nodes.Screens.Overlays.NOverlayStack.Instance?.Peek() is CanvasItem top && GodotObject.IsInstanceValid(top) && top.IsVisibleInTree()
               && top is not MegaCrit.Sts2.Core.Nodes.Screens.NRewardsScreen { IsComplete: true } && Advisor.Kind switch
        {
            DecisionKind.Combat or DecisionKind.Event or DecisionKind.Rest or DecisionKind.Shop or DecisionKind.Treasure => !Advisor.Unknown,
            DecisionKind.CardSelect => !Advisor.Unknown && Prompts.ScreenOf(Advisor.OpenPrompt) is NPlayerHand,
            _ => false,
        };
    }

    private static bool MapOpen => MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance is { } map && GodotObject.IsInstanceValid(map) && map.IsOpen;

    private static readonly Dictionary<ulong, (long First, long Last)> Fading = new Dictionary<ulong, (long First, long Last)>();

    /// <summary>Can the thing be seen at all? The game lets buttons and cards fade in; a star beside an empty place says nothing. No fading takes longer than a second and a half: after that
    /// the star is shown whatever the number says. Not at a rest site: there the buttons fade out when the choice is made, and stay so.</summary>
    private static bool Seen(Node n)
    {
        float alpha = 1;
        Node thing = n;
        for (; n != null && alpha >= 0.4f; n = n.GetParent())
        {
            if (n is CanvasLayer)
            {
                break;
            }
            alpha *= n is CanvasItem c ? c.Modulate.A : 1;
        }
        if (alpha >= 0.4f || thing == null)
        {
            return alpha >= 0.4f;
        }
        if (Fading.Count > 300)
        {
            Fading.Clear();
        }
        long now = (long)Time.GetTicksMsec();
        ulong id = thing.GetInstanceId();
        long first = Fading.TryGetValue(id, out var f) && now - f.Last < 250 ? f.First : now;
        Fading[id] = (first, now);
        return Advisor.Kind != DecisionKind.Rest && now - first > 1500;
    }

    /// <summary>How many cards or options had a large star in the last frame.</summary>
    internal static int StarsShown { get; private set; }

    /// <summary>How many marks the last frame drew.</summary>
    internal static int MarksShown { get; private set; }

    /// <summary>A line of its own for every sentence, and for what stands in brackets behind it: in one line some of them would go half over the screen.</summary>
    internal static string Lines(string sentences) => sentences.Replace(". ", ".\n").Replace("。", "。\n").Replace(" (", "\n(").Replace("（", "\n（").TrimEnd('\n'); // zh-ok: the end of a sentence, a bracket

    private static string WinText()
    {
        if (!WinRate.Known)
        {
            return "";
        }
        int pct = (int)Math.Round(100.0 * WinRate.Now);
        string col = pct >= 70 ? "#7ee07e" : pct >= 40 ? "#ffd95a" : "#ff7b7b";
        string s = T("AI 接着打的胜率约 {0}", $"[color={col}]{pct}%[/color]");
        if (WinRate.Delta is float d)
        {
            int dd = (int)Math.Round(100.0 * d);
            if (dd != 0)
            {
                s += dd > 0 ? $" [color=#7ee07e]↑{dd}[/color]" : $" [color=#ff7b7b]↓{-dd}[/color]";
            }
        }
        return s;
    }

    private static string Title => $"[color=#d8d0b8]{T("尖塔教练建议")}[/color]";

    private static string Header() => Title + (Advisor.Held ? $"  [color=#9a9a9a]{T("队友出牌中，会随时更新")}[/color]" : "");

    /// <summary>Bar segments: each (cells, colour) drawn as coloured heavy horizontal lines (a thin bar that never
    /// touches the rows above and below).</summary>
    internal static string Segments(params (int Cells, string Color)[] parts)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (cells, color) in parts)
        {
            if (cells > 0)
            {
                sb.Append($"[color={color}]").Append('\u2501', cells).Append("[/color]");
            }
        }
        return sb.ToString();
    }

    /// <summary>A bar of <paramref name="cells"/> cells: filled share in <paramref name="fill"/>, the rest dark.</summary>
    internal static string Bar(float share, int cells, string fill)
    {
        int n = Math.Clamp((int)Math.Round(share * cells), share > 0.004f ? 1 : 0, cells);
        return Segments((n, fill), (cells - n, "#ffffff30"));
    }

    private static string PanelText(RunState run, bool covered, ref int used)
    {
        Unseen.Clear();
        string status = Status.Now();
        if (status.Length > 0)
        {
            return $"{Title}\n[color=#bbbbbb]{Lines(status)}[/color]";
        }
        if (run == null || covered)
        {
            return "";
        }
        if (Advisor.Outdated)
        {
            if (Advisor.Dimmed && Advisor.Ranking.Count > 0 && Settings.On("marks")) // the last blow of a fight can leave no answer to dim
            {
                PlaceFight(ref used, dim: true);
            }
            return Choices.OfFight && Settings.On("fight_percent") ? $"{Title}  [color=#9a9a9a]{T("局面变了，更新中…")}[/color]" : "";
        }
        // An open prompt keeps the stars of the picked cards without a new answer. Right after it has opened the last answer is still that of the fight, and it is taken back: then there is
        // nothing to draw (a prompt without a single card, Cosmic Indifference with an empty discard pile, never gets an answer at all).
        if ((Advisor.Ranking.Count > 0 || Advisor.PromptOpen && Advisor.Kind == DecisionKind.CardSelect) && Settings.On("marks") && !(Advisor.Kind == DecisionKind.CardSelect && Prompts.Preview(Advisor.OpenPrompt))
            && !(Advisor.Kind == DecisionKind.Bundle && Windows.BundlesHidden))
        {
            PlaceMarks(ref used);
            if (Unseen.Count > 0 && GridOpen() && Advisor.Kind == DecisionKind.CardSelect && !(Choices.OfFight && Settings.On("fight_percent")))
            {
                // One name in a line, so that they fit between the cards and the scroll bar: in a single line they lay over the last card of the row, and their star looked like one for that card.
                return $"[color=#ffd95a][font_size={(Texts.Chinese ? 21 : 17)}]" + string.Join("\n", Unseen.GroupBy(static c => Advisor.Esc(c.Title)).Select(static g => "★ " + g.Key + (g.Count() > 1 ? " ×" + g.Count() : ""))) + "[/font_size][/color]";
            }
        }
        // The list of the best three, for a fight only and only when it is asked for: outside fights the numbers stand on the options themselves.
        if (Advisor.Ranking.Count == 0 || !Choices.OfFight || !Settings.On("fight_percent"))
        {
            return "";
        }
        var lines = new List<string> { Header() };
        if (Advisor.Kind == DecisionKind.CardSelect && Advisor.Plan.Count > 1)
        {
            lines.Add("[color=#ffd95a]" + T("推荐选：{0}", string.Join(T("、"), Advisor.Plan.Select(c => Advisor.Esc(c.Title)))) + "[/color]");
        }
        if (Advisor.Kind == DecisionKind.Combat && Advisor.TurnCards != null && Advisor.Ranking[0].A.Verb == Verb.PlayCard)
        {
            lines.Add(TurnTable());
            return string.Join("\n", lines);
        }
        string[] marks = { "①", "②", "③" };
        var rows = new List<string>();
        IEnumerable<Advisor.Ranked> list = Advisor.Kind == DecisionKind.Combat ? Advisor.Ranking.Where(static (r, i) => i == 0 || !PassedPotions.Is(r)) : Advisor.Ranking; // a potion the star has come back to stands where the star is
        foreach (Advisor.Ranked r in list)
        {
            int k = rows.Count;
            if (k >= marks.Length || (k > 0 && !r.Taken && !r.Declined && !Advisor.CurseMoved && r.Number < 0.05f))
            {
                break;
            }
            string name = k == 0 ? $"[color=#ffd95a]{marks[k]} {Advisor.TextWithCurse(r)}[/color]" : $"{marks[k]} {Advisor.TextWithCurse(r)}";
            string pct = $"[color=#c8c8c8]{Math.Round(100.0 * r.Number)}%[/color]";
            rows.Add($"[cell]{name}[/cell][cell]{Bar(r.Number, 8, k == 0 ? "#ffd95a" : "#c8c8c8")}[/cell][cell]{pct}[/cell]");
        }
        if (Advisor.Kind == DecisionKind.Combat)
        {
            rows.AddRange(PassedRows());
        }
        lines.Add("[table=3]" + string.Join("", rows) + "[/table]");
        return string.Join("\n", lines);
    }

    /// <summary>The cards of this turn, the next one first; the percentage is that of playing it right now. The same cards as the stars in the hand.</summary>
    private static string TurnTable()
    {
        var rows = new List<string>();
        foreach (var (r, copies) in Advisor.TurnList())
        {
            bool first = rows.Count == 0;
            rows.Add($"[cell]{(first ? "[color=#ffd95a]★ " : "☆ ")}{Advisor.TextOf(r)}{(copies > 1 ? " ×" + copies : "")}{(first ? "[/color]" : "")}[/cell][cell][color=#c8c8c8]{(first ? T("先打") : T("也打"))}[/color][/cell][cell][color=#c8c8c8]{Math.Round(100.0 * r.P)}%[/color][/cell]");
        }
        rows.AddRange(PassedRows());
        return "[table=3]" + string.Join("", rows) + "[/table]";
    }

    /// <summary>Potions passed over in this fight: still there, but quiet.</summary>
    private static IEnumerable<string> PassedRows() => PassedPotions.Shown.Where(static s => !PassedPotions.Starred(s.Id)).Take(2)
        .Select(static s => $"[cell][color=#a8a8a8]　 {T("药水 {0}", s.Name)}[/color][/cell][cell][/cell][cell][color=#a8a8a8]{Math.Round(100.0 * s.P)}%[/color][/cell]");

    /// <summary>One short line under the advice: <see cref="Team.Line"/>.</summary>
    private static string TeamText()
    {
        if (Advisor.Unknown && Settings.KindOn(Windows.CrystalSphere ? DecisionKind.Event : DecisionKind.CardSelect))
        {
            return $"[color=#c8c8c8]{T("这里没有建议")}[/color]"; // the network has no useful answer here: said, so that nobody waits for a star
        }
        string danger = Settings.On("danger") ? Team.Line() : "", reload = ReloadWatch.Line();
        return reload.Length > 0 && !danger.Contains("#ff6b6b", StringComparison.Ordinal) ? reload : danger; // one line at a time; somebody who dies this turn comes first
    }

    /// <summary>The marks on the game's objects. In a fight only stars: large = now, small = also this turn. A choice for the deck, a relic or
    /// a purchase: a small number on every option, a star next to the best. Map, events, rest sites: a star on the best.</summary>
    private static void PlaceMarks(ref int used)
    {
        if (Advisor.Kind == DecisionKind.Combat)
        {
            PlaceFight(ref used, dim: false);
            return;
        }
        if (Advisor.Kind == DecisionKind.CardSelect)
        {
            RefreshHolders();
            foreach (CardModel old in Picks.Fading) // wanted by the answer before; the new one is on its way, or the full number is picked
            {
                PlaceCard(ref used, HolderOf(old), "★", Dim, Look.Star);
            }
            if (Choices.OfFight || Advisor.Ranking.Count == 0)
            {
                PlacePick(ref used);
                IsMain(0, used);
                return;
            }
            foreach (CardModel taken in Picks.Kept)
            {
                PlaceCard(ref used, HolderOf(taken), "★", Gold, Look.Star);
            }
            IsMain(0, used);
        }
        if (Advisor.Ranking.Count == 0)
        {
            return;
        }
        foreach (Choices.Mark m in Choices.Marks())
        {
            if (Choices.Nothing(m.R) && !m.Star && m.R.A.Source.Kind != RefKind.CardRewardAlt)
            {
                continue; // a percentage on an arrow or a check mark says nothing; only a star does
            }
            if (Advisor.Old && !(m.Star && Advisor.StillThere(m.R.A)))
            {
                continue; // the answer to the page, shop or step of the map before: only its star stays, pale, until the new one is there
            }
            bool outside = Advisor.Kind == DecisionKind.Shop && FakeShop.OpenWindow() == null; // before the merchant's window is opened: one star, on him, the potion for him or the way out
            if (outside && !ReferenceEquals(m.R, Advisor.Ranking[0]))
            {
                continue;
            }
            string text = m.Number.Length == 0 || Advisor.Old || outside ? m.Star ? "★" : "" : (m.Star ? "★ " : "") + m.Number;
            LegalAction a = m.R.A;
            bool warn = m.Warn && !m.Star && Pointed(m);
            Look look = m.Number.Length == 0 || Advisor.Old || outside ? Look.Star : warn ? Look.Warning : Look.Number;
            Color color = m.Star ? Advisor.Old ? Dim : Gold : warn ? Orange : Advisor.ByPoints ? Grey : Soft;
            int from = used;
            if (m.Star && !Advisor.Old && Advisor.Kind == DecisionKind.Reward && Choices.Potion(m.R))
            {
                PlaceSwap(ref used, a); // a star alone would leave open whether to drink or to discard, a sentence alone which potion is meant
                IsMain(from, used);
                continue;
            }
            if (a.Source.Kind == RefKind.Bundle)
            {
                PlaceBundle(ref used, BundleOf(a), text, color);
                IsMain(from, used);
            }
            else if (a.Verb is Verb.PickOfferCard or Verb.SelectCard && m.Card is { } own)
            {
                CardModel card = a.Verb == Verb.SelectCard ? Picks.Instead(own) : own;
                if (!m.Star && a.Verb == Verb.SelectCard && Advisor.ByPoints && m.Warn && Pointed(HolderOf(card)))
                {
                    continue; // the orange number takes its place (WarnPointed)
                }
                if (!PlaceCard(ref used, a.Verb == Verb.SelectCard ? HolderOf(card) : RewardScreen()?.GetCardHolder(card), text, color, look) && m.Star)
                {
                    Unseen.Add(card);
                }
                IsMain(from, m.Star ? used : from);
            }
            else
            {
                (Control node, Side side) = NodeOf(a);
                Label main = Place(ref used, node, text, color, side, look) ? Marks[used - 1] : null;
                IsMain(from, m.Star ? used : from);
                if (m.Curse && !Advisor.Old)
                {
                    PlaceCurse(ref used, node, main, side);
                }
            }
        }
        if (Advisor.Kind == DecisionKind.Rest && !Advisor.Old)
        {
            int from = used;
            PlaceMend(ref used);
            IsMain(from, used);
        }
        if (Advisor.ByPoints && Advisor.Kind == DecisionKind.CardSelect)
        {
            WarnPointed(ref used);
        }
    }

    /// <summary>Is the mouse over this card or button, or does the controller stand on it? The game's own state, the one that makes the card larger.</summary>
    private static bool Pointed(NCardHolder h) => h != null && GodotObject.IsInstanceValid(h) && (h._isFocused || h._isHovered);

    private static bool Pointed(Choices.Mark m) => m.Card is { } card ? Pointed(RewardScreen()?.GetCardHolder(card))
        : NodeOf(m.R.A).Node is MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl { IsFocused: true };

    /// <summary>Upgrade or removal: what the card under the mouse costs, from three points on; every copy of a card counts.</summary>
    private static void WarnPointed(ref int used)
    {
        foreach (var (card, holder) in Holders)
        {
            string face = Pointed(holder) ? CardClassKey.Of(card) : "";
            if (face.Length > 0 && holder.IsVisibleInTree() && Advisor.Ranking.Find(r => r.A.Verb == Verb.SelectCard && r.A.Source.Card is CardModel c && CardClassKey.Of(c) == face) is { } r
                && PointNumbers.Costly(r.Points) && !Choices.Starred().Contains(r))
            {
                PlaceCard(ref used, holder, PointNumbers.Cost(r.Points), Orange, Look.Warning);
                return;
            }
        }
    }

    /// <summary>"带诅咒" in red next to the number or the star of an option, or alone in their place: a warning, so it also stands on options
    /// without either.</summary>
    private static void PlaceCurse(ref int used, Control node, Label main, Side side)
    {
        if (!Place(ref used, node, T("带诅咒"), Red, side))
        {
            return;
        }
        Label note = Marks[used - 1];
        if (main == null)
        {
            return;
        }
        float y = main.Position.Y + (main.Size.Y - note.Size.Y) / 2;
        if (side == Side.Left)
        {
            note.Position = new Vector2(Math.Max(4, main.Position.X - note.Size.X - 6), y);
            return;
        }
        float left = main.Position.X + main.Size.X / 2 - (main.Size.X + 6 + note.Size.X) / 2; // the two together above the middle of the option
        main.Position = new Vector2(left, main.Position.Y);
        note.Position = new Vector2(left + main.Size.X + 6, y);
    }

    /// <summary>Starred cards of an open deck or pile that are scrolled out of the screen: named in the corner, or nobody would find them.</summary>
    private static readonly List<CardModel> Unseen = new List<CardModel>();

    private static MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardSelectionScreen RewardScreen() =>
        CardRewardCapture.Screen is { } s && GodotObject.IsInstanceValid(s) ? s : null;

    /// <summary>The cards of this option on the screen "choose a pack".</summary>
    private static MegaCrit.Sts2.Core.Nodes.Cards.NCardBundle BundleOf(LegalAction a) => Windows.OpenBundles()?.Window?._bundleRow is { } row && GodotObject.IsInstanceValid(row)
        ? row.GetChildren().OfType<MegaCrit.Sts2.Core.Nodes.Cards.NCardBundle>().FirstOrDefault(b => GodotObject.IsInstanceValid(b) && ReferenceEquals(b.Bundle, a.Source.Object)) : null;

    /// <summary>
    /// The star of a bundle: large, on the top right corner of the card that lies in front (the last one), as on the cards of a deck. When its cards are elsewhere for a moment
    /// (they fly back out of the preview), on the corner of the place that is clicked.
    /// </summary>
    private static bool PlaceBundle(ref int used, MegaCrit.Sts2.Core.Nodes.Cards.NCardBundle bundle, string text, Color color)
    {
        if (bundle?.Hitbox is not { } hit || !GodotObject.IsInstanceValid(hit) || !hit.IsVisibleInTree())
        {
            return false;
        }
        if (!Seen(hit))
        {
            _expected |= Star(text);
            return false;
        }
        Vector2 corner;
        if (bundle.CardNodes.LastOrDefault() is { } front && GodotObject.IsInstanceValid(front) && front.IsVisibleInTree() && bundle.IsAncestorOf(front))
        {
            Vector2 card = MegaCrit.Sts2.Core.Nodes.Cards.NCard.defaultSize; // the node itself is a point in the middle of the card
            corner = front.GetGlobalTransformWithCanvas() * new Vector2(0.45f * card.X, -0.465f * card.Y);
        }
        else
        {
            Rect2 area = Area(hit);
            corner = new Vector2(area.End.X - 0.05f * area.Size.X, area.Position.Y + 0.035f * area.Size.Y);
        }
        Label l = MarkWith(used++, text, color, Look.CornerStar);
        l.Position = corner - l.Size / 2;
        l.Visible = true;
        return true;
    }

    /// <summary>The button "skip" of an opened chest, as soon as it can be pressed.</summary>
    private static Control SkipRelic => MegaCrit.Sts2.Core.Nodes.NRun.Instance?.TreasureRoom?.ProceedButton is { IsSkip: true, IsEnabled: true } skip && GodotObject.IsInstanceValid(skip) ? skip : null;

    /// <summary>
    /// The potion that has to go because all places are taken: the star lies on the lower edge of that potion, and below it is written by name what goes and what comes.
    /// (In one centred line the star of a wide text would lie on a relic far to the left, and nothing would say which potion is meant.)
    /// </summary>
    private static void PlaceSwap(ref int used, LegalAction a)
    {
        (Control node, Side side) = NodeOf(a);
        if (!Place(ref used, node, "★", Gold, side, Look.Star))
        {
            return;
        }
        Label star = Marks[used - 1];
        Label l = MarkWith(used++, SwapText(a), Gold, Look.Number); // small letters on a dark plate: to be read on a row of relics too
        float width = _layer.GetViewport().GetVisibleRect().Size.X;
        l.Position = new Vector2(Math.Clamp(star.Position.X + (star.Size.X - l.Size.X) / 2, 4, Math.Max(4, width - l.Size.X - 4)), star.Position.Y + 1.5f * star.Size.Y - 4);
        l.Visible = true;
    }

    private static string SwapText(LegalAction a)
    {
        var me = Advisor.Me(RunManager.Instance?.State);
        PotionModel own = me?.GetPotionAtSlotIndex(a.Source.Index), other = null;
        int offered = 0;
        if (me is { HasOpenPotionSlots: false } && Windows.OpenRewards()?.Set is { } set)
        {
            foreach (MegaCrit.Sts2.Core.Rewards.Reward r in set.Rewards)
            {
                if (r is MegaCrit.Sts2.Core.Rewards.PotionReward { SuccessfullySelected: false } p)
                {
                    offered++;
                    other = p.Potion;
                }
            }
        }
        other = offered == 1 ? other : null; // of several it is not known which one the network wants
        if (_swap.Text != null && _swap.What == a.Verb && ReferenceEquals(_swap.Own, own) && ReferenceEquals(_swap.Other, other))
        {
            return _swap.Text; // in every picture: the names are not put together anew
        }
        string held = Advisor.NameOf(own), fresh = other == null ? null : Advisor.NameOf(other);
        string text = a.Verb == Verb.DiscardPotion ? fresh != null ? T("丢掉「{0}」，换「{1}」", held, fresh) : T("丢掉「{0}」，腾出位置", held)
            : fresh != null ? T("先喝掉「{0}」，再拿「{1}」", held, fresh) : T("先喝掉「{0}」", held);
        _swap = (a.Verb, own, other, text);
        return text;
    }

    private static (Verb What, PotionModel Own, PotionModel Other, string Text) _swap;

    /// <summary>The control of an option that is no card, and on which side of it the mark stands.</summary>
    private static (Control Node, Side Side) NodeOf(LegalAction a)
    {
        if (a.Verb is Verb.UsePotion or Verb.DiscardPotion)
        {
            if (Advisor.Me(RunManager.Instance?.State)?.GetPotionAtSlotIndex(a.Source.Index) == null)
            {
                return (null, Side.Below); // drunk already
            }
            return Advisor.Kind == DecisionKind.Shop && FakeShop.CloseFirst(a) ? (FakeShop.OpenWindow()?._backButton, Side.Above) : (TopBarButton.Potion(a.Source.Index), Side.Below);
        }
        switch (Advisor.Kind)
        {
            case DecisionKind.CardReward when a.Source.Kind == RefKind.CardRewardAlt && RewardScreen() is { } screen
                                              && screen._rewardAlternativesContainer is { } box && GodotObject.IsInstanceValid(box):
            {
                // The buttons stand in the order of the alternatives; the ones of an earlier offer may still wait to be deleted.
                var buttons = box.GetChildren().OfType<MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NCardRewardAlternativeButton>().Where(static b => !b.IsQueuedForDeletion()).ToList();
                int i = a.Source.Index;
                return (buttons.Count == (screen._extraOptions?.Count ?? 0) && i >= 0 && i < buttons.Count ? buttons[i] : null, Side.Above);
            }
            case DecisionKind.CardSelect:
                return (TakeNone ?? (a.Verb == Verb.Cancel ? _close != null && GodotObject.IsInstanceValid(_close) && _close.IsEnabled ? _close : null : null), Side.Above);
            case DecisionKind.Bundle: // "skip"; the bundles themselves: PlaceBundle
                return (Windows.OpenBundles()?.Window is { } w && NewScreens.SkipBundles(w) is { IsEnabled: true } none ? none : null, Side.Above);
            case DecisionKind.Reward when Windows.OpenRewards()?.Window is { } rewards:
                return a.Source.Kind == RefKind.Reward
                    ? (rewards._rewardButtons.OfType<MegaCrit.Sts2.Core.Nodes.Rewards.NRewardButton>().FirstOrDefault(b => GodotObject.IsInstanceValid(b) && ReferenceEquals(b.Reward, a.Source.Object)), Side.Left)
                    : (rewards._proceedButton is { IsEnabled: true } go ? go : null, Side.Above);
            case DecisionKind.Shop when FakeShop.OpenWindow() == null: // only with a foul potion for the merchant: it is thrown from outside his window
                return (FakeShop.Outside(a), Side.Above);
            case DecisionKind.Shop when FakeShop.OpenWindow() is { } inv:
            {
                if (a.Source.Kind != RefKind.ShopEntry)
                {
                    return (inv._backButton, Side.Above);
                }
                var slot = inv.GetAllSlots().FirstOrDefault(s => GodotObject.IsInstanceValid(s) && ReferenceEquals(s.Entry, a.Source.ShopEntry));
                return ((Control)slot?.Hitbox ?? slot, Side.Above);
            }
            case DecisionKind.Treasure when a.Verb == Verb.Skip:
                return (SkipRelic, Side.Above);
            case DecisionKind.Treasure when TreasureCapture.Screen is { } chest && GodotObject.IsInstanceValid(chest) && a.Source.Kind == RefKind.TreasureRelic:
                return (chest._holdersInUse?.FirstOrDefault(h => GodotObject.IsInstanceValid(h) && h.Index == a.Source.Index), Side.Above);
            case DecisionKind.Event when a.Source.Kind == RefKind.EventOption && NEventRoom.Instance?.Layout is { } layout && GodotObject.IsInstanceValid(layout):
                if (Talking)
                {
                    return (null, Side.Left); // he is still talking: the options wait below the edge of the text
                }
                return (layout.OptionButtons.FirstOrDefault(b => GodotObject.IsInstanceValid(b) && ReferenceEquals(b.Option, a.Source.EventOption)), Side.Left);
            case DecisionKind.Rest:
                return (RestButton(a) is { IsEnabled: true } button ? button : null, Side.Above); // a button that cannot be pressed (any more) has no star
            case DecisionKind.Map when a.Verb == Verb.Travel && a.Source.MapPoint is { } point && MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance is { } map && GodotObject.IsInstanceValid(map):
                return (map._mapPointDictionary != null && map._mapPointDictionary.TryGetValue(point.coord, out var n) ? n
                    : map._bossPointNode != null && map._bossPointNode.Point == point ? map._bossPointNode
                    : map._secondBossPointNode != null && map._secondBossPointNode.Point == point ? map._secondBossPointNode
                    : null, Side.Above);
            default:
                return (null, Side.Above);
        }
    }

    /// <summary>An ancient is still talking: his options cannot be chosen yet.</summary>
    private static bool Talking => NEventRoom.Instance?.Layout is MegaCrit.Sts2.Core.Nodes.Events.NAncientEventLayout { IsDialogueOnLastLine: false } layout && GodotObject.IsInstanceValid(layout);

    private static MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl RestButton(LegalAction a) => NRestSiteRoom.Instance is not { } rest || !GodotObject.IsInstanceValid(rest) ? null
        : a.Source.Kind == RefKind.RestOption ? rest.GetButtonForOption(a.Source.RestOption) : rest.ProceedButton;

    /// <summary>Of a star that is being worked out anew: grey and see-through, not to be taken for a golden one.</summary>
    private static readonly Color Dim = new Color(0.74f, 0.74f, 0.78f, 0.7f);

    /// <summary>A play in a fight: a card, a potion or the end of the turn, and the small stars on the cards that are played this turn as well. <paramref name="dim"/>: a teammate's card has
    /// changed the board and the new answer is not there yet; everything stays, in the pale colour.</summary>
    private static void PlaceFight(ref int used, bool dim)
    {
        if (Advisor.Ranking.Count == 0)
        {
            return;
        }
        Advisor.Ranked best = Advisor.Ranking[0];
        CardModel now = null;
        bool there = true;
        int from = used;
        if (best.A.Verb == Verb.EndTurn)
        {
            // While a teammate can still act the network's "end" means "nothing for you now": the small star, not the large one.
            bool wait = Advisor.Waiting(best);
            Place(ref used, NCombatRoom.Instance?.Ui?.EndTurnButton, wait ? "☆" : "★", dim ? Dim : wait ? Soft : Gold, Side.Above, wait ? Look.SmallStar : Look.Star);
        }
        else if (best.A.Verb == Verb.PlayCard && best.A.Source.Card is CardModel card)
        {
            now = card;
            bool wait = !dim && ReloadWatch.Wait;
            // The hollow star of "a teammate first" is a large one: the small ones beside it are the rest of the turn.
            there = PlaceCard(ref used, NPlayerHand.Instance?.GetCardHolder(card), wait ? "☆" : "★", dim ? Dim : wait ? Soft : Gold, Look.Star);
        }
        else if (best.A.Verb == Verb.UsePotion)
        {
            bool wait = !dim && ReloadWatch.Wait;
            Place(ref used, NodeOf(best.A).Node, wait ? "☆" : ReloadWatch.Strong && !dim ? T("★ 现在喝") : "★", dim ? Dim : wait ? Soft : Gold, Side.Below, Look.Star);
        }
        if (there && best.A.Target.Kind == RefKind.Creature && best.A.Target.Creature is Creature c)
        {
            PlaceCreature(ref used, c, T("▼ 目标"), dim ? Dim : Gold);
        }
        IsMain(from, used);
        if (!dim && Advisor.Second is { } second && second.A.Source.Card is CardModel other)
        {
            PlaceCard(ref used, NPlayerHand.Instance?.GetCardHolder(other), "◇", Soft, Look.SmallStar);
        }
        foreach (CardModel later in Advisor.TurnCards ?? (IEnumerable<CardModel>)Array.Empty<CardModel>())
        {
            if (!ReferenceEquals(later, now)) // a card that has left the hand has no holder there any more
            {
                PlaceCard(ref used, NPlayerHand.Instance?.GetCardHolder(later), "☆", dim ? Dim : Soft, Look.SmallStar);
            }
        }
    }

    /// <summary>Cards to choose inside a fight (hand, piles, one of three): a star on those to take, on the button when it is best to take none, or no more.</summary>
    private static void PlacePick(ref int used)
    {
        Color color = Picks.Stale ? Dim : Gold;
        foreach (CardModel c in Advisor.Ranking.Count > 0 ? Picks.Stars() : Picks.Kept)
        {
            if (!PlaceCard(ref used, HolderOf(c), "★", color, Look.Star) && !Picks.Has(c))
            {
                Unseen.Add(c);
            }
        }
        // With a card picked the check mark means "take these": then it has the star only when the network has been asked about exactly these and wants no more.
        if (Advisor.Ranking.Count > 0 && Advisor.Plan.Count == 0 && (Picks.Enough || !Picks.Any && Choices.Nothing(Advisor.Ranking[0])))
        {
            Place(ref used, TakeNone, "★", color, Side.Above, Look.Star);
        }
    }

    private static void PlaceMend(ref int used)
    {
        LegalAction a = Advisor.Ranking[0].A;
        if (Advisor.MendTargeting() && a.Aux >= 0 && RunManager.Instance?.State is { } rest && a.Aux < rest.Players.Count)
        {
            var who = NRestSiteRoom.Instance?.GetCharacterForPlayer(rest.Players[a.Aux]);
            if (who != null && GodotObject.IsInstanceValid(who))
            {
                Place(ref used, who.Hitbox, T("▼ 目标"), Gold, Side.Above);
            }
        }
    }

    /// <summary>
    /// A marker above a card: its holder's click area covers the whole card; the card nodes themselves are zero-size
    /// points at the card's centre (then the marker goes a card's half height above that point).
    /// </summary>
    private static bool PlaceCard(ref int used, NCardHolder holder, string text, Color color, Look look = Look.Number)
    {
        if (holder == null || !GodotObject.IsInstanceValid(holder))
        {
            return false;
        }
        if (!Seen(holder))
        {
            _expected |= Star(text);
            return holder is NGridCardHolder; // the window is still fading in: not a card that is scrolled out, so its name is not written at the edge
        }
        Control hit = holder.Hitbox;
        if (look is Look.Star or Look.Number && holder is NGridCardHolder && hit != null && GodotObject.IsInstanceValid(hit) && hit.Size.Y >= 20)
        {
            return PlaceCorner(ref used, holder, hit, text, color, look == Look.Star ? Look.CornerStar : Look.CornerNumber);
        }
        if (hit != null && GodotObject.IsInstanceValid(hit) && hit.Size.Y >= 20)
        {
            return Place(ref used, hit, text, color, Side.Above, look, seen: true);
        }
        Control centre = (Control)holder.CardNode ?? holder;
        if (!GodotObject.IsInstanceValid(centre) || !centre.IsVisibleInTree())
        {
            return false;
        }
        Transform2D t = centre.GetGlobalTransformWithCanvas();
        Vector2 c = t * Vector2.Zero;
        float half = 211f * t.Scale.Y; // half a card in the card scene's own units, scaled as drawn
        Label l = MarkWith(used++, text, color, look);
        l.Position = new Vector2(c.X - l.Size.X / 2, c.Y - half - l.Size.Y - 6);
        l.Visible = true;
        return true;
    }

    /// <summary>
    /// Cards in rows (a deck, a pile): above its card a star would lie on the card of the row before. So it stands on the card's top right corner
    /// (the cost is at the left one) and grows with it. Where an enlarged neighbour covers the corner, the star is covered too: not drawn.
    /// </summary>
    private static bool PlaceCorner(ref int used, NCardHolder holder, Control hit, string text, Color color, Look look)
    {
        if (!hit.IsVisibleInTree())
        {
            return false;
        }
        Rect2 card = Area(hit);
        Vector2 corner = new Vector2(card.End.X - 0.05f * card.Size.X, card.Position.Y + 0.035f * card.Size.Y), screen = _layer.GetViewport().GetVisibleRect().Size;
        if (corner.Y < 0.09f * screen.Y || corner.Y > 0.98f * screen.Y)
        {
            return false; // scrolled out
        }
        foreach (NCardHolder other in Holders.Values)
        {
            if (!ReferenceEquals(other, holder) && Pointed(other) && other.Hitbox is { } big && GodotObject.IsInstanceValid(big) && Area(big).Grow(8).HasPoint(corner))
            {
                _expected |= Star(text);
                return true;
            }
        }
        Label l = MarkWith(used++, text, color, look);
        l.Position = corner - (look == Look.CornerStar ? l.Size / 2 : new Vector2(0.8f * l.Size.X, 0.5f * l.Size.Y)); // a number: inside the card's edge
        l.Visible = true;
        return true;
    }

    private static Rect2 Area(Control c)
    {
        Transform2D t = c.GetGlobalTransformWithCanvas();
        Vector2 a = t * Vector2.Zero, b = t * c.Size;
        return new Rect2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
    }

    private static readonly Dictionary<CardModel, MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder> Holders =
        new Dictionary<CardModel, MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder>(ReferenceEqualityComparer.Instance);
    private static ulong _nextHolderScan, _lastHolderScan;

    private static Node _holdersOf; // the prompt's screen they were found in

    /// <summary>Every visible card holder of the open prompt by the card it shows. Looked for below the prompt's own screen only (at most every 0.3 s: it opens and
    /// moves), and not again until it is another prompt, or a card that is wanted has no holder, or a holder shows another card (a long deck uses its
    /// holders again when it is scrolled).</summary>
    private static void RefreshHolders()
    {
        ulong now = Time.GetTicksMsec();
        Node screen = Prompts.ScreenOf(Advisor.OpenPrompt);
        if (now < _nextHolderScan && (now < _lastHolderScan + 50 || ReferenceEquals(screen, _holdersOf) && AllTheSame()))
        {
            return;
        }
        (_lastHolderScan, _nextHolderScan) = (now, now + 300);
        if (screen != null && ReferenceEquals(screen, _holdersOf) && AllFound())
        {
            return;
        }
        _holdersOf = screen;
        Holders.Clear();
        _skip = null;
        _confirm = null;
        _close = null;
        if (screen == null || !GodotObject.IsInstanceValid(screen))
        {
            return;
        }
        var stack = new Stack<Node>();
        stack.Push(screen);
        int seen = 0;
        while (stack.Count > 0 && seen < 30000)
        {
            Node n = stack.Pop();
            seen++;
            if (n is CanvasItem ci && !ci.Visible)
            {
                continue;
            }
            if (n is NCardHolder h && h.CardNode is { } cn && GodotObject.IsInstanceValid(cn) && h.CardModel is CardModel m) // not the node's own card: with "view upgrades" that is an upgraded copy
            {
                Holders[m] = h; // the first one below the screen wins: the walk goes from the last to the first
            }
            if (n is MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChoiceSelectionSkipButton skip)
            {
                _skip = skip;
            }
            else if (n is MegaCrit.Sts2.Core.Nodes.CommonUi.NConfirmButton confirm && confirm.IsEnabled)
            {
                _confirm = confirm;
            }
            else if (n is MegaCrit.Sts2.Core.Nodes.CommonUi.NBackButton close && close.IsEnabled)
            {
                _close = close;
            }
            foreach (Node c in n.GetChildren())
            {
                stack.Push(c);
            }
        }
    }

    /// <summary>Does this holder still show this card? A grid gives its holders other cards while it is scrolled.</summary>
    private static bool Shows(NCardHolder holder, CardModel card) =>
        GodotObject.IsInstanceValid(holder) && holder.CardNode is { } node && GodotObject.IsInstanceValid(node) && ReferenceEquals(holder.CardModel, card);

    private static bool AllTheSame()
    {
        foreach (var (card, holder) in Holders)
        {
            if (!Shows(holder, card))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>A deck or a pile is on the screen: only there a starred card can be scrolled out.</summary>
    private static bool GridOpen()
    {
        foreach (NCardHolder h in Holders.Values)
        {
            if (h is NGridCardHolder && GodotObject.IsInstanceValid(h) && h.IsVisibleInTree())
            {
                return true;
            }
        }
        return false;
    }

    private static bool AllFound()
    {
        if (!AllTheSame())
        {
            return false;
        }
        foreach (Advisor.Ranked r in Advisor.Ranking)
        {
            if (r.A.Verb == Verb.SelectCard ? r.A.Source.Card is CardModel card && HolderOf(card) == null : Choices.Nothing(r) && TakeNone == null)
            {
                return false;
            }
        }
        return Advisor.Plan.TrueForAll(static c => HolderOf(c) != null) && Picks.Kept.TrueForAll(static c => HolderOf(c) != null);
    }

    /// <summary>The buttons of the open prompt for "take none": skip, else the check mark when it can be pressed.</summary>
    private static Control _skip;
    private static MegaCrit.Sts2.Core.Nodes.CommonUi.NConfirmButton _confirm;
    /// <summary>The arrow of a deck window that can be closed without a card.</summary>
    private static MegaCrit.Sts2.Core.Nodes.CommonUi.NBackButton _close;

    private static Control TakeNone => _skip != null && GodotObject.IsInstanceValid(_skip) ? _skip : _confirm != null && GodotObject.IsInstanceValid(_confirm) && _confirm.IsEnabled ? _confirm : null;

    private static MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder HolderOf(CardModel card) =>
        Holders.TryGetValue(card, out var h) && Shows(h, card) && h.IsVisibleInTree() ? h : null;

    /// <summary>A marker centred above (or below) a game control, in screen coordinates whatever layer the control is on.</summary>
    private static readonly HashSet<string> CreatureMarkNotes = new HashSet<string>();

    /// <summary>
    /// The target marker above a creature: above its intent icons when they show (they sit over its head), else above
    /// its hitbox, else at the game's own "top of hitbox" point; always kept on screen below the top bar (a tall
    /// monster's hitbox can reach the top edge, which put the marker off screen).
    /// </summary>
    private static bool PlaceCreature(ref int used, Creature c, string text, Color color)
    {
        NCreature n = NCombatRoom.Instance?.GetCreatureNode(c);
        if (n == null || !GodotObject.IsInstanceValid(n) || !n.IsVisibleInTree())
        {
            Note(c, "no visible creature node");
            return false;
        }
        Control anchor = null;
        string how = "";
        foreach (var (ctl, name) in new[] { (n.IntentContainer, "intents"), (n.Hitbox, "hitbox") })
        {
            if (ctl != null && GodotObject.IsInstanceValid(ctl) && ctl.IsVisibleInTree() && ctl.Size.X > 4 && ctl.Size.Y > 4)
            {
                anchor = ctl;
                how = name;
                break;
            }
        }
        float x, top;
        if (anchor != null)
        {
            Transform2D t = anchor.GetGlobalTransformWithCanvas();
            Vector2 a = t * Vector2.Zero, b = t * anchor.Size;
            x = (a.X + b.X) / 2;
            top = Math.Min(a.Y, b.Y);
        }
        else
        {
            Vector2 p = n.GetTopOfHitbox();
            Vector2 s = n.GetGlobalTransformWithCanvas() * (p - n.GlobalPosition);
            x = s.X;
            top = s.Y;
            how = "top of hitbox";
        }
        Label l = MarkWith(used++, text, color, Look.Number);
        Vector2 screen = _layer.GetViewport().GetVisibleRect().Size;
        float y = top - l.Size.Y - 6;
        float minY = screen.Y * 0.1f; // below the top bar
        if (y < minY)
        {
            y = minY;
            how += ", clamped";
        }
        l.Position = new Vector2(Math.Clamp(x - l.Size.X / 2, 4, screen.X - l.Size.X - 4), y);
        l.Visible = true;
        if (how != "intents")
        {
            Note(c, how);
        }
        return true;
    }

    private static void Note(Creature c, string how)
    {
        string who = c?.Monster?.Id.Entry ?? "a player", key = who + ":" + how; // no names of players in the log
        if (CreatureMarkNotes.Count < 100 && CreatureMarkNotes.Add(key))
        {
            MegaCrit.Sts2.Core.Logging.Log.Info($"[{Entry.Id}] target marker for {who}: {how}.", 1);
        }
    }

    /// <summary>The part of the screen in which the things of this choice can be seen: the map goes on behind the top bar and below the screen, a long list of rewards is scrolled in a frame.
    /// Null: nothing is scrolled.</summary>
    private static Rect2? Frame(Vector2 screen)
    {
        if (Advisor.Kind == DecisionKind.Map)
        {
            return new Rect2(0, 0.085f * screen.Y, screen.X, 0.915f * screen.Y);
        }
        return Advisor.Kind == DecisionKind.Reward && Windows.OpenRewards()?.Window is { CanScroll: true, _rewardContainerMask: { } mask } && GodotObject.IsInstanceValid(mask) ? Area(mask) : null;
    }

    /// <summary>The recommended thing is scrolled out: its star stands at that edge with an arrow, so that nobody waits for one.</summary>
    private static bool PlaceEdge(ref int used, Rect2 frame, float middle, bool above, Color color, Side side)
    {
        Label l = MarkWith(used++, above ? "★ ↑" : "★ ↓", color, Look.Star);
        float x = side == Side.Left ? frame.Position.X - l.Size.X - 8 : middle - l.Size.X / 2;
        l.Position = new Vector2(Math.Clamp(x, 4, Math.Max(4, _layer.GetViewport().GetVisibleRect().Size.X - l.Size.X - 4)), above ? frame.Position.Y + 4 : frame.End.Y - l.Size.Y - 8);
        l.Visible = true;
        return true;
    }

    /// <param name="seen">already looked at with the thing it is a part of: the time for fading in counts once</param>
    private static bool Place(ref int used, Control node, string text, Color color, Side side, Look look = Look.Number, bool seen = false)
    {
        if (text.Length == 0 || node == null || !GodotObject.IsInstanceValid(node) || !node.IsVisibleInTree())
        {
            return false;
        }
        if (!seen && !Seen(node))
        {
            _expected |= Star(text);
            return false;
        }
        Transform2D t = node.GetGlobalTransformWithCanvas();
        Vector2 a = t * Vector2.Zero;
        Vector2 b = t * node.Size;
        float left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X);
        float top = Math.Min(a.Y, b.Y), bottom = Math.Max(a.Y, b.Y);
        Vector2 screen = _layer.GetViewport().GetVisibleRect().Size;
        if (side != Side.Below && Star(text) && right >= 0 && left <= screen.X && (Advisor.Kind == DecisionKind.Map || side == Side.Left) && Frame(screen) is { } frame && (top + bottom) / 2 is var y && (y < frame.Position.Y || y > frame.End.Y))
        {
            return PlaceEdge(ref used, frame, (left + right) / 2, y < frame.Position.Y, color, side);
        }
        if (bottom < 0 || top > screen.Y || right < 0 || left > screen.X)
        {
            return false; // a button that has slid out of the screen, a card scrolled away
        }
        if (Advisor.Kind == DecisionKind.CardSelect && side == Side.Above && (top < 0.1f * screen.Y || top > 0.98f * screen.Y))
        {
            return false; // the upper edge of a card that is scrolled out at the top or the bottom
        }
        float middle = (left + right) / 2;
        if (side == Side.Above && Math.Abs(t.Rotation) > 0.005f)
        {
            // The cards of a full hand are tilted by up to 15 degrees: the middle of the upper edge is not above the middle of the card. Without this the star of the first card lay on the cost of the second.
            Vector2 edge = t * new Vector2(node.Size.X / 2, 0);
            (middle, top) = (edge.X, edge.Y);
        }
        float bar = Advisor.Kind == DecisionKind.Map ? 0.085f * screen.Y : float.NegativeInfinity; // the map goes on behind the top bar
        if ((top + bottom) / 2 < bar)
        {
            return false; // a warning on a place behind the top bar
        }
        Label l = MarkWith(used++, text, color, look);
        l.Position = side switch
        {
            Side.Left => new Vector2(Math.Max(4, left - l.Size.X - 8), (top + bottom - l.Size.Y) / 2),
            Side.Below when text is "★" or "☆" => new Vector2(middle - l.Size.X / 2, bottom - l.Size.Y / 2), // on the lower edge of the potion: further down it would lie on a relic and seem to mean that one
            Side.Below => new Vector2(middle - l.Size.X / 2, bottom + 2),
            _ => new Vector2(middle - l.Size.X / 2, Math.Max(bar, top - l.Size.Y - (look is Look.Number or Look.Warning ? 6 : 0))),
        };
        l.Visible = true;
        return true;
    }
}
