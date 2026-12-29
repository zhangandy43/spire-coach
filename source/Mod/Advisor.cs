using System.Diagnostics;
using System.Text.RegularExpressions;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;
using SpireHost;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// Every frame (SceneTree.ProcessFrame, no game patch): which decision the LOCAL player faces now (combat move, card
/// reward screen, bundles of cards, list of rewards, event page, rest site), whether it changed, and if so asks the policy to score it (advice frame:
/// nothing is recorded, nothing is applied). The answer becomes a ranked list for the panel and markers.
/// </summary>
internal static class Advisor
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static SceneTree _tree;
    private static bool _inputHooked;
    private static readonly Queue<Action> Clicks = new Queue<Action>(); // keys and buttons, carried out at the beginning of the next frame
    private static readonly HashSet<string> Logged = new HashSet<string>();

    private const long NoDecision = long.MinValue;
    private static long _sig = NoDecision;       // the decision the shown / pending answer is for
    private static long _nullSig = NoDecision;   // a decision that could not be built yet (the game is still busy)
    private static long _retryMs;
    private static Decision _pending;
    private static long _answered = NoDecision;  // the state the shown ranking was computed for
    private static int _pendingStep;
    private static long _sentMs;
    private static int _step = 1 << 30;

    internal static bool Off => Guard.Off;

    internal static long ToggledMs = -100000;

    /// <summary>The policy's ranking of the current decision (identical options merged), best first.</summary>
    internal static readonly List<Ranked> Ranking = new List<Ranked>();

    internal sealed class Ranked
    {
        internal string Text;
        /// <summary>Options with the same key are the same for the player (<see cref="KeyOf"/>).</summary>
        internal string Key;
        /// <summary>What tells two cards of one name apart in a list: the enchantment, the affliction or the cost; "" when no other card here has the name.</summary>
        internal string Apart = "";
        internal float P;
        internal LegalAction A;
        /// <summary>The probability that this card is still played this turn (NaN: not known).</summary>
        internal float Turn = float.NaN;
        /// <summary>A relic of the chest a teammate has already chosen.</summary>
        internal bool Taken;
        /// <summary>The player did not take this card when it was recommended for the same kind of choice before.</summary>
        internal bool Declined;
        /// <summary>A card that needs something this player's deck and relics never give ("stars"; see <see cref="Needs"/>): neither star nor number.</summary>
        internal string Lacks = "";
        /// <summary>One short word next to the star, only when the numbers say so ("赢家常拿").</summary>
        internal string Why = "";
        /// <summary>"得到诅咒：贪婪（不能删）": what an event option or a relic brings along.</summary>
        internal string Curse = "";
        /// <summary>The number on the screen ("推荐度") where it is not the probability itself: see <see cref="Soften"/>.</summary>
        internal float Seen = float.NaN;
        /// <summary>Card reward: points of win chance below the best option (0.01 = one); NaN: not known.</summary>
        internal float Points = float.NaN;
        internal float Number => float.IsNaN(Seen) ? P : Seen;
    }

    /// <summary>The shown card reward, upgrade or removal is in points of win chance (setting "按胜率").</summary>
    internal static bool ByPoints { get; private set; }

    /// <summary>The shown card reward is rated in the style of people who won (setting "抓牌建议：高手风格").</summary>
    internal static bool WinnersStyle { get; private set; }

    /// <summary>The shown upgrade of a card in the deck is rated in that style (setting "升级建议：高手风格").</summary>
    internal static bool UpgradeStyle { get; private set; }
    private static (int Row, float P) _networkTop;

    /// <summary>The cards of an upgrade that get a number: the star, then the best ones without those the player passed over before; three, and
    /// a fourth and fifth when they are at least half as good.</summary>
    internal static List<Ranked> UpgradeList() => Ranking.Where(static (r, i) => i == 0 || !r.Declined).Where(static (r, i) => i < 3 || (i < 5 && r.Number >= Ranking[0].Number / 2)).ToList();

    /// <summary>A card is to be removed and two or three are about as good: all of them, none of them starred alone (<see cref="Choices"/>).</summary>
    internal static readonly List<Ranked> Alike = new List<Ranked>();

    /// <summary>Event: the network's best option brings a curse for certain, so the best other one is recommended (setting "不推荐拿诅咒").</summary>
    internal static bool CurseMoved { get; private set; }

    /// <summary>The star is not on the network's first choice, because the player refused that before: no percentages on it.</summary>
    internal static bool StarMoved { get; private set; }

    /// <summary>From here on a card counts as played this turn (in games it had not been taught with 86 % of those really were).</summary>
    private const float TurnMin = 0.6f;

    /// <summary>The cards with a small star: what the network plays next in this turn, after the starred move, of equal cards at least as many as it expects to play; null: there is no turn plan.
    /// When the star follows a line of an earlier try, the card the network itself would have starred is one of them.</summary>
    internal static List<MegaCrit.Sts2.Core.Models.CardModel> TurnCards { get; private set; }

    /// <summary>Every hand card that is more likely than not still played this turn, copy by copy. Only for the two rules that change the order of close cards: they were measured with it.</summary>
    private static HashSet<MegaCrit.Sts2.Core.Models.CardModel> _planned;

    /// <summary>They cost no energy and give energy, stars or cards at once: a person plays them first (without
    /// TURBO, OVERCLOCK and THE_SUN: these put a Void, a Burn or two Soot into the piles, so it matters when they are played).</summary>
    private static readonly HashSet<string> FreeFirst = new HashSet<string>((
        "ALIGNMENT LUMINESCE PRODUCTION JOY OFFERING BLOODLETTING ADRENALINE BRIGHTEST_FLAME SUPERCRITICAL FUEL WISP THE_EMPEROR BIG_BANG ROYAL_GAMBLE " +
        "MASTER_OF_STRATEGY SOUL FINESSE FLASH_OF_STEEL THE_HIGH_PRIESTESS").Split(' '));

    internal static DecisionKind Kind = DecisionKind.Combat;

    // Counters for the periodic line in the log: how the advisor is doing.
    internal static int Sends, Answers, Nulls, Shown, ThrownAway;
    private static long _nextStatsMs = 20000;

    internal static void Hook()
    {
        _tree = Engine.GetMainLoop() as SceneTree;
        if (_tree == null)
        {
            throw new InvalidOperationException("no scene tree at the main menu");
        }
        _tree.ProcessFrame += Tick;
    }

    /// <summary>F12.</summary>
    private static void ToggleShow()
    {
        if (!Settings.Enabled)
        {
            return;
        }
        Settings.Show = !Settings.Show;
        Settings.Save();
        ToggledMs = Clock.ElapsedMilliseconds;
        Log.Info($"[{Entry.Id}] advice {(Settings.Show ? "shown" : "hidden")} (F12).", 1);
    }

    /// <summary>Opens / closes the detailed board (Shift+F12, the "详细" button).</summary>
    internal static void RequestBoard() => Clicks.Enqueue(static () =>
    {
        if (Settings.Enabled)
        {
            Board.Toggle();
        }
        else
        {
            SettingsPanel.Toggle(); // switched off: the only thing to open is the switch itself
        }
    });

    /// <summary>Opens / closes the settings panel (Ctrl+F12, the "提示" button).</summary>
    internal static void RequestSettings() => Clicks.Enqueue(SettingsPanel.Toggle);

    private static void OnInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F12, AltPressed: false } k)
        {
            Guard.Run("key", () =>
            {
                if (k.CtrlPressed)
                {
                    RequestSettings();
                }
                else if (k.ShiftPressed)
                {
                    RequestBoard();
                }
                else
                {
                    Clicks.Enqueue(ToggleShow);
                }
            });
        }
    }

    private static long _waitUntilMs;
    private static readonly Action FrameAction = Frame;

    private static void Tick()
    {
        long now = Clock.ElapsedMilliseconds;
        if (Guard.Off)
        {
            WhileOff();
            return;
        }
        if (now < _waitUntilMs)
        {
            return;
        }
        if (_failed && Ranking.Count > 0)
        {
            _failed = false; // emptied at the error: an answer has come since then, so nothing was lost, and its star stays
        }
        if (_failed && now >= _nextFreshStartMs)
        {
            // What was on its way when the error came may be lost: the open decision is asked anew at once, not when the watchdog notices. Once in a second is enough.
            _failed = false;
            _nextFreshStartMs = now + 1000;
            Each(Clear, AskAgain);
            Log.Info($"[{Entry.Id}] after an error in a frame: the old marks are gone, the open decision is asked anew.", 1);
        }
        if (!Guard.Run("frame", FrameAction))
        {
            _failed = true;
            Ranking.Clear();
            Each(Hud.Hide); // this frame drew nothing: what the last one drew may be wrong by now
            _waitUntilMs = now + 250; // an error while a room is being built is over a moment later: the twenty tries of the guard last five seconds
        }
    }

    private static bool _failed;
    private static long _nextFreshStartMs;

    /// <summary>Too many errors: everything of ours goes, until the next run or for good.</summary>
    private static void WhileOff()
    {
        try
        {
            if (!_resting)
            {
                Rest();
            }
            // Also when the player had switched the mod off before: then the settings panel can be open, and nobody would answer its buttons any more.
            SettingsPanel.Open = Board.Open = false;
            Each(Hud.Hide, Board.Hide, SettingsPanel.Hide, TopBarButton.Hide);
            MenuLine.Refresh();
            if (Guard.ForGood)
            {
                _tree.ProcessFrame -= Tick;
            }
            Guard.NextRun(RunManager.Instance?.State);
        }
        catch (Exception e)
        {
            Once("off", e.Message);
        }
    }

    private static bool _resting;

    /// <summary>Switched off, by the player or by errors: the mod listens to nothing and notes nothing until it goes on.</summary>
    private static void Rest()
    {
        _resting = true;
        PromptOpen = Unknown = false;
        _cannotSinceMs = -1;
        Each(Clear, Picks.Reset, Between.Stop, Journal.Stop, ReloadWatch.Stop, Obs.Unfollow);
    }

    private static void Each(params Action[] all)
    {
        foreach (Action one in all)
        {
            try
            {
                one();
            }
            catch (Exception e)
            {
                Log.Warn($"[{Entry.Id}] {e.Message}", 1);
            }
        }
    }

    private static void Frame()
    {
        long now = Clock.ElapsedMilliseconds;
        if (!_inputHooked && _tree.Root != null)
        {
            _inputHooked = true;
            _tree.Root.WindowInput += OnInput; // key events: a short tap is never missed between two frames
        }
        while (Clicks.TryDequeue(out Action click))
        {
            click();
        }
        RunManager rm = RunManager.Instance;
        RunState run = rm?.State;
        Player me = Me(run);
        if (Settings.Enabled)
        {
            Journal.Tick(rm, me); // before anything changes: what was on the screen when the player acted
        }
        SettingsPanel.Update(now);
        TopBarButton.Refresh();
        MenuLine.Refresh();
        if (!Settings.Enabled)
        {
            // Switched off in the settings panel: nothing computed, nothing drawn, nothing written down.
            if (!_resting)
            {
                Rest();
            }
            Hud.Hide();
            Board.Open = false;
            Board.Hide();
            return;
        }
        _resting = false;
        Entry.Load(); // it was switched off at the main menu
        if (Obs.LoadStep())
        {
            Clear();
            Hud.Update(now); // says that it is loading
            Board.Update(now);
            return;
        }
        Between.Tick();
        Refused.Tick();
        Obs.Follow(run);
        Team.Refresh(now);
        ReloadWatch.Tick(rm, run, me);
        ReadAnswers(now);
        Decide(now);
        Hud.Update(now);
        Journal.Drawn(Hud.MarksShown > 0 && !Board.Open, Outdated || Picks.Stale || Old);
        if (me != null)
        {
            PassedPotions.Tick(rm, me, Settings.Show && !Outdated && !Old);
        }
        Journal.Games(rm, run, me);
        Board.Update(now);
        if (now >= _nextStatsMs)
        {
            _nextStatsMs = now + 30000;
            Log.Info($"[{Entry.Id}] stats: network {(Brain.Connected ? Brain.Network : "not ready")}, sent {Sends}, answered {Answers}, not ready {Nulls}, thrown away {ThrownAway}, " +
                     $"shown {Shown}, last {Kind}, ranking {Ranking.Count}, " +
                     $"combat not ready: {(Obs.LastNotReady.Length > 0 ? Obs.LastNotReady : "-")}; between actions: {Between.Stats()}; stronger attack first {OrderChanged}, free card first {FreeMoved}; {DrawKnowledge.Stats()}; {Journal.Numbers()}.", 1);
        }
    }

    private static void Once(string key, string message)
    {
        if (Logged.Count < 200 && Logged.Add(key))
        {
            Log.Warn($"[{Entry.Id}] {message}", 1);
        }
    }

    private static void ReadAnswers(long now)
    {
        while (Brain.TryReadAnswer(out int step, out _, out List<(int Row, float P)> top, out float win))
        {
            if (_pending == null || step != _pendingStep)
            {
                Late(step, top, Brain.Plan); // an answer for a decision that is gone
                continue;
            }
            if (Kind == DecisionKind.Combat && Between.OwnBusy(RunManager.Instance, Me(RunManager.Instance?.State), null))
            {
                // The player was faster: a card of theirs is on its way, this answer is for the board before it and is never drawn.
                Late(step, top, Brain.Plan);
                _pending = null;
                _sig = NoDecision;
                continue;
            }
            if (top.Count == 0)
            {
                // It could not be answered (the panel says so). Not asked again while nothing changes: it would fail again.
                _pending = null;
                Ranking.Clear();
                continue;
            }
            WinRate.Observe(win, Kind);
            Decision d = _pending;
            if (Kind == DecisionKind.CardSelect)
            {
                top = Together(d, top); // from here on one row for all cards that are the same: the list, the star and the reload hints go by the same numbers
            }
            UpgradeStyle = Kind == DecisionKind.CardSelect && (!Settings.DeckByPoints || Brain.Points == null) && _selFrame?.Prompt is { Kind: CardSelectKind.DeckUpgrade, ExpectMax: 1 } && Brain.Winners is { Count: > 1 };
            if (UpgradeStyle && _selSteps == 0)
            {
                _networkTop = top.OrderByDescending(static t => t.P).First(); // for the log
                top = Together(d, Brain.Winners.Select(static w => (w.Row, w.P)).ToList());
            }
            _pending = null;
            _answered = _sig;
            _answeredBoard = _pendingBoard;
            _staleSinceMs = -1;
            Answers++;
            if (Kind == DecisionKind.CardSelect && Choices.OfFight)
            {
                ReloadWatch.Select(RunManager.Instance?.State, Me(RunManager.Instance?.State), d, top, Picks.Asked.Count + _selSteps, _selFrame?.Prompt?.ExpectMax == 1);
            }
            if (Kind == DecisionKind.CardSelect && _selSteps > 0)
            {
                ContinueSelect(d, top, now); // a later pick of a multi-card prompt: the shown ranking stays the first one
                PlanGrew();
                continue;
            }
            (List<(int Row, float P)> rows, float[] plan, var winners, int noCurse) = (top, Brain.Plan, Brain.Winners, Brain.NoCurseRow);
            _again = () => Show(d, rows, plan, winners, noCurse);
            _again();
            if (Kind == DecisionKind.CardSelect)
            {
                ContinueSelect(d, top, now);
                if (Ranking.Count > 0 && RunManager.Instance?.State is { } run)
                {
                    LogAdvice(run, d);
                    PlanGrew();
                }
            }
            if (Ranking.Count > 0)
            {
                Shown++;
            }
        }
        if (Kind == DecisionKind.Combat && Fresh && PassedPotions.Shown.Count > 0 && Dying)
        {
            _again?.Invoke(); // the numbers of this turn came after the answer: a potion may have the star back when it is a matter of life and death
        }
        if (_pending != null && now - _sentMs > 6000)
        {
            _pending = null; // no answer: ask again
            _sig = NoDecision;
        }
    }

    /// <summary>One more card of a prompt for several is known, or there is no more to come: then the pale stars of the answer before are over, and the log hears of the whole plan.</summary>
    private static void PlanGrew()
    {
        if (Picks.Asked.Count == 0)
        {
            Journal.Selection(PlanKeys()); // what he should have taken from the start; after a pick of his own it is no longer the plan he is measured by
        }
        if (_pending == null && _asking == null)
        {
            Picks.Fading.Clear();
        }
    }

    /// <summary>Shows the last answer once more.</summary>
    private static Action _again;

    /// <summary>The last questions sent, for the log line of an answer that came too late.</summary>
    private static readonly Dictionary<int, (Decision D, DecisionKind Kind)> Asked = new Dictionary<int, (Decision, DecisionKind)>();

    private static void NoteQuestion(int step, Decision d, DecisionKind kind)
    {
        foreach (int old in Asked.Keys.Where(k => k <= step - 8).ToList()) // the later picks of a prompt use up numbers that are not noted here
        {
            Asked.Remove(old);
        }
        Asked[step] = (d, kind);
        Journal.Asked(step);
    }

    private static void Late(int step, List<(int Row, float P)> top, float[] plan)
    {
        if (!Asked.Remove(step, out var q) || RunManager.Instance?.State is not { } run)
        {
            return;
        }
        var rows = new List<(string Key, float P)>();
        var turn = new List<string>();
        for (int i = 0; i < top.Count; i++)
        {
            if (top[i].Row >= 0 && top[i].Row < q.D.Actions.Count)
            {
                LegalAction a = q.D.Actions[top[i].Row];
                rows.Add((ActionKey(run, a), top[i].P));
                if (plan != null && i < plan.Length && plan[i] >= TurnMin && a.Verb == Verb.PlayCard)
                {
                    turn.Add("PLAY:" + a.Source.Card?.Id);
                }
            }
        }
        Journal.Late(step, q.Kind, rows, turn);
    }

    internal static void Clear()
    {
        _betweenFrame = null;
        Outdated = Dimmed = Old = false;
        Second = null;
        TurnCards = null;
        Watchdog.Stop();
        _asking = null;
        _again = null;
        Ranking.Clear();
        Plan.Clear();
        Alike.Clear();
        Choices.Reset();
        _sig = NoDecision;
        _pending = null;
    }

    internal static SelectionPrompt OpenPrompt => Kind == DecisionKind.CardSelect ? _selFrame?.Prompt : null;

    /// <summary>What the open selection prompt asks for; null without one.</summary>
    internal static CardSelectKind? Prompt => Kind == DecisionKind.CardSelect ? _selFrame?.Prompt.Kind : null;

    /// <summary>The cards the model would take on the open selection prompt, in its pick order.</summary>
    internal static readonly List<MegaCrit.Sts2.Core.Models.CardModel> Plan = new List<MegaCrit.Sts2.Core.Models.CardModel>();

    /// <summary>The first of the equal cards, the one the ranking names, for every other copy in <see cref="Plan"/>.</summary>
    private static readonly Dictionary<MegaCrit.Sts2.Core.Models.CardModel, MegaCrit.Sts2.Core.Models.CardModel> Options =
        new Dictionary<MegaCrit.Sts2.Core.Models.CardModel, MegaCrit.Sts2.Core.Models.CardModel>(ReferenceEqualityComparer.Instance);

    internal static MegaCrit.Sts2.Core.Models.CardModel OptionOf(MegaCrit.Sts2.Core.Models.CardModel copy) => Options.GetValueOrDefault(copy, copy);

    /// <summary>The open prompt can take more than one card: exactly the cards of the plan get a star, also while its later cards are still being worked out.</summary>
    internal static bool Several => OpenPrompt is { ExpectMax: > 1 };

    private static SpireHost.Driver.Combat.CardSelectFrame _selFrame;
    private static int _selSteps;

    /// <summary>
    /// A prompt can take several cards: the model picks one at a time (as in training). Its best pick is recorded in the
    /// advisor's own copy of the frame and the next pick is asked, until it confirms / skips or no card is left to take.
    /// </summary>
    private static void ContinueSelect(Decision d, List<(int Row, float P)> top, long now)
    {
        _selSteps++;
        Choices.Reset();
        if (_selFrame == null || top.Count == 0 || _selSteps > 12)
        {
            return;
        }
        if (_selSteps == 1 && ByPoints)
        {
            // In the order of the shown ranking, which is that of the points; equal ones stay in the network's order.
            top = Ranking.Where(static r => r.A.Verb == Verb.SelectCard)
                .Select((r, i) => (d.Actions.FindIndex(a => a.Verb == Verb.SelectCard && ReferenceEquals(a.Source.Object, r.A.Source.Object)), (float)-i)).ToList();
        }
        int best = top.OrderByDescending(t => t.P).First().Row; // equal cards are one row already (Together), so this is the first line of the list
        RunState now0 = RunManager.Instance?.State;
        if (_selSteps == 1 && Refused.Applies(now0, _selFrame.Prompt))
        {
            // The star goes to the best card the player has not refused for this kind of choice before.
            CardModelOf(d, best, out var model);
            foreach ((int row, float _) in top.OrderByDescending(t => t.P))
            {
                if (model == null || !Refused.Is(_selFrame.Prompt, model))
                {
                    break; // the model's choice was never refused (or it is no card at all)
                }
                if (CardModelOf(d, row, out var other) && !Refused.Is(_selFrame.Prompt, other))
                {
                    best = row;
                    break;
                }
            }
            if (CardModelOf(d, best, out var starred))
            {
                int at = Ranking.FindIndex(r => ReferenceEquals(r.A.Source.Card, starred));
                if (at > 0)
                {
                    Ranked r = Ranking[at]; // the list on the right names the same card first
                    Ranking.RemoveAt(at);
                    Ranking.Insert(0, r);
                    StarMoved = true;
                    foreach (Ranked x in Ranking)
                    {
                        x.Declined = x.A.Verb == Verb.SelectCard && Refused.Is(_selFrame.Prompt, x.A.Source.Card);
                    }
                    Log.Info($"[{Entry.Id}] star on {starred.Id}: {string.Join(", ", Ranking.Skip(1).Where(x => x.A.Verb == Verb.SelectCard && Refused.Is(_selFrame.Prompt, x.A.Source.Card)).Select(x => x.A.Source.Card.Id.ToString()))} refused before.", 1);
                }
            }
        }
        if (_selSteps == 1)
        {
            if ((UpgradeStyle || ByPoints) && Refused.Applies(now0, _selFrame.Prompt))
            {
                foreach (Ranked x in Ranking)
                {
                    x.Declined = x.A.Source.Card is { } c0 && Refused.Is(_selFrame.Prompt, c0);
                }
            }
            Alike.Clear();
            if (ByPoints)
            {
                Choices.LevelRemoval();
            }
            if (_selFrame.Prompt.ExpectMax == 1 && Choices.Numbered)
            {
                Alike.AddRange(Choices.Starred());
                Choices.Reset(); // asked again below, once the plan is known
                if (Alike.Count < 2)
                {
                    Alike.Clear();
                }
                else
                {
                    Log.Info($"[{Entry.Id}] about equal: {string.Join(", ", Alike.Select(r => $"{r.A.Source.Card.Id.Entry} {(ByPoints ? r.Points * 100 : r.P):0.00}"))}.", 1);
                }
            }
            if (Refused.Applies(now0, _selFrame.Prompt) && CardModelOf(d, best, out var shown))
            {
                Refused.Advised(now0, _selFrame.Prompt, shown, Alike.Select(static r => r.A.Source.Card.Id.ToString()));
            }
        }
        if (best < 0 || best >= d.Actions.Count)
        {
            return;
        }
        LegalAction a = d.Actions[best];
        if (a.Verb != Verb.SelectCard)
        {
            return;
        }
        bool more = _selFrame.Prompt.ExpectMax > 1;
        MegaCrit.Sts2.Core.Models.CardModel copy = more ? Obs.SelectPick(_selFrame, a, Picks.Asked.Concat(Plan).ToList()) : null;
        if (a.Source.Card is MegaCrit.Sts2.Core.Models.CardModel c)
        {
            copy ??= c;
            Plan.Add(copy); // two equal cards are two stars: the second pick is another copy
            if (Picks.Same(Picks.Fading, copy) is { } old)
            {
                Picks.Fading.RemoveAll(x => ReferenceEquals(x, old)); // gold again
            }
            if (!ReferenceEquals(copy, c))
            {
                Options[copy] = c;
            }
        }
        if (!more)
        {
            return;
        }
        RunState run = RunManager.Instance?.State;
        if (run == null)
        {
            return;
        }
        Decision next = Obs.SelectStep(run, _selFrame);
        if (next == null || !next.Actions.Any(x => x.Verb == Verb.SelectCard))
        {
            return;
        }
        Ask(next, DecisionKind.CardSelect, _sig, now, first: false);
    }

    /// <summary>A question that is being put into numbers, a few milliseconds of every frame, so that no frame gets long.</summary>
    private sealed class Asking
    {
        internal Decision D;
        internal int Step;
        internal long Sig;
        internal bool Begun;

        /// <summary>Not a later pick of a prompt: noted for the log.</summary>
        internal bool First;

        /// <summary>Asked while other players' cards were being carried out: the bytes are kept and compared later (<see cref="CheckBetween"/>).</summary>
        internal bool InBetween;

        /// <summary>Only built to be compared with these bytes; it is not sent.</summary>
        internal byte[] Against;
    }

    private static Asking _asking;

    /// <summary>The main question is being put into numbers: the numbers of the team panel wait.</summary>
    internal static bool Busy => _asking != null;

    /// <summary>Begins a question; it takes the place of an older one, whose answer is then ignored by its number.</summary>
    private static void Ask(Decision d, DecisionKind kind, long sig, long now, bool first = true, bool between = false)
    {
        _asking = new Asking { D = d, Step = ++_step, Sig = sig, First = first, InBetween = between };
        if (Kind != kind)
        {
            Ranking.Clear(); // another kind of question: the old answer does not stay up until the new one is there
        }
        (Kind, _pending, _pendingStep, _sentMs, _sig) = (kind, d, _step, now, sig);
        _pendingBoard = kind == DecisionKind.Combat && RunManager.Instance?.State is { } run && Me(run) is { } me ? BoardSignature(run, me) : 0;
        GoOn(sig, now); // most questions are done in this first piece
    }

    /// <summary>The next piece of the question, and at its end the question itself. <paramref name="sig"/>: the state of this moment; when it is another one the half question is thrown away.</summary>
    private static void GoOn(long sig, long now)
    {
        if (_asking is not { } q)
        {
            return;
        }
        try
        {
            if (!q.Begun)
            {
                q.Begun = true;
                Obs.Begin(q.D, q.Step, q.Sig);
            }
            switch (Obs.Tick(sig))
            {
                case Obs.State.Working:
                    return;
                case Obs.State.ThrownAway:
                    ThrownAway++;
                    _asking = null;
                    Again();
                    return;
            }
            byte[] bytes = Obs.Bytes;
            _asking = null;
            if (q.Against != null)
            {
                Compare(q.Against, bytes);
                return;
            }
            if (!Brain.SendAdvice(bytes))
            {
                Again();
                (_lastWhy, _nullSig, _retryMs) = ("the network did not take the question", sig, now + 250);
                return;
            }
            _lastWhy = "";
            _cannotSinceMs = -1;
            Sends++;
            _sentMs = now;
            if (q.First)
            {
                NoteQuestion(q.Step, q.D, Kind);
            }
            if (q.InBetween)
            {
                (_betweenFrame, _betweenSig) = (bytes, q.Sig);
            }
        }
        catch (Exception e)
        {
            Once("encode:" + Kind + e.Message, $"{Kind} decision could not be encoded: {e}");
            Cannot(now);
            _asking = null;
            Again();
            Ranking.Clear();
            (_lastWhy, _nullSig, _retryMs) = ("encoding failed: " + e.Message, sig, now + 2000);
        }
    }

    private static long _cannotSinceMs = -1;

    private static void Cannot(long now) => _cannotSinceMs = _cannotSinceMs < 0 ? now : _cannotSinceMs;

    /// <summary>The question for the open decision cannot be built (another mod has changed the game, there are more players than the network knows): the player is told, until a question goes
    /// out again or the decision is over. Not for a single failed try, whose successor a few pictures later goes well.</summary>
    internal static bool CannotAsk => _cannotSinceMs >= 0 && Clock.ElapsedMilliseconds - _cannotSinceMs > 400;

    /// <summary>The question that was on its way is not: the decision is asked anew.</summary>
    private static void Again()
    {
        _pending = null;
        _sig = NoDecision;
    }

    private static bool CardModelOf(Decision d, int row, out MegaCrit.Sts2.Core.Models.CardModel card)
    {
        card = row >= 0 && row < d.Actions.Count && d.Actions[row].Verb == Verb.SelectCard ? d.Actions[row].Source.Card as MegaCrit.Sts2.Core.Models.CardModel : null;
        return card != null;
    }

    private static void Decide(long now)
    {
        RunManager rm = RunManager.Instance;
        RunState run = rm?.State;
        PromptOpen = Unknown = false;
        if (run == null || !Settings.Show || !Brain.Connected || run.Players.Count == 0)
        {
            _cannotSinceMs = -1;
            Clear();
            return;
        }
        Player me = Me(run);
        int seat = me == null ? -1 : IndexOf(run, me);
        if (seat < 0)
        {
            _cannotSinceMs = -1;
            Clear();
            return;
        }
        long sig = _current = Current(rm, run, me, seat, out Func<Decision> build, out DecisionKind kind);
        GoOn(sig, now);
        // Other players' actions are being carried out: the advice from the last pause between two of them stays.
        Held = kind == DecisionKind.Combat && sig != NoDecision && !Between.Off && Between.QueueBusy(CombatManager.Instance, rm);
        bool keep = Held && Kind == DecisionKind.Combat && StillGood(rm, me);
        Outdated = kind == DecisionKind.Combat && Kind == DecisionKind.Combat && sig != NoDecision && Ranking.Count > 0 && IsOutdated(run, me, sig, now);
        Dimmed = Outdated && (Held ? keep : StillGood(rm, me));
        bool have = sig != NoDecision && Wanted(kind);
        bool shown = have && Ranking.Count > 0 && !Outdated && (keep || (sig == _sig && _pending == null));
        Watchdog.Tick(have && !shown && _pending == null, kind, run, me, now);
        if (!have)
        {
            _cannotSinceMs = -1;
            Clear(); // nothing to decide, or switched off in the settings panel: then the network is not even asked
            return;
        }
        if (kind == DecisionKind.CardSelect && Kind == DecisionKind.CardSelect && _pending != null && sig != _sig)
        {
            _asking = null; // he has picked another card, or the cards have changed: the answer on its way is for the state before, nobody waits for it
            Again();
        }
        if (kind == DecisionKind.CardSelect && sig != _answered)
        {
            Ranking.Clear(); // the stars of the answer before stay pale while the new one is on its way (Picks.Fading)
        }
        Old = kind is not (DecisionKind.Combat or DecisionKind.CardSelect) && Kind == kind && Ranking.Count > 0 && sig != _answered;
        if (Old && !StillThere(Ranking[0].A))
        {
            Ranking.Clear(); // the answer to an earlier page, shop or step of the map: what its star stood on is gone
            Old = false;
        }
        if (Held)
        {
            if (!keep)
            {
                Ranking.Clear(); // this player's own card is on its way, the turn is over, or the advised card / target is gone
                if (_pending == null)
                {
                    _sig = NoDecision; // asked again even if the state comes back to the same (a cancelled card)
                }
            }
            if (sig != _sig && !(sig == _nullSig && now < _retryMs) && Between.AtRest(CombatManager.Instance, rm))
            {
                // A teammate's card waits for the teammate to choose cards, for as long as that takes. The game reports no
                // finished action then, so AskBetween was never called and the marker stayed where it was.
                AskBetween(null);
                if (sig != _sig)
                {
                    _nullSig = sig;
                    _retryMs = now + 100;
                }
                else
                {
                    Between.AskedAtRest++;
                }
            }
            return; // the next question is asked by AskBetween, or below once the queue is empty
        }
        if (_betweenFrame != null && _pending == null && _asking == null)
        {
            CheckBetween(rm, seat, sig, now);
        }
        if (sig == _sig || _pending != null || (sig == _nullSig && now < _retryMs))
        {
            if (kind != Kind)
            {
                Ranking.Clear();
            }
            else if (kind == DecisionKind.Combat && sig != _sig && !StillGood(rm, me))
            {
                Ranking.Clear(); // waiting for an answer or for the next try: only a star that can still be followed stays
                if (_pending == null)
                {
                    _sig = NoDecision; // asked again even if the state comes back to the one of the last question
                }
            }
            return;
        }
        Decision d;
        long tryFrom = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            _lastWhy = NoMove;
            d = build();
            if (d == null)
            {
                _cannotSinceMs = -1; // not this player's move: that is no error
            }
        }
        catch (Exception e)
        {
            Once("build:" + kind + e.Message, $"{kind} decision could not be built: {e}");
            Cannot(now);
            _lastWhy = "building failed: " + e.Message;
            d = null;
        }
        if (d == null)
        {
            Nulls++;
            Ranking.Clear(); // not this player's move (yet): retried shortly while the state is the same
            _sig = NoDecision; // and asked again when the state goes back to the one of the last question (an "end turn" that was taken back)
            _nullSig = sig;
            // At most a twentieth of the time goes into tries that come to nothing: one of 0.2 ms again after 60 ms, one of 10 ms after 200.
            _retryMs = now + Math.Max(kind == DecisionKind.Combat ? 60 : 250, (long)(20 * System.Diagnostics.Stopwatch.GetElapsedTime(tryFrom).TotalMilliseconds));
            return;
        }
        if (Itself(d) is var row and >= 0)
        {
            Settle(d, kind, sig, row);
            return;
        }
        Ask(d, kind, sig, now);
    }

    /// <summary>While the network was taught some steps were done without asking it, and it does not know them: gold is taken first (not while a relic on the same list
    /// changes what gold gives), and so is the only thing that can be done. Such a step has its star at once. -1: a question for the network.</summary>
    private static int Itself(Decision d)
    {
        if (d.Kind is not (DecisionKind.Reward or DecisionKind.Treasure))
        {
            return -1;
        }
        return d.Actions.Count == 1 ? 0 : d.Actions.Exists(static a => a.Source.Object is MegaCrit.Sts2.Core.Rewards.RelicReward { Relic: { } relic } && ForGold(relic.GetType())) ? -1
            : d.Actions.FindIndex(static a => (a.Flags & ActionFlags.AutoGold) != 0);
    }

    /// <summary>This relic changes how much gold one gets, or does something whenever one gets gold.</summary>
    private static bool ForGold(Type relic) => new[] { nameof(AbstractModel.ModifyGoldGained), nameof(AbstractModel.AfterGoldGained) }
        .Any(name => relic.GetMethod(name)?.DeclaringType is { } where && where != typeof(AbstractModel) && where != typeof(RelicModel));

    /// <summary>The answer to a step the network is not asked about: shown like one of its own.</summary>
    private static void Settle(Decision d, DecisionKind kind, long sig, int row)
    {
        _asking = null;
        _pending = null;
        (Kind, _sig, _answered, _staleSinceMs, _cannotSinceMs, _lastWhy) = (kind, sig, sig, -1, -1, "");
        _again = () => Show(d, new List<(int Row, float P)> { (row, 1f) }, null, null, -1);
        _again();
        Shown += Ranking.Count > 0 ? 1 : 0;
    }

    private static long _current = NoDecision; // the decision of this frame

    /// <summary>The shown advice is the network's answer to exactly the decision of this frame.</summary>
    internal static bool Fresh => _pending == null && _current != NoDecision && _current == _answered && !Outdated;

    private static bool _deckPrompt;

    /// <summary>The open prompt takes exactly one card of the deck, to upgrade or to remove it.</summary>
    private static bool OneOfTheDeck => Kind == DecisionKind.CardSelect && _selFrame?.Prompt is { Kind: CardSelectKind.DeckUpgrade or CardSelectKind.DeckRemoval, ExpectMax: 1 };

    /// <summary>Switched on in the settings panel? Upgrades of the deck have a switch of their own, apart from the other card prompts.</summary>
    private static bool Wanted(DecisionKind k) => k == DecisionKind.CardSelect && _deckPrompt ? Settings.On("deck") : Settings.KindOn(k);

    /// <summary>The queue is busy with other players' actions (the shown advice is from the last pause between two).</summary>
    internal static bool Held { get; private set; }

    /// <summary>The shown combat advice was worked out for another board: its markers and its text are not drawn until the new answer is there.</summary>
    internal static bool Outdated { get; private set; }

    /// <summary>Outside fights: a vote, a potion or another page has made a new question of it, the star on the screen is the answer to the one before. It is pale.</summary>
    internal static bool Old { get; private set; }

    /// <summary>Outside fights: can what the old star stands on still be chosen?</summary>
    internal static bool StillThere(LegalAction a)
    {
        RunManager rm = RunManager.Instance;
        RunState run = rm.State;
        Player me = Me(run);
        switch (a.Verb)
        {
            case Verb.UsePotion:
            case Verb.DiscardPotion:
                return me.GetPotionAtSlotIndex(a.Source.Index) != null;
            case Verb.Travel:
                return Travelable(run).Exists(p => ReferenceEquals(p, a.Source.Object));
            case Verb.PickOfferCard:
                return CardRewardCapture.Screen is { } screen && GodotObject.IsInstanceValid(screen) && screen._options?.Any(o => ReferenceEquals(o.Card, a.Source.Object)) == true;
        }
        return a.Source.Kind switch
        {
            RefKind.EventOption => rm.EventSynchronizer?.GetEventForPlayer(me)?.CurrentOptions.Any(o => ReferenceEquals(o, a.Source.Object) && !o.IsLocked
                && o.WillKillPlayer?.Invoke(me) != true) == true,
            RefKind.RestOption => rm.RestSiteSynchronizer?.GetOptionsForPlayer(me)?.Any(o => ReferenceEquals(o, a.Source.Object) && o.IsEnabled) == true,
            RefKind.ShopEntry => a.Source.ShopEntry is { IsStocked: true, EnoughGold: true } && (me.HasOpenPotionSlots || a.Source.ShopEntry is not MegaCrit.Sts2.Core.Entities.Merchant.MerchantPotionEntry),
            RefKind.TreasureRelic => rm.TreasureRoomRelicSynchronizer?.CurrentRelics?.Any(r => ReferenceEquals(r, a.Source.Object)) == true,
            RefKind.Bundle => Windows.OpenBundles()?.All.Any(b => ReferenceEquals(b, a.Source.Object)) == true,
            RefKind.Reward => a.Source.Object is MegaCrit.Sts2.Core.Rewards.Reward { SuccessfullySelected: false } reward && Windows.OpenRewards()?.Set.Rewards.Contains(reward) == true
                && (reward is not MegaCrit.Sts2.Core.Rewards.PotionReward || me.HasOpenPotionSlots),
            _ => true, // leave, skip: these buttons stay
        };
    }

    /// <summary>Outdated, but the starred card is still in the hand and its target alive: the star stays, clearly dimmed, until the new answer is
    /// there (while a teammate's card is carried out it returns to the same card in about 95 % of the cases).</summary>
    internal static bool Dimmed { get; private set; }

    private const string NoMove = "no decision could be built";
    private static string _lastWhy = "";

    /// <summary>An event page with one option, a shop where nothing can be bought, a vote that is cast: nothing to advise, and nothing wrong.</summary>
    internal static bool NothingToAsk(DecisionKind kind) => _lastWhy == NoMove && kind is not (DecisionKind.Combat or DecisionKind.CardReward or DecisionKind.CardSelect or DecisionKind.Bundle);

    /// <summary>Why the last attempt to ask came to nothing.</summary>
    internal static string WhySilent(DecisionKind kind) => _lastWhy.Length == 0 ? "no attempt was made" : _lastWhy + (kind == DecisionKind.Combat && Obs.LastNotReady.Length > 0 ? $" ({Obs.LastNotReady})" : "");

    /// <summary>The watchdog: forget what was asked, so that the open decision is asked again.</summary>
    internal static void AskAgain()
    {
        _sig = _nullSig = NoDecision;
        _betweenFrame = null;
        _asking = null;
        _pending = null;
        _selFrame = null;
        _selSteps = 0;
    }

    private static long _pendingBoard, _answeredBoard, _staleSinceMs = -1;

    /// <summary>At once when an enemy or this player has changed (HP, block, powers, intents, the own hand and energy); when only the teammates'
    /// cards or energy have, after a second: they rarely change this player's move, and every card of theirs begins with that.</summary>
    private static bool IsOutdated(RunState run, Player me, long sig, long now)
    {
        if (sig == _answered)
        {
            _staleSinceMs = -1;
            return false;
        }
        _staleSinceMs = _staleSinceMs < 0 ? now : _staleSinceMs;
        return now - _staleSinceMs > 1000 || BoardSignature(run, me) != _answeredBoard;
    }

    internal static long BoardSignature(RunState run, Player me)
    {
        unchecked
        {
            long h = 19;
            h = h * 31 + me.Creature.CurrentHp;
            h = h * 31 + me.Creature.Block;
            h = h * 31 + PowersHash(me.Creature);
            if (me.PlayerCombatState is { } pcs)
            {
                h = h * 31 + pcs.Energy;
                h = h * 31 + pcs.TurnNumber;
                foreach (CardModel c in pcs.Hand.Cards)
                {
                    h = h * 31 + RuntimeHelpers(c);
                }
            }
            if (me.Creature.CombatState is CombatState cs)
            {
                foreach (Creature e in cs.Enemies)
                {
                    h = h * 31 + RuntimeHelpers(e);
                    h = h * 31 + e.CurrentHp;
                    h = h * 31 + e.Block;
                    h = h * 31 + PowersHash(e);
                    h = h * 31 + RuntimeHelpers(e.Monster?.NextMove);
                }
            }
            return h;
        }
    }

    /// <summary>May the last combat advice stay while other players' actions are carried out?</summary>
    private static bool StillGood(RunManager rm, Player me)
    {
        if (Ranking.Count == 0)
        {
            return false;
        }
        if (Between.OwnBusy(rm, me, null) || CombatManager.Instance.IsPlayerReadyToEndTurn(me) // the turn is ended: nothing to play while the others go on
            || CombatReadiness.Seat(CombatManager.Instance, rm, me, isLocalSeat: true) != NotReady.Ready)
        {
            return false;
        }
        LegalAction a = Ranking[0].A;
        if (a.Target.Kind == RefKind.Creature && a.Target.Creature is { IsAlive: false })
        {
            return false;
        }
        switch (a.Verb)
        {
            case Verb.PlayCard:
                return a.Source.Card is MegaCrit.Sts2.Core.Models.CardModel c && me.PlayerCombatState?.Hand.Cards.Contains(c) == true && c.CanPlay(); // the energy may be spent
            case Verb.UsePotion:
            case Verb.DiscardPotion:
                return me.GetPotionAtSlotIndex(a.Source.Index) != null;
            case Verb.EndTurn:
            case Verb.UndoEndTurn:
                return true;
            default:
                return false; // still the answer to a card selection that has just closed
        }
    }

    /// <summary>Called by the game right before an action begins and right after one has finished (<see cref="Between"/>).</summary>
    internal static void AskBetween(MegaCrit.Sts2.Core.GameActions.GameAction finished)
    {
        RunManager rm = RunManager.Instance;
        RunState run = rm?.State;
        if (run == null || !Settings.Enabled || !Settings.Show || !Brain.Connected || !Settings.KindOn(DecisionKind.Combat)
            || CombatManager.Instance?.IsInProgress != true)
        {
            return;
        }
        Player me = Me(run);
        int seat = me == null ? -1 : IndexOf(run, me);
        if (seat < 0 || !me.Creature.IsAlive || Prompts.Active(me) != null)
        {
            return;
        }
        if (Between.OwnBusy(rm, me, finished))
        {
            Between.OwnWaiting++;
            return;
        }
        long sig = CombatSignature(run) ^ (seat + 1);
        if (sig == _sig)
        {
            Between.Unchanged++;
            return; // nothing changed since the last question
        }
        Decision d = Between.Build(rm, seat);
        if (d == null)
        {
            Between.NotReadyCount++;
            return;
        }
        Ask(d, DecisionKind.Combat, sig, Clock.ElapsedMilliseconds, between: true); // the place in the game's queue does not wait: what is left is built in the next frames, or thrown away
        Between.Asked++;
    }

    private static byte[] _betweenFrame;
    private static long _betweenSig;

    /// <summary>The queue is empty now: is the frame built between two actions (or while a teammate was choosing cards) the same as a
    /// frame built the normal way? The signature does not cover everything; when they differ the question is asked again.</summary>
    private static void CheckBetween(RunManager rm, int seat, long sig, long now)
    {
        if (sig != _betweenSig)
        {
            _betweenFrame = null;
            Between.Moved++;
            return;
        }
        if (Obs.Combat(rm, seat) is not { } d)
        {
            return;
        }
        _asking = new Asking { D = d, Step = _pendingStep, Sig = sig, Against = _betweenFrame };
        _betweenFrame = null;
        GoOn(sig, now);
    }

    /// <summary>Equal but for the time it took to build them?</summary>
    private static void Compare(byte[] between, byte[] normal)
    {
        const int time = 4 * SpireHost.Obs.Schema.Hd.HostUs;
        if (between.Length == normal.Length && between.AsSpan(0, time).SequenceEqual(normal.AsSpan(0, time)) && between.AsSpan(time + 4).SequenceEqual(normal.AsSpan(time + 4)))
        {
            Between.Same++;
            return;
        }
        Between.Different++;
        _sig = NoDecision;
    }

    /// <summary>The decision the local player faces now: its signature (changes whenever the answer could change) and
    /// how to build it; <see cref="NoDecision"/> when there is none the advisor covers.</summary>
    private static long Current(RunManager rm, RunState run, Player me, int seat, out Func<Decision> build, out DecisionKind kind)
    {
        build = null;
        kind = DecisionKind.Combat;
        // A card-selection prompt first: while it is open the game waits for it (in combat and out of it).
        SpireHost.Driver.Combat.SelectionPrompt prompt = Prompts.Active(me);
        PromptOpen = false;
        Windows.BundleChoice bundles = Windows.OpenBundles();
        Unknown = prompt == null && Windows.CrystalSphere;
        if (prompt == null || bundles != null)
        {
            Picks.Reset();
        }
        if (Unknown)
        {
            return NoDecision; // the window lies over the room: its choices are not to be made now
        }
        if (bundles != null)
        {
            if (bundles.Choice.IsCompleted)
            {
                return NoDecision; // chosen: the window is about to close
            }
            long h = 47;
            unchecked
            {
                h = h * 31 + RuntimeHelpers(bundles.All);
                foreach (var bundle in bundles.All)
                {
                    foreach (CardModel c in bundle)
                    {
                        h = h * 1000003 + RuntimeHelpers(c);
                    }
                }
                h = h * 31 + Belt(me);
            }
            kind = DecisionKind.Bundle;
            build = () => Obs.Bundle(run, seat, me, bundles.All, bundles.CanSkip);
            return h; // with the preview of a bundle open it is the same question
        }
        if (prompt != null)
        {
            kind = DecisionKind.CardSelect;
            _deckPrompt = prompt.Kind is CardSelectKind.DeckUpgrade or CardSelectKind.DeckRemoval;
            if (prompt.SourceModel?.Id.Entry == "NIGHTMARE")
            {
                // Three copies of the chosen card next turn. The network never took this card while it was taught and chooses as if it had to
                // discard: better no advice.
                Unknown = !Prompts.Closing(prompt);
                return NoDecision;
            }
            long state = Picks.Look(prompt, run, me, Clock.ElapsedMilliseconds);
            PromptOpen = Wanted(kind);
            if (Picks.Full)
            {
                return NoDecision; // he has picked as many as he may
            }
            build = () =>
            {
                Plan.Clear();
                Options.Clear();
                _selSteps = 0;
                _selFrame = Obs.SelectFrame(run, seat, prompt);
                Decision first = _selFrame == null ? null : Obs.SelectStep(run, _selFrame);
                if (first == null || Picks.Asked.Count == 0)
                {
                    return first;
                }
                Obs.SelectPicked(_selFrame, Picks.Asked);
                return Obs.SelectStep(run, _selFrame);
            };
            return state;
        }
        NCardRewardSelectionScreen screen = CardRewardCapture.Screen;
        if (screen != null && GodotObject.IsInstanceValid(screen) && screen.IsInsideTree() && screen.IsVisibleInTree())
        {
            var options = screen._options;
            var alts = screen._extraOptions ?? (IReadOnlyList<CardRewardAlternative>)Array.Empty<CardRewardAlternative>();
            CardReward reward = CardRewardCapture.RewardFor(alts, options);
            if (options == null || options.Count == 0 || reward == null)
            {
                return NoDecision;
            }
            long h = 23;
            unchecked
            {
                foreach (var o in options)
                {
                    h = h * 31 + RuntimeHelpers(o.Card);
                }
                h = h * 31 + alts.Count;
            }
            kind = DecisionKind.CardReward;
            build = () => Obs.CardReward(run, seat, reward, options, alts);
            return h;
        }
        if (CombatManager.Instance?.IsInProgress == true)
        {
            kind = DecisionKind.Combat;
            build = () => Obs.Combat(rm, seat);
            return CombatSignature(run) ^ (seat + 1);
        }
        var mapScreen = MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.Instance;
        bool mapOpen = mapScreen != null && GodotObject.IsInstanceValid(mapScreen) && mapScreen.IsOpen;
        if (mapOpen != _mapWasOpen)
        {
            _mapWasOpen = mapOpen;
            if (mapOpen)
            {
                var ms0 = rm.MapSelectionSynchronizer;
                var v0 = ms0?.GetVote(me);
                Log.Info($"[{Entry.Id}] map open: travel {mapScreen.IsTravelEnabled}, visible {mapScreen.IsVisibleInTree()}, " +
                         $"closed {ms0 != null && Versions.MapClosed(ms0)}, travelable {Travelable(run).Count}, " +
                         $"generation {ms0?.MapGenerationCount}, my vote {(v0 == null ? "-" : v0.Value.mapGenerationCount + "@" + v0.Value.coord)}.", 1);
            }
        }
        if (mapScreen != null && GodotObject.IsInstanceValid(mapScreen) && mapScreen.IsOpen && mapScreen.IsTravelEnabled && mapScreen.IsVisibleInTree())
        {
            var ms = rm.MapSelectionSynchronizer;
            if (ms == null || Versions.MapClosed(ms))
            {
                return NoDecision;
            }
            List<MegaCrit.Sts2.Core.Map.MapPoint> travelable = Travelable(run);
            if (travelable.Count < 2)
            {
                return NoDecision;
            }
            var mine = ms.GetVote(me);
            if (mine != null && mine.Value.mapGenerationCount == ms.MapGenerationCount && travelable.Any(p => p.coord == mine.Value.coord))
            {
                return NoDecision; // already voted on this step
            }
            long h = 37;
            unchecked
            {
                h = h * 31 + ms.MapGenerationCount;
                h = h * 31 + run.VisitedMapCoords.Count;
                foreach (var p in travelable)
                {
                    h = h * 31 + p.coord.row * 64 + p.coord.col;
                }
                foreach (Player p in run.Players)
                {
                    var v = ms.GetVote(p);
                    h = h * 31 + (v == null ? -1 : v.Value.coord.row * 64 + v.Value.coord.col);
                }
                h = h * 31 + Belt(me);
            }
            kind = DecisionKind.Map;
            build = () => Obs.Map(rm, seat, travelable);
            return h;
        }
        if (Windows.OpenRewards() is { } list)
        {
            // It can lie over any room: after a fight, from an event, a relic, a rest site.
            kind = DecisionKind.Reward;
            build = () => Obs.Reward(run, seat, me, list.Set, list.Terminal);
            return RewardSignature(me, list.Set);
        }
        switch (run.CurrentRoom)
        {
            case MerchantRoom:
            {
                // With the window closed one thing can be done to him: throw a foul potion.
                var inv = MegaCrit.Sts2.Core.Nodes.Rooms.NMerchantRoom.Instance?.Inventory;
                if (inv == null || !GodotObject.IsInstanceValid(inv) || !(inv.IsOpen || FakeShop.HasFoulPotion(me)) || Versions.ShopOf(rm, me) is not { } inventory)
                {
                    return NoDecision;
                }
                kind = DecisionKind.Shop;
                build = () => Obs.Shop(rm, seat, me);
                return ShopSignature(me, inventory);
            }
            case EventRoom:
            {
                var es = rm.EventSynchronizer;
                if (es == null || es._canonicalEvent == null)
                {
                    return NoDecision; // the room's event has not begun yet
                }
                if (es._canonicalEvent is MegaCrit.Sts2.Core.Models.Events.FakeMerchant)
                {
                    // A shop, not a page with options. With his window closed only the throw of a foul potion is a move.
                    if (FakeShop.Event(rm, me) is not { } fm || FakeShop.Window(fm) is not { } window || !(window.IsOpen || FakeShop.HasFoulPotion(me)))
                    {
                        return NoDecision;
                    }
                    kind = DecisionKind.Shop;
                    build = () => Obs.Shop(rm, seat, me);
                    return unchecked(ShopSignature(me, fm.Inventory) * 31 + (FakeShop.HasFoulPotion(me) ? 1 : 0));
                }
                var ev = es.GetEventForPlayer(me);
                if (ev == null || ev.IsFinished || ev.CurrentOptions.Any(static o => o.WasChosen))
                {
                    // An option was clicked: the game disables every button of the page until the page changes. What it gives
                    // (card rewards, a card selection) comes next; the options left over are no longer a choice.
                    return NoDecision;
                }
                long h = 29;
                unchecked
                {
                    h = h * 31 + RuntimeHelpers(ev);
                    h = h * 31 + es._pageIndex;
                    foreach (var o in ev.CurrentOptions)
                    {
                        h = h * 31 + RuntimeHelpers(o);
                        h = h * 31 + (o.IsLocked ? 1 : 0) + (o.WasChosen ? 2 : 0);
                    }
                    foreach (Player p in run.Players)
                    {
                        h = h * 31 + (es.IsShared && es.GetPlayerVote(p) is { } v ? (int)v + 1 : 0); // one of all votes is drawn in the end
                    }
                    h = h * 31 + Belt(me);
                }
                kind = DecisionKind.Event;
                build = () => Obs.Event(rm, seat, me);
                return h;
            }
            case MegaCrit.Sts2.Core.Rooms.TreasureRoom:
            {
                var trs = rm.TreasureRoomRelicSynchronizer;
                var relics = trs?.CurrentRelics;
                if (relics == null || relics.Count == 0 || !TreasureCapture.Opened || trs.GetPlayerVote(me) is not { voteReceived: false })
                {
                    return NoDecision; // the game knows the relics before the chest is open: asked then, with the gold of the chest, as in training
                }
                long h = 43;
                unchecked
                {
                    h = h * 31 + Versions.ChestRound(trs);
                    h = h * 31 + me.Gold;
                    foreach (var r in relics)
                    {
                        h = h * 31 + RuntimeHelpers(r);
                    }
                    foreach (Player p in run.Players)
                    {
                        var v = trs.GetPlayerVote(p);
                        h = h * 31 + (v != null && v.voteReceived && v.index.HasValue ? v.index.Value : -1);
                    }
                    h = h * 31 + Belt(me);
                }
                kind = DecisionKind.Treasure;
                build = () => Obs.Treasure(rm, seat, me);
                return h;
            }
            case RestSiteRoom:
            {
                var rs = rm.RestSiteSynchronizer;
                if (rs == null)
                {
                    return NoDecision;
                }
                IReadOnlyList<RestSiteOption> options = rs.GetOptionsForPlayer(me);
                long h = 31;
                unchecked
                {
                    h = h * 31 + RuntimeHelpers(run.CurrentRoom);
                    h = h * 31 + (options?.Count ?? 0);
                    h = h * 31 + (rs.GetChosenOptionIndex(me.NetId) != null ? 1 : 0);
                    h = h * 31 + (MendTargeting() ? 1 : 0);
                    foreach (Player p in run.Players)
                    {
                        h = h * 31 + p.Creature.CurrentHp; // a teammate rested or was mended: another player may need it now
                        h = h * 31 + p.Creature.MaxHp;
                    }
                }
                kind = DecisionKind.Rest;
                build = () => Obs.Rest(rm, seat, me);
                return h;
            }
            default:
                return NoDecision;
        }
    }

    /// <summary>A card prompt is open, and its advice is switched on: the picked cards keep their stars also when there is nothing left to ask.</summary>
    internal static bool PromptOpen { get; private set; }

    /// <summary>A choice is open to which this network has no useful answer (Nightmare, the crystal sphere): a short line says that there is no advice.</summary>
    internal static bool Unknown { get; private set; }

    /// <summary>The points the map lets the party travel to next (as the map screen marks them), in (row, col) order.</summary>
    internal static List<MegaCrit.Sts2.Core.Map.MapPoint> Travelable(RunState run)
    {
        var result = new List<MegaCrit.Sts2.Core.Map.MapPoint>();
        var map = run.Map;
        if (map == null || !MegaCrit.Sts2.Core.Hooks.Hook.ShouldProceedToNextMapPoint(run))
        {
            return result;
        }
        var visited = run.VisitedMapCoords;
        if (visited.Count == 0)
        {
            result.Add(map.StartingMapPoint);
        }
        else
        {
            var last = visited[visited.Count - 1];
            if (map.SecondBossMapPoint != null && last == map.BossMapPoint.coord)
            {
                result.Add(map.SecondBossMapPoint);
            }
            else if (last.row == map.GetRowCount() - 1)
            {
                result.Add(map.BossMapPoint);
            }
            else
            {
                var point = map.GetPoint(last);
                if (point == null)
                {
                    result.Add(map.StartingMapPoint);
                }
                else
                {
                    result.AddRange(MegaCrit.Sts2.Core.Map.MapTravel.GetTravelablePointsFrom(run, point));
                }
            }
        }
        result.Sort(static (a, b) => a.coord.row != b.coord.row ? a.coord.row.CompareTo(b.coord.row) : a.coord.col.CompareTo(b.coord.col));
        return result;
    }

    private static long ShopSignature(Player me, MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory inventory)
    {
        long h = 41;
        unchecked
        {
            h = h * 31 + me.Gold;
            h = h * 31 + me.Deck.Cards.Count;
            h = h * 31 + (me.HasOpenPotionSlots ? 1 : 0);
            h = h * 31 + (Versions.Buying(inventory) ? 1 : 0);
            h = h * 31 + Belt(me);
            foreach (var e in Versions.Entries(inventory))
            {
                h = h * 31 + RuntimeHelpers(e) + (e.IsStocked ? 1 : 0);
            }
        }
        return h;
    }

    private static long RewardSignature(Player me, MegaCrit.Sts2.Core.Rewards.RewardsSet set)
    {
        long h = 53;
        unchecked
        {
            h = h * 31 + RuntimeHelpers(set);
            foreach (var r in set.Rewards)
            {
                h = h * 1000003 + RuntimeHelpers(r);
                h = h * 31 + (r.SuccessfullySelected ? 1 : 0) + (Windows.Unwanted(r) ? 2 : 0);
            }
            h = h * 31 + me.Gold;
            h = h * 31 + me.Relics.Count;
            h = h * 31 + (me.HasOpenPotionSlots ? 1 : 0);
            foreach (CardModel c in me.Deck.Cards)
            {
                h = h * 1000003 + RuntimeHelpers(c) + c.CurrentUpgradeLevel; // an upgrade or a removal out of the list
            }
            h = h * 31 + Belt(me);
        }
        return h;
    }

    private static bool _mapWasOpen;

    /// <summary>Outside fights a potion can be drunk at any time: that is an answer to the star on it, and it changes the health the other advice goes by.</summary>
    private static long Belt(Player me)
    {
        long h = me.Creature.CurrentHp * 1009L + me.Creature.MaxHp;
        for (int i = 0; i < me.PotionSlots.Count; i++)
        {
            h = unchecked(h * 31 + RuntimeHelpers(me.GetPotionAtSlotIndex(i)));
        }
        return h;
    }

    /// <summary>At a rest site: the player has clicked "mend" and the game waits for the teammate to be picked.</summary>
    internal static bool MendTargeting()
    {
        if (RunManager.Instance?.State?.CurrentRoom is not RestSiteRoom)
        {
            return false;
        }
        var tm = MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager.Instance;
        return tm != null && GodotObject.IsInstanceValid(tm) && tm.IsInSelection;
    }

    private static int RuntimeHelpers(object o) => o == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);

    /// <summary>Changes whenever anything a combat move depends on changes (hands, energy, HP, block, turn, readiness).</summary>
    internal static long CombatSignature(RunState run)
    {
        unchecked
        {
            long h = 17;
            CombatManager cm = CombatManager.Instance;
            foreach (Player p in run.Players)
            {
                Creature c = p.Creature;
                h = h * 31 + c.CurrentHp;
                h = h * 31 + c.Block;
                var pcs = p.PlayerCombatState;
                if (pcs != null)
                {
                    h = h * 31 + pcs.Hand.Cards.Count;
                    foreach (CardModel card in pcs.Hand.Cards)
                    {
                        h = h * 6364136223846793005L + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(card);
                    }
                    h = h * 31 + pcs.Energy;
                    h = h * 31 + pcs.Stars;
                    h = h * 31 + pcs.DiscardPile.Cards.Count;
                    h = h * 31 + pcs.ExhaustPile.Cards.Count;
                    h = h * 31 + pcs.DrawPile.Cards.Count;
                    h = h * 31 + pcs.TurnNumber;
                }
                h = h * 31 + (cm?.IsPlayerReadyToEndTurn(p) == true ? 1 : 0);
                // A potion used (or gained) and powers changed (strength, weak...) change the decision too.
                if (p.Potions != null)
                {
                    foreach (var pm in p.Potions)
                    {
                        h = h * 31 + (pm == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pm));
                    }
                }
                h = h * 31 + PowersHash(c);
            }
            if (run.Players[0].Creature.CombatState is CombatState cs)
            {
                foreach (Creature e in cs.Enemies)
                {
                    h = h * 31 + e.CurrentHp;
                    h = h * 31 + e.Block;
                    h = h * 31 + PowersHash(e);
                    var move = e.Monster?.NextMove;
                    h = h * 31 + (move == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(move));
                }
            }
            return h;
        }
    }

    private static long PowersHash(Creature c)
    {
        unchecked
        {
            long h = 7;
            try
            {
                if (c?.Powers != null)
                {
                    foreach (var pw in c.Powers)
                    {
                        h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pw);
                        h = h * 31 + pw.Amount;
                    }
                }
            }
            catch
            {
                // a power list changing while it is read: the next frame reads it again
            }
            return h;
        }
    }

    /// <summary>The same after a reload and a restart of the game: seed and number of players.</summary>
    internal static string RunId(RunState run) => run.Rng?.StringSeed + "/" + run.Players.Count;

    internal static string FightId(RunState run) => (run.CurrentRoom as CombatRoom)?.Encounter?.Id.Entry ?? "-";

    internal static Player Me(RunState run)
    {
        if (run == null)
        {
            return null; // the main menu
        }
        Player me = null;
        try
        {
            me = LocalContext.GetMe(run.Players);
        }
        catch
        {
            // no local id (single player without a net id)
        }
        return me ?? (run.Players.Count == 1 ? run.Players[0] : null);
    }

    internal static int IndexOf(RunState run, Player p)
    {
        for (int i = 0; i < run.Players.Count; i++)
        {
            if (ReferenceEquals(run.Players[i], p))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// The network's answer to a card reward with its opinion of the cards and of "nothing" replaced by the ratings in the style of winners.
    /// Anything else on the screen (roll again, sacrifice) keeps the network's probability: the public runs say nothing about it.
    /// </summary>
    private static List<(int Row, float P)> AsWinners(List<(int Row, float P)> top, List<(int Row, float P, float Lost, float Won)> winners)
    {
        var rated = new HashSet<int>(winners.Select(static w => w.Row));
        var rest = top.Where(t => !rated.Contains(t.Row)).ToList();
        float left = 1f - Math.Clamp(rest.Sum(static t => t.P), 0f, 1f);
        rest.AddRange(winners.Select(w => (w.Row, w.P * left)));
        return rest;
    }

    /// <summary>
    /// Only the shown numbers of the winners' style: softmax(L / 3) instead of softmax(L), at most 90 %. The order and the star stay. The ratings
    /// are sharpened to pick well, so the first one mostly stood at 95-100 %, which reads like "nearly everybody takes it".
    /// </summary>
    private static void Soften(List<Ranked> choices)
    {
        double sum = choices.Sum(static r => Math.Cbrt(r.P));
        foreach (Ranked r in choices)
        {
            r.Seen = (float)Math.Min(0.9, Math.Cbrt(r.P) / sum);
        }
    }

    /// <summary>Puts the options in the order of their points, the best first. One without points (roll again) stays first when the network likes it best.</summary>
    private static string OrderByPoints(RunState run, Decision d)
    {
        foreach ((int row, float below) in Brain.Points)
        {
            if (row >= 0 && row < d.Actions.Count && KeyOf(run, d.Actions[row]) is var key && Ranking.Find(r => r.Key == key) is { } r)
            {
                r.Points = float.IsNaN(r.Points) ? below : Math.Min(r.Points, below);
            }
        }
        Ranked first = float.IsNaN(Ranking[0].Points) && !Choices.Potion(Ranking[0]) ? Ranking[0] : null;
        string model = $"{ActionKey(run, Ranking[0].A)},{Ranking[0].P:0.00}";
        List<Ranked> order = Ranking.OrderBy(r => ReferenceEquals(r, first) ? -1f : float.IsNaN(r.Points) ? float.MaxValue : r.Points).ToList();
        Ranking.Clear();
        Ranking.AddRange(order);
        return $" | style points | model {model} | points {string.Join(",", Ranking.Where(static r => !float.IsNaN(r.Points)).Select(r => $"{ActionKey(run, r.A)} {100 * r.Points:0.0}"))}";
    }

    /// <summary>"Often": people who won take it at least one time in three, and clearly (a fifth) more often than people who lost.</summary>
    private static bool Often(float lost, float won) => won >= 1f / 3 && won >= 1.2f * lost;

    /// <summary>
    /// What makes two options the same for the player. Cards: everything the face shows (name, upgrade, enchantment, affliction, cost now), and the same target. The options of an event, a
    /// chest or a shop are never put together just because their titles are equal: what they do can differ. Neither are the things on a list of rewards: two card rewards have the same words
    /// on their buttons and other cards inside.
    /// </summary>
    internal static string KeyOf(RunState run, LegalAction a)
    {
        string target = a.Target.Kind == RefKind.Creature && a.Target.Creature is { } c ? "@" + RuntimeHelpers(c) : "";
        string Face(object card) => card is CardModel m ? CardClassKey.Of(m) : "#" + a.Source.Index;
        return a.Verb switch
        {
            Verb.PlayCard or Verb.SelectCard or Verb.PickOfferCard => $"{a.Verb} {Face(a.Source.Card)}{target}",
            Verb.ChooseOption when a.Source.Kind is RefKind.EventOption or RefKind.TreasureRelic or RefKind.CardRewardAlt or RefKind.Bundle or RefKind.Reward => $"{a.Source.Kind} {a.Source.Index}",
            Verb.ChooseOption when a.Source.Kind == RefKind.ShopEntry => ShopText(a.Source.ShopEntry) + (a.Source.ShopEntry is MegaCrit.Sts2.Core.Entities.Merchant.MerchantCardEntry { CreationResult.Card: { } card } ? Face(card) : ""),
            Verb.Travel => "Travel " + a.Source.MapPoint?.coord,
            _ => $"{a.Verb} {Describe(run, a)}{target}" + (IsMend(a) ? "@" + a.Aux : ""),
        };
    }

    /// <summary>The one rule for equal things: options that are the same for the player are one row, with the sum of their chances and the likeliest of them; the best sum first. "Take none",
    /// "done" and "end the turn" are rows of their own.</summary>
    private static List<(int Row, float P)> Together(Decision d, List<(int Row, float P)> top)
    {
        RunState run = RunManager.Instance?.State;
        var at = new Dictionary<string, int>();
        var rows = new List<(int Row, float P)>();
        foreach ((int row, float p) in top.OrderByDescending(static t => t.P))
        {
            if (row < 0 || row >= d.Actions.Count)
            {
                continue;
            }
            string key = KeyOf(run, d.Actions[row]);
            if (at.TryGetValue(key, out int i))
            {
                rows[i] = (rows[i].Row, rows[i].P + p);
            }
            else
            {
                at[key] = rows.Count;
                rows.Add((row, p));
            }
        }
        return rows.OrderByDescending(static r => r.P).ToList();
    }

    /// <summary>Two unlike cards with one title are two rows: each says what it is.</summary>
    private static void TellApart()
    {
        foreach (var same in Ranking.Where(static r => r.A.Verb is Verb.PlayCard or Verb.SelectCard or Verb.PickOfferCard && r.A.Source.Card is CardModel).GroupBy(static r => ((CardModel)r.A.Source.Card).Title))
        {
            if (same.Select(static r => CardClassKey.Of((CardModel)r.A.Source.Card)).Distinct().Skip(1).Any())
            {
                foreach (Ranked r in same)
                {
                    var c = (CardModel)r.A.Source.Card;
                    string what = c.Enchantment != null ? Clean(c.Enchantment.Title.GetFormattedText()) : c.Affliction != null ? Clean(c.Affliction.Title.GetFormattedText())
                        : c.EnergyCost.CostsX ? "X" : c.EnergyCost.GetWithModifiers(MegaCrit.Sts2.Core.Entities.Cards.CostModifiers.All).ToString();
                    r.Apart = $" ({Esc(what)})";
                }
            }
        }
    }

    /// <summary>
    /// The small stars: all cards the network still wants to play this turn, in the order of its answer. The turn plan was taught as a share, "k of the m equal cards in the
    /// hand": from <see cref="TurnMin"/> on every copy has a star, below it as many as the shares add up to. The starred card is one of its group.
    /// There is no limit: too many do no harm, a missing one at a decisive moment does.
    /// </summary>
    private static List<CardModel> Next(Player me, Dictionary<CardModel, (float P, float Q)> turn)
    {
        var next = new List<CardModel>();
        if (me?.PlayerCombatState?.Hand is not { } hand)
        {
            return next;
        }
        CardModel star = Ranking[0].A.Verb == Verb.PlayCard ? Ranking[0].A.Source.Card as CardModel : null;
        var groups = hand.Cards.GroupBy(CardClassKey.Of).ToDictionary(static g => g.Key, static g => g.ToList());
        string more = "";
        foreach (Ranked r in Ranking)
        {
            if (r.A.Verb != Verb.PlayCard || r.A.Source.Card is not CardModel c || !groups.Remove(CardClassKey.Of(c), out List<CardModel> copies))
            {
                continue; // no card, or its group has had its turn
            }
            List<float> shares = copies.Where(turn.ContainsKey).Select(x => turn[x].Q).ToList();
            if (shares.Count == 0)
            {
                continue;
            }
            float sum = shares.Average() * copies.Count; // the answer names the likeliest options only: a copy without a number has that of the others
            // Rather one too many than one missing: what the network plays this turn has a star on every copy; of the rest as many as it expects.
            int wanted = shares.Average() >= TurnMin ? copies.Count : copies.Count == 1 ? 0 : (int)Math.Round(sum, MidpointRounding.AwayFromZero);
            if (copies.Count > 1)
            {
                more += $"{(more.Length == 0 ? " | equal " : ",")}{c.Id.Entry} {sum:0.00} of {copies.Count}";
            }
            bool starred = star != null && Picks.Holds(copies, star);
            next.AddRange(copies.Where(x => !ReferenceEquals(x, star)).OrderByDescending(x => turn.TryGetValue(x, out var q) ? q.P : -1).Take(starred ? wanted - 1 : wanted));
        }
        _more += more;
        return next;
    }

    private static void Show(Decision d, List<(int Row, float P)> top, float[] plan, List<(int Row, float P, float Lost, float Won)> winners, int noCurse)
    {
        Ranking.Clear();
        CurseMoved = false;
        Alike.Clear();
        TurnCards = null;
        _planned = null;
        WinnersStyle = ByPoints = false;
        StarMoved = false;
        Second = null;
        RunState run = RunManager.Instance?.State;
        if (run == null || top.Count == 0)
        {
            return;
        }
        string more = "";
        ByPoints = Settings.DeckByPoints && Brain.Points != null && (Kind == DecisionKind.CardReward || (OneOfTheDeck
            && top.OrderByDescending(static t => t.P).First().Row is var own && own >= 0 && own < d.Actions.Count && d.Actions[own].Verb == Verb.SelectCard));
        if (Kind == DecisionKind.CardReward && !ByPoints)
        {
            if (winners is { Count: > 0 })
            {
                (int ownRow, float ownP) = top.OrderByDescending(static t => t.P).First();
                more = ownRow >= 0 && ownRow < d.Actions.Count ? $" | style winners | model {ActionKey(run, d.Actions[ownRow])},{ownP:0.00}" : " | style winners";
                top = AsWinners(top, winners);
                WinnersStyle = true;
            }
            else
            {
                Once("winners", "there are no ratings in the style of winners: card rewards show the network's own.");
            }
        }
        var merged = new Dictionary<string, Ranked>();
        float mass = 0;
        // The plan of a card is that of its best target.
        var turn = new Dictionary<MegaCrit.Sts2.Core.Models.CardModel, (float P, float Q)>(ReferenceEqualityComparer.Instance);
        for (int i = 0; plan != null && Kind == DecisionKind.Combat && i < top.Count; i++)
        {
            if (top[i].Row >= 0 && top[i].Row < d.Actions.Count && d.Actions[top[i].Row] is { Verb: Verb.PlayCard } pa && pa.Source.Card is MegaCrit.Sts2.Core.Models.CardModel pc0
                && (!turn.TryGetValue(pc0, out var old) || top[i].P > old.P))
            {
                turn[pc0] = (top[i].P, plan[i]);
            }
        }
        if (plan != null && Kind == DecisionKind.Combat)
        {
            _planned = new HashSet<MegaCrit.Sts2.Core.Models.CardModel>(turn.Where(c => c.Value.Q >= TurnMin).Select(c => c.Key), ReferenceEqualityComparer.Instance);
        }
        bool mendOnly = Kind == DecisionKind.Rest && MendTargeting(); // "mend" is decided: only whom is still open
        foreach ((int row, float p) in Together(d, top))
        {
            LegalAction a = d.Actions[row];
            if (mendOnly && !IsMend(a))
            {
                continue;
            }
            mass += p;
            string key = KeyOf(run, a);
            merged[key] = new Ranked { Text = Describe(run, a), Key = key, P = p, A = a };
        }
        foreach ((int row, float _) in turn.Count == 0 ? new List<(int, float)>() : top)
        {
            if (row >= 0 && row < d.Actions.Count && d.Actions[row] is { Verb: Verb.PlayCard } a && a.Source.Card is CardModel tc && turn.TryGetValue(tc, out var q)
                && merged.TryGetValue(KeyOf(run, a), out Ranked r) && !(r.Turn >= q.Q))
            {
                r.Turn = q.Q; // several copies of a card: the likeliest
            }
        }
        if (mass <= 0)
        {
            return;
        }
        List<Ranked> options = merged.Values.ToList();
        if (Kind == DecisionKind.Rest)
        {
            OneMend(run, d, options);
        }
        foreach (Ranked r in options.OrderByDescending(x => x.P))
        {
            r.P /= mass;
            Ranking.Add(r);
        }
        if (Kind is DecisionKind.Shop or DecisionKind.CardSelect or DecisionKind.Treasure or DecisionKind.CardReward or DecisionKind.Bundle or DecisionKind.Reward)
        {
            // The answer names the 16 likeliest options only; every option gets a number, the others round to zero.
            foreach (LegalAction a in d.Actions)
            {
                string key = KeyOf(run, a);
                if (!merged.ContainsKey(key))
                {
                    merged[key] = null;
                    Ranking.Add(new Ranked { Text = Describe(run, a), Key = key, P = 0, A = a });
                }
            }
        }
        if (ByPoints)
        {
            more = OrderByPoints(run, d);
        }
        if (Kind == DecisionKind.Combat)
        {
            more += IdlePotions.Leave(Ranking, Me(run)); // before the next step: without the potion the best row can be "throw it away"
        }
        if (Ranking[0].A.Verb == Verb.DiscardPotion && !Windows.PotionWithoutRoom(d, Me(run)) && Ranking.FindIndex(static r => r.A.Verb != Verb.DiscardPotion) is var keep and > 0)
        {
            // A star on a potion means "drink it"; throwing one away is starred only where that makes room for one that is offered, and there it says so.
            Ranked other = Ranking[keep];
            Ranking.RemoveAt(keep);
            Ranking.Insert(0, other);
        }
        if (Kind == DecisionKind.Reward)
        {
            more += AfterUnwanted(run);
            more += CardsBeforeLeaving(run);
        }
        if (Kind is DecisionKind.CardReward or DecisionKind.Shop)
        {
            more += Choices.LeaveUseless(run, Me(run), Ranking);
        }
        if (ByPoints && Kind == DecisionKind.CardReward)
        {
            Philosophers.Seen(run, Ranking); // without the cards he cannot use
        }
        if (UpgradeStyle)
        {
            Soften(Ranking);
            more = $" | style winners,{Ranking[0].Seen:0.00}" + (_networkTop.Row >= 0 && _networkTop.Row < d.Actions.Count ? $" | model {ActionKey(run, d.Actions[_networkTop.Row])},{_networkTop.P:0.00}" : "");
        }
        if (WinnersStyle)
        {
            Soften(Ranking);
            more = more.Replace("style winners", $"style winners,{Ranking[0].Seen:0.00}");
            Ranked star = Ranking[0];
            foreach (var w in winners)
            {
                if (w.Row >= 0 && w.Row < d.Actions.Count && KeyOf(run, d.Actions[w.Row]) == star.Key && Often(w.Lost, w.Won))
                {
                    star.Why = star.A.Verb == Verb.PickOfferCard ? T("赢家常拿") : T("赢家常跳过");
                }
            }
        }
        if (Kind == DecisionKind.Treasure)
        {
            LeaveTakenRelics(run);
        }
        if (Kind == DecisionKind.Event)
        {
            more += Philosophers.Order(run, Me(run), Ranking, d.Actions.Count(static a => a.Verb == Verb.ChooseOption));
        }
        if (Kind == DecisionKind.Event && noCurse >= 0 && noCurse < d.Actions.Count && Settings.On("no_curse"))
        {
            string other = KeyOf(run, d.Actions[noCurse]);
            int at = Ranking.FindIndex(r => r.Key == other);
            if (at < 0)
            {
                Ranking.Insert(0, Make(run, d.Actions[noCurse])); // so unlikely that the answer did not carry it
                at = 0;
            }
            if (at > 0 || Ranking.Count > 1)
            {
                Ranked r = Ranking[at];
                more += $" | instead of {ActionKey(run, Ranking[at > 0 ? 0 : 1].A)}";
                Ranking.RemoveAt(at);
                Ranking.Insert(0, r);
                CurseMoved = true;
            }
        }
        if (Kind == DecisionKind.Event)
        {
            more += NotDeadly(run);
        }
        if (Kind is DecisionKind.Event or DecisionKind.Treasure or DecisionKind.Shop)
        {
            foreach (Ranked r in Ranking)
            {
                r.Curse = Curses.Of(r.A);
                more += r.Curse.Length == 0 ? "" : $" | curse {ActionKey(run, r.A)}={r.Curse}";
            }
        }
        if (Kind == DecisionKind.Combat)
        {
            Team.Refresh(Clock.ElapsedMilliseconds, force: true); // the newest numbers, not those of up to 0.3 s ago
            PassedPotions.Apply(Ranking, Me(run), Dying);
            more += string.Concat(PassedPotions.Shown.Select(static s => $" | passed {s.Id},{s.P:0.00}"));
        }
        _more = more;
        if (Kind == DecisionKind.Combat)
        {
            LegalAction networks = Ranking[0].A;
            bool led = ReloadWatch.Apply(run, Me(run), d, Ranking, a => Make(run, a), ref _more);
            if (!led && !FreeCardFirst(run))
            {
                StrongerFirst(run);
            }
            TurnCards = plan == null ? null : Next(Me(run), turn);
            if (led && networks.Verb == Verb.PlayCard && networks.Source.Card is { } its && !ReferenceEquals(Ranking[0].A.Source.Object, its))
            {
                // The star follows a line of an earlier try now. What the network itself plays stays in sight: its own first card has a small star in any case.
                TurnCards ??= new List<CardModel>();
                if (!Picks.Holds(TurnCards, its))
                {
                    TurnCards.Insert(0, its);
                }
            }
            SecondMark(run);
        }
        TellApart();
        Choices.Reset();
        if (Choices.Numbered && Kind != DecisionKind.CardSelect && Choices.Starred().Skip(1).ToList() is { Count: > 0 } also)
        {
            _more += " | also " + string.Join(",", also.Select(r => ActionKey(run, r.A)));
        }
        if (Kind == DecisionKind.CardReward && d.Context is CardRewardContext { Reward: { } opened })
        {
            Windows.Judged(opened, take: !Choices.LeavesReward(Ranking[0]));
        }
        if (Kind != DecisionKind.CardSelect)
        {
            LogAdvice(run, d); // a card selection: after the star has got its place (ContinueSelect)
        }
    }

    /// <summary>The list of rewards: a card reward the player has opened, and whose own star said "take none", comes behind everything else. The star would lead him round in a circle.
    /// The shares of the others are often almost nothing, because the network does not know that the cards have been seen; their order can be trusted all the same: in training such an option was
    /// closed in the same way, and asked again without the card reward the network put the same thing first in 492 of 504 made-up lists (the others were near ties). For the log: the share among the others.</summary>
    private static string AfterUnwanted(RunState run)
    {
        List<Ranked> behind = Ranking.Where(static r => r.A.Source.Object is MegaCrit.Sts2.Core.Rewards.CardReward reward && Windows.Unwanted(reward)).ToList();
        if (behind.Count == 0 || behind.Count == Ranking.Count || !behind.Contains(Ranking[0]))
        {
            return "";
        }
        Ranking.RemoveAll(behind.Contains);
        Ranking.AddRange(behind);
        if (Ranking[0].A.Verb == Verb.DiscardPotion && Ranking.FindIndex(static r => r.A.Verb == Verb.Proceed) is var go and > 0 && Me(run) is { HasOpenPotionSlots: true })
        {
            Ranked leave = Ranking[go];
            Ranking.RemoveAt(go);
            Ranking.Insert(0, leave);
        }
        float rest = Ranking.Where(r => !behind.Contains(r)).Sum(static r => r.P);
        return $" | opened before, take none: {ActionKey(run, behind[0].A)}{(rest > 0 ? $", of the rest the star has {Ranking[0].P / rest:0.00}" : "")}";
    }

    /// <summary>
    /// Several card rewards on one list (Prayer Wheel, Orrery, Glass Eye) look the same to the network, so it splits its wish to open one between them, and it is not told which of them was open
    /// already. "Go on" gets the star only when it is likelier than all card rewards together; else the star stands on the likeliest one that has not been judged "take none" yet.
    /// </summary>
    private static string CardsBeforeLeaving(RunState run)
    {
        if (Ranking[0].A.Verb != Verb.Proceed)
        {
            return "";
        }
        List<Ranked> cards = Ranking.Where(static r => r.A.Source.Object is MegaCrit.Sts2.Core.Rewards.CardReward).ToList();
        Ranked next = cards.Find(static r => !Windows.Unwanted(r.A.Source.Reward));
        if (cards.Count < 2 || next == null || cards.Sum(static r => r.P) <= Ranking[0].P)
        {
            return "";
        }
        Ranking.Remove(next);
        Ranking.Insert(0, next);
        return $" | {cards.Count} card rewards before going on: {ActionKey(run, next.A)}";
    }

    /// <summary>Alone the network is asked about an option that would kill as well, as in training. The star never stands on it.</summary>
    private static string NotDeadly(RunState run)
    {
        Player me = Me(run);
        bool Kills(Ranked r) => me != null && r.A.Source.Kind == RefKind.EventOption && r.A.Source.EventOption?.WillKillPlayer?.Invoke(me) == true;
        int at = Ranking.FindIndex(r => !Kills(r) && !Choices.Potion(r));
        if (at <= 0 || !Kills(Ranking[0]))
        {
            return "";
        }
        string deadly = $" | deadly: {ActionKey(run, Ranking[0].A)}";
        Ranked safe = Ranking[at];
        Ranking.RemoveAt(at);
        Ranking.Insert(0, safe);
        CurseMoved = false;
        return deadly;
    }

    /// <summary>By the numbers of the team panel this player would die if the turn ended now.</summary>
    internal static bool Dying => Team.Seats.FirstOrDefault(static s => s.Me) is { Alive: true } mine && mine.Loss >= mine.Hp;

    /// <summary>What the log line of the shown answer says after the options.</summary>
    private static string _more = "";

    /// <summary>The star stands again on a card the player has passed over this turn: the best other card that is not on the turn plan. Most
    /// passed-over cards are still played that turn (two of three), so the star itself stays. Off unless "second_mark" is set.</summary>
    internal static Ranked Second { get; private set; }

    private static void SecondMark(RunState run)
    {
        Second = null;
        if (!Settings.SecondMark || Ranking[0].A.Verb != Verb.PlayCard || Ranking[0].A.Source.Card is not CardModel star || Journal.Passed(ActionKey(run, Ranking[0].A)) < 1)
        {
            return;
        }
        Second = Ranking.Skip(1).Where(r => r.A.Verb == Verb.PlayCard && r.P >= SecondMin && r.A.Source.Card is CardModel c && c.Id != star.Id && !(TurnCards != null && Picks.Holds(TurnCards, c)))
            .OrderByDescending(static r => r.P).FirstOrDefault();
        if (Second != null)
        {
            _more += $" | second {ActionKey(run, Second.A)},{Second.P:0.00}";
        }
    }

    /// <summary>Below this share the network advises against the card rather than for it.</summary>
    private const float SecondMin = 0.05f;

    /// <summary>
    /// "Mend" is one option, whoever it is for: the network was never taught whom to heal (its probabilities per teammate are nearly
    /// equal), only whether. The target is the teammate with the smallest share of HP left (tie: the fewest HP).
    /// </summary>
    /// <summary>The cards of this turn in words, the same as the stars on them: the starred one first, then those with a small star; equal ones together with their number.</summary>
    internal static List<(Ranked R, int Copies)> TurnList()
    {
        var list = new List<(Ranked, int)>();
        if (Ranking.Count > 0 && Ranking[0].A.Verb == Verb.PlayCard)
        {
            list.Add((Ranking[0], 1));
        }
        foreach (var g in (TurnCards ?? new List<CardModel>()).GroupBy(CardClassKey.Of))
        {
            if (Ranking.Find(r => r.A.Verb == Verb.PlayCard && r.A.Source.Card is CardModel c && CardClassKey.Of(c) == g.Key) is { } r)
            {
                list.Add((r, g.Count()));
            }
        }
        return list;
    }

    /// <summary>
    /// A relic chest offers one relic per player; two players on the same one have to fight for it. Everybody's advisor asks the same
    /// network and mostly names the same relic, so once a teammate has chosen it the star goes to the best one that is still free.
    /// </summary>
    private static void LeaveTakenRelics(RunState run)
    {
        var trs = RunManager.Instance?.TreasureRoomRelicSynchronizer;
        Player me = Me(run);
        if (trs == null || me == null)
        {
            return;
        }
        var taken = new HashSet<int>();
        foreach (Player p in run.Players)
        {
            if (!ReferenceEquals(p, me) && trs.GetPlayerVote(p) is { voteReceived: true, index: { } i })
            {
                taken.Add(i);
            }
        }
        foreach (Ranked r in Ranking)
        {
            r.Taken = r.A.Verb == Verb.ChooseOption && r.A.Source.Kind == RefKind.TreasureRelic && taken.Contains(r.A.Source.Index);
        }
        int at = Ranking.FindIndex(static r => r.A.Verb == Verb.ChooseOption && r.A.Source.Kind == RefKind.TreasureRelic && !r.Taken);
        if (at > 0 && Ranking[0].Taken)
        {
            Ranked free = Ranking[at];
            Ranking.RemoveAt(at);
            Ranking.Insert(0, free);
        }
    }

    private static bool IsMend(LegalAction a) => a.Source.Kind == RefKind.RestOption && a.Source.RestOption is MendRestSiteOption;

    private static void OneMend(RunState run, Decision d, List<Ranked> options)
    {
        List<Ranked> mends = options.Where(r => IsMend(r.A)).ToList();
        if (mends.Count == 0)
        {
            return;
        }
        LegalAction? who = d.Actions.Where(a => IsMend(a) && a.Aux >= 0 && a.Aux < run.Players.Count && run.Players[a.Aux].Creature.IsAlive)
            .OrderBy(a => (double)run.Players[a.Aux].Creature.CurrentHp / Math.Max(1, run.Players[a.Aux].Creature.MaxHp)).ThenBy(a => run.Players[a.Aux].Creature.CurrentHp)
            .Cast<LegalAction?>().FirstOrDefault();
        if (who is not { } a0)
        {
            return;
        }
        options.RemoveAll(mends.Contains);
        options.Add(new Ranked { Text = Describe(run, a0), Key = KeyOf(run, a0), P = mends.Sum(r => r.P), A = a0 });
    }

    /// <summary>Is this option about as good as the best one? Card picks: measured, a card with at least a third of the best
    /// one's probability costs nothing (300 games: 83.0 % and 81.9 % won).</summary>
    internal static bool Close(Ranked r) => Ranking.Count > 0 && r.P >= Ranking[0].P / 3 && r.P >= 0.1f;

    internal static int OrderChanged;

    /// <summary>
    /// A free card that gives energy, stars or cards, and that the network plays this turn anyway, is starred first. Measured
    /// (2 players, same seeds): 221 of 261 games won with this order, 222 without. Only where the network itself gives the card at least 5 %
    /// (<see cref="FreeMin"/>): without that limit most of the moved stars stood on a move the network itself thinks little of.
    /// </summary>
    private static bool FreeCardFirst(RunState run)
    {
        bool Free(Ranked r) => r.A.Verb == Verb.PlayCard && r.A.Source.Card is MegaCrit.Sts2.Core.Models.CardModel c && FreeFirst.Contains(c.Id.Entry) && !c.EnergyCost.CostsX && c.EnergyCost.GetAmountToSpend() <= 0;
        if (_planned == null || Ranking[0].A.Verb != Verb.PlayCard || Free(Ranking[0]))
        {
            return false;
        }
        Ranked f = Ranking.Where(r => r.Turn >= TurnMin && Free(r) && r.P >= FreeMin).OrderByDescending(r => r.Turn).FirstOrDefault();
        if (f == null)
        {
            return false;
        }
        _more += $" | moved free from {ActionKey(run, Ranking[0].A)},{Ranking[0].P:0.00}";
        Ranking.Remove(f);
        Ranking.Insert(0, f);
        FreeMoved++;
        return true;
    }

    private const float FreeMin = 0.05f;

    internal static int FreeMoved;

    /// <summary>Several attacks on the same enemy are close: the strongest is starred first where the order does not matter.</summary>
    private static void StrongerFirst(RunState run)
    {
        Player me = Me(run);
        Ranked top = Ranking[0];
        if (me == null || top.A.Verb != Verb.PlayCard || top.A.Target.Kind != RefKind.Creature || top.A.Target.Creature is not { IsPlayer: false } foe
            || top.A.Source.Card is not MegaCrit.Sts2.Core.Models.CardModel star)
        {
            return;
        }
        // Played this turn as well: by the turn plan; without one, when the network finds them about equal.
        if (_planned != null && !_planned.Contains(star))
        {
            return;
        }
        var close = Ranking.Skip(1).Where(r => (_planned != null ? r.Turn >= TurnMin : Close(r)) && r.A.Verb == Verb.PlayCard && r.A.Target.Kind == RefKind.Creature && ReferenceEquals(r.A.Target.Creature, foe)
                                               && r.A.Source.Card is MegaCrit.Sts2.Core.Models.CardModel).ToList();
        if (close.Count == 0)
        {
            return;
        }
        var first = PlayOrder.First(me, foe, star, close.Select(r => (MegaCrit.Sts2.Core.Models.CardModel)r.A.Source.Card));
        if (ReferenceEquals(first, star))
        {
            return;
        }
        Ranked f = close.First(r => ReferenceEquals(r.A.Source.Card, first));
        _more += $" | moved stronger from {ActionKey(run, top.A)},{top.P:0.00}";
        Ranking.Remove(f);
        Ranking.Insert(0, f);
        OrderChanged++;
    }

    internal static Ranked Make(RunState run, LegalAction a) => new Ranked { Text = Describe(run, a), Key = KeyOf(run, a), P = 0, A = a };

    private static string _lastAdvice;
    private static int _adviceNo, _lastAdviceNo;

    /// <summary>
    /// One log line per answer that is shown, as it is shown (a repeated one is short: "same as #N"), with machine keys that match the game's own
    /// log lines for the local player's actions. What the player then did, and what was really on the screen: <see cref="Journal"/>.
    /// </summary>
    private static void LogAdvice(RunState run, Decision d)
    {
        try
        {
            string body = string.Join(" | ", Ranking.Take(3).Select(r => $"{ActionKey(run, r.A)} {r.P:0.00}"));
            if (Kind == DecisionKind.CardSelect && _selFrame?.Prompt is { } prompt)
            {
                body += $" | for {prompt.Kind}/{prompt.SourceModel?.Id.Entry ?? "-"} {prompt.ExpectMin}-{prompt.ExpectMax}";
            }
            if (TurnCards is { Count: > 0 })
            {
                body += " | turn " + string.Join(",", TurnList().Select(static t => $"{((CardModel)t.R.A.Source.Card).Id.Entry} {t.R.Turn:0.00}{(t.Copies > 1 ? " x" + t.Copies : "")}"));
            }
            body += _more;
            if (Kind == DecisionKind.CardSelect && Picks.Asked.Count > 0)
            {
                body += " | after " + string.Join("+", Picks.Asked.Select(static c => c.Id.Entry));
            }
            _adviceNo++;
            if (Kind != DecisionKind.CardSelect || Picks.Asked.Count == 0 || !Journal.Knows(OpenPrompt))
            {
                Journal.Advised(_adviceNo, Kind, Ranking.Select(r => (ActionKey(run, r.A), r.P)).ToList(), PlanKeys(), run, d);
            }
            if (body == _lastAdvice)
            {
                Log.Info($"[{Entry.Id}] advice #{_adviceNo} same as #{_lastAdviceNo}", 1);
                return;
            }
            _lastAdvice = body;
            _lastAdviceNo = _adviceNo;
            string win = float.IsNaN(WinRate.FrameRaw) ? "" : $" | win {WinRate.FrameRaw:0.0000} shown {WinRate.Now:0.000} floor {run.TotalFloor}";
            Log.Info($"[{Entry.Id}] advice #{_adviceNo} {Kind} seat {IndexOf(run, Me(run))} | {body}{win}", 1);
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] advice log failed: {e.Message}", 1);
        }
    }

    /// <summary>In a fight the cards of this turn, at a selection the cards to take.</summary>
    private static List<string> PlanKeys() => Kind == DecisionKind.Combat ? (TurnCards ?? new List<CardModel>()).Select(static c => "PLAY:" + c.Id).ToList()
        : Kind == DecisionKind.CardSelect ? Plan.Select(static c => "SELECT:" + c.Id).ToList() : new List<string>();

    internal static string ActionKey(RunState run, LegalAction a)
    {
        string tgt = a.Target.Kind == RefKind.Creature && a.Target.Creature != null ? "@" + (a.Target.Creature.CombatId?.ToString() ?? "?") : "";
        switch (a.Verb)
        {
            case Verb.PlayCard:
                return "PLAY:" + a.Source.Card?.Id + tgt;
            case Verb.EndTurn:
                return "END";
            case Verb.PickOfferCard:
                return "TAKE:" + a.Source.Card?.Id;
            case Verb.UsePotion:
            case Verb.DiscardPotion:
            {
                string id = a.Seat >= 0 && a.Seat < run.Players.Count && run.Players[a.Seat].GetPotionAtSlotIndex(a.Source.Index) is PotionModel pm ? pm.Id.ToString() : "?";
                return (a.Verb == Verb.UsePotion ? "POTION:" : "DROP:") + id + tgt;
            }
            case Verb.ChooseOption:
                switch (a.Source.Kind)
                {
                    case RefKind.EventOption:
                        return "OPTION:" + a.Source.EventOption?.TextKey;
                    case RefKind.RestOption:
                        return "REST:" + a.Source.RestOption?.OptionId + (a.Source.RestOption is MendRestSiteOption ? "@" + a.Aux : "");
                    case RefKind.ShopEntry:
                        return ShopKey(a.Source.ShopEntry);
                    case RefKind.Bundle:
                        return "BUNDLE:" + a.Source.Index + ":" + Windows.Key(a.Source.Object as IReadOnlyList<CardModel>);
                    case RefKind.Reward:
                        return "REWARD:" + a.Source.Index + ":" + Windows.Key(a.Source.Reward);
                    case RefKind.TreasureRelic:
                        return "RELIC:" + a.Source.Index + ":" + (a.Source.Relic?.Id.ToString() ?? "?");
                    default:
                        return "ALT:" + a.Source.Kind;
                }
            case Verb.Travel:
                return "MAP:" + a.Source.MapPoint?.coord.ToString().Replace(" ", "");
            case Verb.SelectCard:
                return "SELECT:" + a.Source.Card?.Id;
            default:
                return a.Verb.ToString().ToUpperInvariant();
        }
    }

    private static readonly Regex Tags = new Regex(@"\[[^\]]*\]");

    private static string Clean(string s) => Tags.Replace(s ?? "", "").Trim();

    internal static string Esc(string s) => (s ?? "").Replace("[", "[lb]");

    internal static string Name(Creature c)
    {
        if (c == null)
        {
            return "";
        }
        if (c.IsPlayer)
        {
            Player me = Me(RunManager.Instance?.State);
            return me != null && ReferenceEquals(me.Creature, c) ? T("自己") : Esc(c.Name);
        }
        return Esc(c.Name) + Place(c);
    }

    /// <summary>Several living enemies of one name: which one, from left to right as they stand on the screen.</summary>
    private static string Place(Creature c)
    {
        if (c.CombatState is not CombatState cs)
        {
            return "";
        }
        var same = cs.Enemies.Where(e => e.IsAlive && e.Name == c.Name).ToList();
        if (same.Count < 2)
        {
            return "";
        }
        var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
        var x = new Dictionary<Creature, float>(ReferenceEqualityComparer.Instance);
        foreach (Creature e in same)
        {
            var n = room?.GetCreatureNode(e);
            if (n == null || !GodotObject.IsInstanceValid(n))
            {
                return ""; // not on the screen (yet): no place rather than a wrong one
            }
            x[e] = n.GetGlobalTransformWithCanvas().Origin.X;
        }
        int i = same.OrderBy(e => x[e]).ToList().IndexOf(c);
        return Which(i, same.Count);
    }

    /// <summary>Which of several, counted from the left; "" when it is not among them.</summary>
    private static string Which(int i, int of) => i < 0 ? "" : of > 3 ? T("（左起第{0}个）", i + 1) : i == 0 ? T("（左）") : i == of - 1 ? T("（右）") : T("（中）");

    private static string MapPointText(RunState run, MegaCrit.Sts2.Core.Map.MapPoint p)
    {
        if (p == null)
        {
            return "?";
        }
        string type = p.PointType switch
        {
            MegaCrit.Sts2.Core.Map.MapPointType.Monster => T("普通战斗"),
            MegaCrit.Sts2.Core.Map.MapPointType.Elite => T("精英"),
            MegaCrit.Sts2.Core.Map.MapPointType.RestSite => T("休息处"),
            MegaCrit.Sts2.Core.Map.MapPointType.Shop => T("商店"),
            MegaCrit.Sts2.Core.Map.MapPointType.Treasure => T("宝箱"),
            MegaCrit.Sts2.Core.Map.MapPointType.Unknown => T("问号"),
            MegaCrit.Sts2.Core.Map.MapPointType.Boss => T("BOSS"),
            MegaCrit.Sts2.Core.Map.MapPointType.Ancient => T("先古之民"),
            _ => p.PointType.ToString(),
        };
        // Several points of one type: which one, left to right among the points that can be reached.
        var all = Travelable(run);
        if (all.Count(x => x.PointType == p.PointType) > 1)
        {
            type += Which(all.FindIndex(x => x.coord == p.coord), all.Count);
        }
        return type;
    }

    /// <summary>The same purchase for the log, in every language: "BUY:CARD.STRIKE(50)".</summary>
    internal static string ShopKey(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry e) => "BUY:" + (e switch
    {
        MegaCrit.Sts2.Core.Entities.Merchant.MerchantCardEntry c => c.CreationResult?.Card?.Id.ToString() ?? "CARD",
        MegaCrit.Sts2.Core.Entities.Merchant.MerchantRelicEntry r => r.Model?.Id.ToString() ?? "RELIC",
        MegaCrit.Sts2.Core.Entities.Merchant.MerchantPotionEntry p => p.Model?.Id.ToString() ?? "POTION",
        MegaCrit.Sts2.Core.Entities.Merchant.MerchantCardRemovalEntry => "REMOVAL",
        _ => "?",
    }) + "(" + (e?.Cost ?? 0) + ")";

    internal static string ShopText(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry e)
    {
        string what = e switch
        {
            MegaCrit.Sts2.Core.Entities.Merchant.MerchantCardEntry c => T("买 {0}", Esc(c.CreationResult?.Card?.Title ?? T("牌"))),
            MegaCrit.Sts2.Core.Entities.Merchant.MerchantRelicEntry r => T("买 {0}", Esc(Clean(r.Model?.Title?.GetFormattedText()))),
            MegaCrit.Sts2.Core.Entities.Merchant.MerchantPotionEntry pe => T("买 {0}", Esc(Clean(pe.Model?.Title?.GetFormattedText()))),
            MegaCrit.Sts2.Core.Entities.Merchant.MerchantCardRemovalEntry => T("删一张牌"),
            _ => e?.GetType().Name ?? "?",
        };
        return e == null ? what : T("{0}（{1} 金）", what, e.Cost);
    }

    /// <summary>
    /// The text of a ranked option as shown now. The network was taught with the order in which people play, so by "end the turn" it means "nothing worth
    /// playing now"; while a teammate can still act that reads "wait", so that nobody ends a turn too early.
    /// </summary>
    internal static bool Waiting(Ranked r) => r.A.Verb == Verb.EndTurn && TeammateToMove();

    internal static string TextOf(Ranked r) => (Waiting(r) ? T("先等队友，暂时不用出牌")
        : r.A.Target.Kind == RefKind.Creature && RunManager.Instance?.State is { } run ? Describe(run, r.A) : r.Text) + r.Apart; // left / right may have changed

    /// <summary>The same with the curse it brings, on a line of its own.</summary>
    internal static string TextWithCurse(Ranked r) => TextOf(r) + (r.Curse.Length == 0 ? "" : $"\n[color=#ff9a9a]{r.Curse}[/color]");

    private static bool TeammateToMove()
    {
        RunState run = RunManager.Instance?.State;
        CombatManager cm = CombatManager.Instance;
        Player me = Me(run);
        return run != null && me != null && cm?.IsInProgress == true
               && run.Players.Any(p => !ReferenceEquals(p, me) && p.Creature.IsAlive && !cm.IsPlayerReadyToEndTurn(p));
    }

    internal static string PotionName(PotionModel p) => Esc(Clean(p?.Title?.GetFormattedText()));

    private static readonly Regex Braces = new Regex(@"\{([^{}:]*)[^{}]*\}");

    /// <summary>The title as the game's own button shows it: the button fills in the event's variables ("接受这颗{Relic}") only when it is built,
    /// which can be after the advice. Done on a copy; a name the event does not know is left out instead of making the game log an error.</summary>
    private static string EventTitle(MegaCrit.Sts2.Core.Events.EventOption o)
    {
        if (o?.Title is not { } title)
        {
            return "";
        }
        string raw = title.GetRawText() ?? "";
        if (!raw.Contains('{'))
        {
            return title.GetFormattedText();
        }
        var copy = new MegaCrit.Sts2.Core.Localization.LocString(title.LocTable, title.LocEntryKey);
        copy.AddVariablesFrom(title);
        RunManager rm = RunManager.Instance;
        if (Me(rm?.State) is { } me && rm.EventSynchronizer?.GetEventForPlayer(me) is { } ev)
        {
            ev.DynamicVars.AddTo(copy);
        }
        bool known = Braces.Matches(raw).All(m => copy.Variables.ContainsKey(m.Groups[1].Value.Split('.')[0]));
        return known ? copy.GetFormattedText() : Braces.Replace(raw, "").Trim();
    }

    /// <summary>The potion's name as the game writes it, for a plain label (no markup).</summary>
    internal static string NameOf(PotionModel p) => p == null ? "?" : Clean(p.Title?.GetFormattedText());

    /// <summary>A legal action in words: "打击 → 小啃兽", "拿 痛击", "跳过", "休息", "药水 力量药水".</summary>
    internal static string Describe(RunState run, LegalAction a)
    {
        string target = a.Target.Kind == RefKind.Creature && a.Target.Creature != null ? " → " + Name(a.Target.Creature) : "";
        switch (a.Verb)
        {
            case Verb.PlayCard:
                return Esc(a.Source.Card?.Title ?? "?") + target;
            case Verb.EndTurn:
                return T("结束回合");
            case Verb.PickOfferCard:
                return T("拿 {0}", Esc(a.Source.Card?.Title ?? "?"));
            case Verb.UsePotion:
            case Verb.DiscardPotion:
            {
                string name = "?";
                if (a.Seat >= 0 && a.Seat < run.Players.Count && run.Players[a.Seat].GetPotionAtSlotIndex(a.Source.Index) is PotionModel pm)
                {
                    name = Esc(Clean(pm.Title?.GetFormattedText()));
                }
                return a.Verb == Verb.DiscardPotion ? T("丢掉药水 {0}", name) : T("药水 {0}", name) + target;
            }
            case Verb.ChooseOption:
                switch (a.Source.Kind)
                {
                    case RefKind.CardRewardAlt:
                        return Esc(Clean(a.Source.CardRewardAlt?.Title?.GetFormattedText()));
                    case RefKind.EventOption:
                        return Esc(Clean(EventTitle(a.Source.EventOption)));
                    case RefKind.ShopEntry:
                        return ShopText(a.Source.ShopEntry);
                    case RefKind.TreasureRelic:
                        return T("拿 {0}", Esc(Clean(a.Source.Relic?.Title?.GetFormattedText())));
                    case RefKind.Bundle:
                        return T("拿 {0}", string.Join(T("、"), (a.Source.Object as IReadOnlyList<CardModel> ?? Array.Empty<CardModel>()).Select(static c => Esc(c.Title))));
                    case RefKind.Reward:
                        return a.Source.Reward is MegaCrit.Sts2.Core.Rewards.PotionReward { Potion: null } or MegaCrit.Sts2.Core.Rewards.RelicReward { Relic: null } ? "?"
                            : Esc(Clean(a.Source.Reward?.Description?.GetFormattedText())); // the words on the button
                    case RefKind.RestOption:
                    {
                        string t = Esc(Clean(a.Source.RestOption?.Title?.GetFormattedText()));
                        if (a.Source.RestOption is MendRestSiteOption && a.Aux >= 0 && a.Aux < run.Players.Count)
                        {
                            t += " → " + Name(run.Players[a.Aux].Creature);
                        }
                        return t;
                    }
                    default:
                        return a.Source.Kind.ToString();
                }
            case Verb.Proceed:
                return a.Source.Kind == RefKind.None && Kind == DecisionKind.Shop ? T("不买了，离开") : T("离开");
            case Verb.Travel:
                return MapPointText(run, a.Source.MapPoint);
            case Verb.SelectCard:
            {
                string card = Esc(a.Source.Card?.Title ?? "?");
                return (_selFrame?.Prompt.Kind) switch
                {
                    CardSelectKind.HandDiscard => T("弃掉 {0}", card),
                    CardSelectKind.HandUpgrade or CardSelectKind.DeckUpgrade => T("升级 {0}", card),
                    CardSelectKind.DeckRemoval => T("删除 {0}", card),
                    CardSelectKind.DeckTransform => T("变化 {0}", card),
                    CardSelectKind.DeckEnchant => T("附魔 {0}", card),
                    _ => T("选 {0}", card),
                };
            }
            case Verb.Skip:
                return T("不选（跳过）");
            case Verb.ConfirmSelection:
                return T("确认");
            case Verb.Cancel:
                return T("取消");
            default:
                return a.Verb.ToString();
        }
    }
}

/// <summary>
/// Read-only observation of the card reward screen: which CardReward its buttons were generated for (needed by the
/// encoder: can skip / can reroll) and the screen instance. Two postfixes; each is installed on its own and skipped
/// when the game no longer has the method.
/// </summary>
internal static class CardRewardCapture
{
    internal static NCardRewardSelectionScreen Screen;
    private static readonly List<(CardReward Reward, IReadOnlyList<CardRewardAlternative> Alts)> Recent = new List<(CardReward, IReadOnlyList<CardRewardAlternative>)>();

    internal static void Install(Harmony h)
    {
        TryPatch(h, AccessTools.Method(typeof(CardRewardAlternative), nameof(CardRewardAlternative.Generate)), nameof(GeneratePostfix));
        TryPatch(h, AccessTools.Method(typeof(NCardRewardSelectionScreen), nameof(NCardRewardSelectionScreen.ShowScreen)), nameof(ShowPostfix));
    }

    private static void TryPatch(Harmony h, System.Reflection.MethodBase target, string postfix)
    {
        try
        {
            if (target == null)
            {
                Log.Warn($"[{Entry.Id}] {postfix}: the game method is gone; card reward advice is off.", 1);
                return;
            }
            h.Patch(target, postfix: new HarmonyMethod(typeof(CardRewardCapture), postfix));
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] {postfix} not installed ({e.Message}); card reward advice is off.", 1);
        }
    }

    private static void GeneratePostfix(CardReward cardReward, IReadOnlyList<CardRewardAlternative> __result) => Guard.Run("card reward", () =>
    {
        if (!Settings.Enabled || cardReward == null || __result == null)
        {
            return;
        }
        Recent.Add((cardReward, __result));
        if (Recent.Count > 16)
        {
            Recent.RemoveAt(0);
        }
    });

    private static void ShowPostfix(NCardRewardSelectionScreen __result) => Guard.Run("card reward screen", () =>
    {
        if (!Settings.Enabled)
        {
            return;
        }
        Screen = __result;
        Advisor.Clear();
    });

    /// <summary>The reward the screen shows: the one whose button list it got, else the one offering its cards.</summary>
    internal static CardReward RewardFor(IReadOnlyList<CardRewardAlternative> alts, IReadOnlyList<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> options)
    {
        for (int i = Recent.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(Recent[i].Alts, alts))
            {
                return Recent[i].Reward;
            }
        }
        for (int i = Recent.Count - 1; i >= 0; i--)
        {
            var cards = Recent[i].Reward._cards;
            if (cards != null && options != null && cards.Count == options.Count && cards.Select(c => c.Card).SequenceEqual(options.Select(o => o.Card)))
            {
                return Recent[i].Reward;
            }
        }
        return null;
    }
}

/// <summary>Read-only: the treasure chest's relic screen once its holders are laid out (for the markers above relics).</summary>
internal static class TreasureCapture
{
    internal static MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection Screen;

    /// <summary>The chest is open and its relics are on the screen.</summary>
    internal static bool Opened
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] // the checks without a screen answer this themselves
        get
        {
            static bool There(Godot.Control c) => c != null && GodotObject.IsInstanceValid(c) && c.IsVisibleInTree();
            if (!There(Screen) && MegaCrit.Sts2.Core.Nodes.NRun.Instance?.TreasureRoom is { _isRelicCollectionOpen: true } room && GodotObject.IsInstanceValid(room))
            {
                Screen = room._relicCollection; // opened while the mod was off
            }
            return There(Screen);
        }
    }

    internal static void Install(Harmony h)
    {
        try
        {
            var target = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection),
                nameof(MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection.InitializeRelics));
            if (target == null)
            {
                Log.Warn($"[{Entry.Id}] the treasure relic screen is gone; relic advice is shown in the panel only.", 1);
                return;
            }
            h.Patch(target, postfix: new HarmonyMethod(typeof(TreasureCapture), nameof(Postfix)));
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] treasure screen hook not installed ({e.Message}); relic advice is shown in the panel only.", 1);
        }
    }

    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicCollection __instance)
    {
        if (Settings.Enabled && !Guard.Off)
        {
            Screen = __instance;
        }
    }
}
