using System.Diagnostics;
using System.Globalization;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost;

namespace SpireCoach;

/// <summary>
/// What the player did, next to what was on the screen at that moment, in the game log; always on, because this log is the only record when somebody reports a problem.
/// One line per own action ("did ..."), per answer the player outran ("late ..."), per fight ("fight end: ...") and per run ("run end: ..."), in
/// solo games too (there the game itself does not log a player's actions). No names and no player ids. Observation only: the game's own objects are
/// read, and the two events it raises for every action and every choice at a rest site. "Other choices" are those for which a star was shown; a run the
/// players give up ends with "given_up" and the health of the moment before.
/// </summary>
internal static class Journal
{
    private static long Now => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    // ---- the shown answers -------------------------------------------------------------------------------------------

    private sealed class Advice
    {
        internal int No;
        internal DecisionKind Kind;
        internal List<(string Key, float P)> Rows;
        internal List<string> Plan;
        /// <summary>First and last time its star was drawn, for the board it was made for; 0: never.</summary>
        internal long First, Last;
        /// <summary>Outside fights: what the player chose, null while nothing is decided, "" when the choice is gone without one.</summary>
        internal Func<string> Done;
        internal long GoneMs;
        /// <summary>The card prompt it belongs to.</summary>
        internal object Prompt;
        /// <summary>The most stars that were on the screen at once.</summary>
        internal int Marks;
    }

    private static Advice _advice;                                        // the newest one
    private static Advice _drawn;                                         // on the screen in the last frame
    private static bool _old;                                             // ... dimmed
    private static readonly Dictionary<DecisionKind, Advice> Watched = new Dictionary<DecisionKind, Advice>();
    private static readonly Queue<(int Step, long Ms)> Questions = new Queue<(int, long)>();

    internal static void Asked(int step)
    {
        Questions.Enqueue((step, Now));
        while (Questions.Count > 8)
        {
            Questions.Dequeue();
        }
    }

    /// <summary>An answer is about to be drawn; the rows in the order of the screen, the starred one first.</summary>
    internal static void Advised(int no, DecisionKind kind, List<(string Key, float P)> rows, List<string> plan, RunState run, Decision d)
    {
        _advice = new Advice { No = no, Kind = kind, Rows = rows, Plan = plan, Prompt = kind == DecisionKind.CardSelect ? Advisor.OpenPrompt : null };
        if (kind == DecisionKind.Combat)
        {
            return;
        }
        if (Watched.TryGetValue(kind, out Advice before) && before.Rows[0].Key == rows[0].Key)
        {
            _advice.First = before.First; // the same star, only the numbers are new
            _advice.Last = before.Last;
        }
        _advice.Done = Result(kind, run, d);
        Watched[kind] = _advice;
    }

    /// <summary>This prompt has had its advice before the player picked anything: that is the plan he is measured by.</summary>
    internal static bool Knows(object prompt) => prompt != null && Watched.TryGetValue(DecisionKind.CardSelect, out Advice a) && ReferenceEquals(a.Prompt, prompt);

    /// <summary>The star of the newest answer has been put on another option (a line that wins from here).</summary>
    internal static void Moved(string key)
    {
        if (_advice?.Kind is not (DecisionKind.Combat or DecisionKind.CardSelect) || _advice.Rows.Count == 0 || _advice.Rows[0].Key == key)
        {
            return;
        }
        int i = _advice.Rows.FindIndex(r => r.Key == key);
        var row = i >= 0 ? _advice.Rows[i] : (key, 0f);
        if (i >= 0)
        {
            _advice.Rows.RemoveAt(i);
        }
        _advice.Rows.Insert(0, row);
        _advice.First = _advice.Last = 0;
    }

    /// <summary>A prompt for several cards: the picks after the first one are known now.</summary>
    internal static void Selection(List<string> plan)
    {
        if (_advice?.Kind == DecisionKind.CardSelect)
        {
            _advice.Plan = plan;
        }
    }

    /// <summary>At the end of every frame: is there a star, and is it dimmed?</summary>
    /// <summary>What the star stands on in a fight; "": no star, or one for another board.</summary>
    internal static string StarKey => _drawn is { Kind: DecisionKind.Combat, First: > 0 } && !_old ? _drawn.Rows[0].Key : "";

    internal static void Drawn(bool visible, bool old)
    {
        Advice a = visible && Advisor.Ranking.Count > 0 ? _advice : null;
        if (a != null && !old)
        {
            long now = Now;
            if (a.First == 0)
            {
                // The star has been on this option already: its age goes on, also through a dimmed moment.
                a.First = _drawn != null && _drawn.First != 0 && _drawn.Kind == a.Kind && _drawn.Rows[0].Key == a.Rows[0].Key ? _drawn.First : now;
            }
            a.Last = now;
            a.Marks = Math.Max(a.Marks, Hud.StarsShown);
        }
        _drawn = a;
        _old = old;
        if (Me() != null)
        {
            NotePotions();
        }
    }

    // ---- what the player does ----------------------------------------------------------------------------------------

    private static readonly List<WeakReference<GameAction>> Seen = new List<WeakReference<GameAction>>();
    private static readonly List<string> Potions = new List<string>(); // by slot: a potion has left its slot when its action begins
    private static RestSiteSynchronizer _rest;
    private static readonly Queue<(DecisionKind Kind, string Key)> Chosen = new Queue<(DecisionKind, string)>();
    private static bool _listening;

    private static Player Me() => Advisor.Me(RunManager.Instance?.State);

    /// <summary>First thing in every frame, before the advice of this frame is settled: what the player clicked since the last one was drawn.</summary>
    internal static void Tick(RunManager rm, Player me)
    {
        Clock(rm);
        if (!_listening)
        {
            _listening = true;
            Log.LogCallback += OnGameLog;
        }
        if (me == null || rm.ActionQueueSet == null) // the first run of a session is a saved one: the game writes the save first and makes its queues afterwards
        {
            Watched.Clear();
            _voted = default;
            return;
        }
        if (!ReferenceEquals(_rest, rm.RestSiteSynchronizer))
        {
            if (_rest != null)
            {
                _rest.AfterPlayerOptionChosen -= OnRest;
            }
            _rest = rm.RestSiteSynchronizer;
            if (_rest != null)
            {
                _rest.AfterPlayerOptionChosen += OnRest;
            }
        }
        foreach (var q in rm.ActionQueueSet._actionQueues)
        {
            if (q.ownerId == me.NetId)
            {
                foreach (GameAction a in q.actions)
                {
                    Own(a, me);
                }
            }
        }
        Shop(rm, me);
        while (Chosen.Count > 0)
        {
            (DecisionKind kind, string key) = Chosen.Dequeue();
            Watched.Remove(kind, out Advice a);
            Did(kind, key, a, me);
        }
        foreach (var (kind, a) in Watched.ToList())
        {
            string key = a.Done?.Invoke();
            if (key == null)
            {
                a.GoneMs = 0;
                continue;
            }
            if (key.Length == 0)
            {
                // The screen is gone: what was taken is reported a moment later, or nothing was.
                a.GoneMs = a.GoneMs == 0 ? Now : a.GoneMs;
                if (Now - a.GoneMs < 1500)
                {
                    continue;
                }
                key = "NOTHING";
            }
            Watched.Remove(kind);
            Did(kind, key, a, me);
        }
    }

    /// <summary>The mod rests: nothing is listened to and nothing noted any more. A fight that is on is not counted a second time when it goes on.</summary>
    internal static void Stop()
    {
        if (_listening)
        {
            _listening = false;
            Log.LogCallback -= OnGameLog;
        }
        if (_rest != null)
        {
            _rest.AfterPlayerOptionChosen -= OnRest;
            _rest = null;
        }
        _advice = _drawn = null;
        _voted = default;
        Watched.Clear();
        Questions.Clear();
        Chosen.Clear();
        Seen.Clear();
        Stock.Clear();
        _shop = null;
        _fight = null;
        _run = null;
        _me = null;
        _runId = "";
        _rested = true;
    }

    /// <summary>Also called by the game right before an action begins: a short one could come and go between two frames.</summary>
    internal static void Own(GameAction a, Player me)
    {
        if (a.OwnerId != me.NetId || Seen.Exists(w => w.TryGetTarget(out GameAction x) && ReferenceEquals(x, a)))
        {
            return;
        }
        Seen.Add(new WeakReference<GameAction>(a));
        if (Seen.Count > 16)
        {
            Seen.RemoveAt(0);
        }
        string key = a switch
        {
            PlayCardAction c => "PLAY:" + c.CardModelId + (c.TargetId is { } t ? "@" + t : ""),
            UsePotionAction u => "POTION:" + ((int)u.PotionIndex < Potions.Count ? Potions[(int)u.PotionIndex] : "?") + (u.TargetId is { } t ? "@" + t : ""),
            DiscardPotionGameAction p => "DROP:" + ((int)p._potionSlotIndex < Potions.Count ? Potions[(int)p._potionSlotIndex] : "?"),
            EndPlayerTurnAction => "END",
            UndoEndPlayerTurnAction => "UNDO",
            VoteForMapCoordAction { _destination: { } v } => "MAP:" + v.coord.ToString().Replace(" ", ""),
            _ => null,
        };
        if (key == null)
        {
            return;
        }
        if (a is VoteForMapCoordAction)
        {
            // With teammates the vote can be changed: the second one is for the same step and the same star.
            (int, int) step = (RunManager.Instance.State.CurrentActIndex, RunManager.Instance.State.TotalFloor);
            bool again = !Watched.Remove(DecisionKind.Map, out Advice map) && _voted.Step == step && _voted.Map != null;
            _voted = (step, map ?? (again ? _voted.Map : null));
            Did(DecisionKind.Map, key, _voted.Map, me, again);
        }
        else if (a is UsePotionAction or DiscardPotionGameAction && Windows.OpenRewards() != null)
        {
            Watched.Remove(DecisionKind.Reward, out Advice list); // room is made for a potion of the list
            Did(DecisionKind.Reward, key, list, me);
        }
        else if (a is UsePotionAction && me.Creature.CombatState == null && (FakeShop.Event(RunManager.Instance, me) != null || RunManager.Instance.State.CurrentRoom is MerchantRoom && key.Contains("FOUL_POTION")))
        {
            Watched.Remove(DecisionKind.Shop, out Advice shop); // thrown at a merchant: neither a purchase nor leaving
            Did(DecisionKind.Shop, key, shop, me);
        }
        else if (me.Creature.CombatState != null)
        {
            ReloadWatch.Clicked(a, key);
            Fought(key, me);
        }
    }

    private static ((int Act, int Floor) Step, Advice Map) _voted;

    private static void NotePotions()
    {
        Player me = Me();
        Potions.Clear();
        for (int i = 0; i < me.PotionSlots.Count; i++)
        {
            Potions.Add(me.GetPotionAtSlotIndex(i)?.Id.ToString() ?? "?");
        }
    }

    private static void OnRest(RestSiteOption o, bool success, ulong who) => Guard.Run("rest site", () =>
    {
        if (success && Me() is { } me && who == me.NetId)
        {
            Chosen.Enqueue((DecisionKind.Rest, "REST:" + o.OptionId));
        }
    });

    /// <summary>"Player N obtained CARD.X from card reward": the one line about an own choice the game writes in solo games as well.</summary>
    private static void OnGameLog(LogLevel level, string text, int skip)
    {
        const string From = " from card reward", Got = " obtained ";
        if (text == null || !text.EndsWith(From, StringComparison.Ordinal))
        {
            return;
        }
        Guard.Run("log line", () => FromLog(text, Got, From));
    }

    private static void FromLog(string text, string Got, string From)
    {
        int at = text.IndexOf(Got, StringComparison.Ordinal), who = text.LastIndexOf("Player ", at < 0 ? 0 : at, StringComparison.Ordinal);
        if (at > 0 && who >= 0 && Me() is { } me && text[(who + 7)..at] == me.NetId.ToString(CultureInfo.InvariantCulture))
        {
            Chosen.Enqueue((DecisionKind.CardReward, "TAKE:" + text[(at + Got.Length)..^From.Length]));
        }
    }

    /// <summary>How to find out what became of a decision outside a fight. Card rewards, rest sites, the map and the shop report themselves.</summary>
    private static Func<string> Result(DecisionKind kind, RunState run, Decision d)
    {
        RunManager rm = RunManager.Instance;
        Player me = Me();
        switch (kind)
        {
            case DecisionKind.CardReward:
            {
                NCardRewardSelectionScreen screen = CardRewardCapture.Screen;
                return () => ReferenceEquals(CardRewardCapture.Screen, screen) && Godot.GodotObject.IsInstanceValid(screen) && screen.IsInsideTree() ? null : "";
            }
            case DecisionKind.CardSelect when Advisor.OpenPrompt is { } prompt:
                return () => prompt.Task is not { IsCompleted: true } t ? null
                    : t.IsCompletedSuccessfully && Refused.Taken(t) is { Count: > 0 } taken ? "SELECT:" + string.Join("+", taken) : "NOTHING";
            case DecisionKind.Event:
            {
                var es = rm.EventSynchronizer;
                var ev = es?.GetEventForPlayer(me);
                var options = ev?.CurrentOptions.ToList();
                return () => options == null ? "" : options.Find(static o => o.WasChosen) is { } o ? "OPTION:" + o.TextKey
                    : es.IsShared && ReferenceEquals(es.GetEventForPlayer(me), ev) && es.GetPlayerVote(me) is { } v && v < options.Count ? "OPTION:" + options[(int)v].TextKey : null;
            }
            case DecisionKind.Bundle when Windows.OpenBundles() is { } bundles:
                return () => bundles.Choice is not { IsCompleted: true } choice ? null
                    : !choice.IsCompletedSuccessfully ? "NOTHING" // the run was left
                    : choice.Result.FirstOrDefault() is { } taken ? $"BUNDLE:{bundles.All.ToList().FindIndex(b => ReferenceEquals(b, taken))}:{Windows.Key(taken)}" : "SKIP";
            case DecisionKind.Reward when Windows.OpenRewards() is { } list:
            {
                var open = list.Set.Rewards.Where(static r => !r.SuccessfullySelected).ToList();
                return () => open.Find(static r => r.SuccessfullySelected) is { } took ? $"REWARD:{list.Set.Rewards.IndexOf(took)}:{Windows.Key(took)}" : Windows.Left(list) ? "" : null;
            }
            case DecisionKind.Treasure:
            {
                var trs = rm.TreasureRoomRelicSynchronizer;
                var relics = trs?.CurrentRelics?.ToList();
                return () => relics != null && trs.GetPlayerVote(me) is { voteReceived: true, index: { } i } && i >= 0 && i < relics.Count ? $"RELIC:{i}:{relics[i].Id}"
                    : trs.GetPlayerVote(me) is { voteReceived: true, index: null } ? "SKIP" : null;
            }
            default:
                return null;
        }
    }

    // ---- the shop: the game says nothing about purchases -------------------------------------------------------------

    private static readonly Dictionary<MerchantEntry, string> Stock = new Dictionary<MerchantEntry, string>(ReferenceEqualityComparer.Instance);
    private static object _shop;
    private static int _gold;

    private static void Shop(RunManager rm, Player me)
    {
        var inv = rm.State.CurrentRoom is MerchantRoom ? Versions.ShopOf(rm, me) : FakeShop.Event(rm, me)?.Inventory;
        if (!ReferenceEquals(inv, _shop))
        {
            if (_shop != null && Watched.Remove(DecisionKind.Shop, out Advice left))
            {
                Did(DecisionKind.Shop, "LEAVE", left, me);
            }
            _shop = inv;
            Stock.Clear();
            _gold = -1;
        }
        if (inv == null || (me.Gold == _gold && Versions.Entries(inv).All(static e => e.IsStocked == Stock.ContainsKey(e))))
        {
            return;
        }
        foreach (MerchantEntry e in Versions.Entries(inv))
        {
            string key = e.IsStocked ? Advisor.ShopKey(e) : null;
            if (Stock.TryGetValue(e, out string had) && me.Gold < _gold && (key == null || Goods(key) != Goods(had)))
            {
                Watched.Remove(DecisionKind.Shop, out Advice a);
                Did(DecisionKind.Shop, had, a, me);
            }
            if (key == null)
            {
                Stock.Remove(e);
            }
            else
            {
                Stock[e] = key;
            }
        }
        _gold = me.Gold;
    }

    /// <summary>Without the price, which can change with every purchase.</summary>
    private static string Goods(string key) => key.StartsWith("BUY:", StringComparison.Ordinal) && key.LastIndexOf('(') is var i and > 0 ? key[..i] : key;

    // ---- the lines ---------------------------------------------------------------------------------------------------

    internal static string Card(string key) => key.IndexOf('@') is var i and >= 0 ? key[..i] : key;

    /// <summary>Place and share of an option in the list: exactly it, or the same card on another target.</summary>
    internal static (int Rank, float P, bool Exact) Place(List<(string Key, float P)> rows, string key)
    {
        // Taking nothing has another name in every kind of choice.
        int i = rows.FindIndex(r => r.Key == key || (key is "NOTHING" or "LEAVE" && r.Key is "ALT:CardRewardAlt" or "SKIP" or "PROCEED" or "LEAVE" or "CANCEL" or "CONFIRMSELECTION"));
        if (i >= 0)
        {
            return (i + 1, rows[i].P, true);
        }
        i = rows.FindIndex(r => Card(r.Key) == Card(key) || Goods(r.Key) == Goods(key));
        return i >= 0 ? (i + 1, rows[i].P, false) : (0, 0, false);
    }

    private static string Num(float p) => p.ToString("0.00", CultureInfo.InvariantCulture);

    private static string RankText(List<(string Key, float P)> rows, string key)
    {
        var (rank, p, exact) = Place(rows, key);
        return rank == 0 ? "rank -" : $"rank {rank}, p {Num(p)}{(exact || Card(key) == key ? "" : ", other target")}";
    }

    private static string Where(RunState run) => $"act {run.CurrentActIndex + 1} floor {run.TotalFloor}";

    private static string Time => DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>A choice outside a fight. The star may have gone with its screen already: its age is that when it was last drawn.</summary>
    /// <param name="again">the same choice was made before, differently: written down, but counted once</param>
    private static void Did(DecisionKind kind, string key, Advice a, Player me, bool again = false)
    {
        bool star = a is { First: > 0 };
        // Card by card: two equal cards taken are two of the plan only when it names that card twice.
        List<string> open = a?.Plan.ToList() ?? new List<string>();
        string plan = open.Count < 2 ? "" : $" | of the plan {key.Replace("SELECT:", "").Split('+').Count(c => open.Remove("SELECT:" + c))} of {a.Plan.Count}";
        string wanted = kind != DecisionKind.CardSelect || a == null ? "" : $" | plan {(a.Plan.Count == 0 ? "none" : string.Join("+", a.Plan).Replace("SELECT:", ""))}, stars {a.Marks}";
        Log.Info($"[{Entry.Id}] did {kind} {key} | {(a == null ? "rank -" : RankText(a.Rows, key))} | " +
                 (star ? $"star #{a.No} {a.Rows[0].Key}, p {Num(a.Rows[0].P)}, {a.Last - a.First} ms" : kind == DecisionKind.Map && Advisor.Travelable(RunManager.Instance.State).Count < 2 ? "one way, no star" : "star none") + $"{plan} | {Where(RunManager.Instance.State)} | {Time}{wanted}", 1);
        if (star && !again && Stat() is { } s) // a way without a fork, a window without advice: there was nothing to follow
        {
            s.Choices++;
            s.ChoicesStarred += Place(a.Rows, key).Rank == 1 ? 1 : 0;
        }
    }

    /// <summary>How often the star on this card (or potion) was passed over in this turn.</summary>
    internal static int Passed(string key) => PassedNow.TryGetValue(Card(key), out int n) ? n : 0;

    private static readonly Dictionary<string, int> PassedNow = new Dictionary<string, int>();
    private static object _turnFight;
    private static int _turn;
    /// <summary>A star that has just appeared cannot have been passed over: the hand was already moving.</summary>
    private const long SeenMs = 400;
    private static (string Key, long Ms) _lastOwn = ("", 0);

    private static void Fought(string key, Player me)
    {
        NewTurn(me);
        long now = Now;
        _lastOwn = (key, now);
        Advice a = _drawn is { Kind: DecisionKind.Combat } ? _drawn : null;
        long age = a == null || a.First == 0 ? 0 : now - a.First;
        bool valid = a != null && !_old && a.First != 0;
        bool step = key != "UNDO" && !key.StartsWith("DROP:", StringComparison.Ordinal);
        string starKey = a == null ? "" : Card(a.Rows[0].Key);
        bool same = a != null && starKey == Card(key), plan = same || (a != null && a.Plan.Contains(Card(key)));
        int passed = a == null ? 0 : Passed(starKey);
        Log.Info($"[{Entry.Id}] did Combat {key} | {(a == null ? "rank -" : RankText(a.Rows, key))} | " +
                 (a == null ? "star none" : $"star #{a.No} {a.Rows[0].Key}, p {Num(a.Rows[0].P)}, {age} ms{(_old ? ", old" : "")}") +
                 (a == null ? "" : $" | plan {(plan ? "yes" : "no")} | passed {passed}") +
                 $" | {Where(RunManager.Instance.State)} turn {_turn} try {_fight?.Try ?? 1} | {Time}", 1);
        if (!step)
        {
            return;
        }
        if (_fight != null)
        {
            _fight.Steps++;
            _fight.Followed += same ? 1 : 0;
            _fight.InPlan += plan ? 1 : 0;
        }
        Stats s = Stat();
        if (s != null)
        {
            s.Steps++;
            s.NoStar += a == null ? 1 : 0;
            s.OldStar += a != null && !valid ? 1 : 0;
            s.Followed += valid && same ? 1 : 0;
            s.InPlan += valid && plan ? 1 : 0;
            if (valid && age >= 1000)
            {
                s.Long++;
                s.LongPlan += plan ? 1 : 0;
            }
        }
        if (valid && !same && age >= SeenMs)
        {
            PassedNow[starKey] = passed + 1;
            if (s != null && passed >= 1)
            {
                s.Nagged++;
            }
        }
    }

    private static void NewTurn(Player me)
    {
        object fight = me.Creature.CombatState;
        int turn = me.PlayerCombatState?.TurnNumber ?? 0;
        if (!ReferenceEquals(fight, _turnFight) || turn != _turn)
        {
            _turnFight = fight;
            _turn = turn;
            PassedNow.Clear();
        }
    }

    /// <summary>An answer came for a question that is no longer open. When the player had acted meanwhile the line shows what the star would have said:
    /// these are the moves made without having seen it. (A question replaced because a teammate acted is only counted.)</summary>
    internal static void Late(int step, DecisionKind kind, List<(string Key, float P)> rows, List<string> turn)
    {
        long asked = Questions.Where(q => q.Step == step).Select(static q => q.Ms).DefaultIfEmpty(0).First();
        Stats s = Stat();
        if (kind != DecisionKind.Combat || rows.Count == 0 || asked == 0 || _lastOwn.Ms < asked)
        {
            if (s != null)
            {
                s.Replaced++;
            }
            return;
        }
        bool plan = Card(rows[0].Key) == Card(_lastOwn.Key) || turn.Contains(Card(_lastOwn.Key));
        Log.Info($"[{Entry.Id}] late {kind} {Now - asked} ms after the question, {Now - _lastOwn.Ms} ms after {_lastOwn.Key} ({RankText(rows, _lastOwn.Key)}, plan {(plan ? "yes" : "no")}) | " +
                 string.Join(" | ", rows.Take(3).Select(static r => $"{r.Key} {Num(r.P)}")), 1);
        if (s != null)
        {
            s.Late++;
            s.LatePlan += plan ? 1 : 0;
        }
    }

    // ---- fights and runs ---------------------------------------------------------------------------------------------

    private sealed class Fight
    {
        internal object State;
        internal RunState Run;
        internal string Where, Type, Id;
        internal int Try, Turn, Steps, Followed, InPlan;
        internal bool Dead;
        internal readonly List<(Player P, string Name, FightHealth Hp)> Players = new List<(Player, string, FightHealth)>();
    }

    /// <summary>The numbers of one run in this session of the game; a reload goes on with them.</summary>
    private sealed class Stats
    {
        internal int Steps, NoStar, OldStar, Followed, InPlan, Nagged, Long, LongPlan, Late, LatePlan, Replaced, Choices, ChoicesStarred;
        internal int Fights, FightsLost, Reloads, Damage, Big, BigFirst;
        internal long Ms, HiddenMs;
        internal bool Ended;
    }

    private static readonly Dictionary<string, Stats> All = new Dictionary<string, Stats>();
    private static Fight _fight;
    private static bool _rested; // the mod was off, and the fight that is on may have been counted before
    private static RunState _run;
    private static string _runId = "";
    private static Player _me; // of the run above: the game forgets who the local player was with the run
    private static long _clock;

    private static Stats Stat() => _runId.Length > 0 && All.TryGetValue(_runId, out Stats s) ? s : null;

    private static void Clock(RunManager rm)
    {
        long now = Now, dt = Math.Min(1000, now - _clock);
        _clock = now;
        if (rm?.State != null && Stat() is { } s)
        {
            s.Ms += dt;
            s.HiddenMs += Settings.Show ? 0 : dt;
        }
    }

    /// <summary>Once per frame: did a fight or a run begin or end?</summary>
    internal static void Games(RunManager rm, RunState run, Player me)
    {
        object state = me != null && CombatManager.Instance?.IsInProgress == true ? me.Creature.CombatState : null;
        if (_fight != null && !ReferenceEquals(state, _fight.State))
        {
            FightOver(run);
        }
        _rested &= state != null;
        if (!ReferenceEquals(run, _run))
        {
            if (_run != null && Stat() is { Ended: false } left)
            {
                RunLine("left", left); // to the menu, or loaded again: the numbers go on when it is continued
            }
            _run = run;
            _runId = run == null || me == null ? "" : Advisor.RunId(run);
        }
        if (run == null || me == null)
        {
            return;
        }
        if (_runId.Length == 0)
        {
            _runId = Advisor.RunId(run);
        }
        if (!All.TryGetValue(_runId, out Stats s))
        {
            All[_runId] = s = new Stats();
        }
        _me = me;
        if (state != null && _fight == null && !run.IsGameOver) // a run that is over keeps its last fight until the menu is there: no second try
        {
            Begin(state, run, me);
        }
        if (_fight is { } f)
        {
            f.Turn = Math.Max(f.Turn, me.PlayerCombatState?.TurnNumber ?? 0);
            bool dead = true;
            foreach (var p in f.Players)
            {
                p.Hp.Now(p.P.Creature.CurrentHp, rm.IsAbandoned);
                dead &= p.Hp.Last <= 0;
            }
            f.Dead |= dead;
        }
        if (!s.Ended && ((rm.WinTime > 0 && _fight == null) || run.IsGameOver)) // the time of the win is set before the last fight is quite over
        {
            if (_fight != null && run.IsGameOver)
            {
                FightOver(run);
            }
            RunLine(rm.WinTime > 0 ? "won" : rm.IsAbandoned ? "given_up" : "lost", s);
            s.Ended = true;
        }
    }

    private static void Begin(object state, RunState run, Player me)
    {
        string id = Advisor.FightId(run);
        RunMemory.Run memory = RunMemory.Of(_runId);
        memory.At(run.TotalFloor);
        int n = memory.Tries[(run.TotalFloor, id)] = (memory.Tries.TryGetValue((run.TotalFloor, id), out int before) ? before : 0) + (_rested && before > 0 ? 0 : 1);
        RunMemory.Save();
        _fight = new Fight { State = state, Run = run, Try = n, Id = id, Where = Where(run), Type = (run.CurrentRoom as CombatRoom)?.RoomType.ToString() ?? "-" };
        int mate = 0;
        foreach (Player p in run.Players)
        {
            _fight.Players.Add((p, (ReferenceEquals(p, me) ? "me " : $"mate{++mate} ") + p.Character.Id.Entry, new FightHealth(p.Creature.CurrentHp)));
        }
    }

    private static void FightOver(RunState run)
    {
        Fight f = _fight;
        _fight = null;
        // The last blow and the end of the fight come in one frame: read the health once more. Less only: healing after a won fight does not count.
        // A run that was given up: the game has set everybody's health to 0; the real one is that of the moment before.
        bool here = ReferenceEquals(run, f.Run), given = here && !f.Dead && RunManager.Instance.IsAbandoned, dead = f.Players.Count > 0;
        foreach (var p in f.Players)
        {
            int hp = p.P.Creature.CurrentHp;
            p.Hp.Now(hp, given, end: true);
            dead &= (given ? p.Hp.Last : hp) <= 0;
        }
        f.Dead |= dead;
        // Another run object, or none: the player went to the menu or loaded the run again. Whoever is dead then had lost the fight before.
        string how = FightHealth.How(given, f.Dead, here);
        Log.Info($"[{Entry.Id}] fight end: {f.Id} {f.Type} {f.Where} try {f.Try} {how} | turns {f.Turn} | " +
                 string.Join(" | ", f.Players.Select(static p => $"{p.Name} hp {p.Hp.Start}>{p.Hp.Last} lost {p.Hp.Lost}")) +
                 $" | own actions {f.Steps}, the star {f.Followed}, in the plan {f.InPlan} | {Time}", 1);
        if (Stat() is { } s)
        {
            s.Fights += how == "won" ? 1 : 0;
            s.FightsLost += how == "lost" ? 1 : 0;
            s.Reloads += how == "left" ? 1 : 0;
            int mine = f.Players.FindIndex(static p => p.Name.StartsWith("me ", StringComparison.Ordinal));
            s.Damage += how == "won" && mine >= 0 ? f.Players[mine].Hp.Lost : 0;
            if (how == "won" && f.Type is "Boss" or "Elite")
            {
                s.Big++;
                s.BigFirst += f.Try == 1 ? 1 : 0;
            }
        }
    }

    private static string Share(int n, int of) => of == 0 ? "-" : $"{(100.0 * n / of).ToString("0.0", CultureInfo.InvariantCulture)} %";

    /// <summary>The sums of a fight or a run: actions without a star, with an old star, on the star, in the plan.</summary>
    private static string Text(Stats s) =>
        $"own actions {s.Steps}: without star {Share(s.NoStar, s.Steps)}, old star {Share(s.OldStar, s.Steps)}, the star {Share(s.Followed, s.Steps)}, in the plan {Share(s.InPlan, s.Steps)}; " +
        $"passed over again {Share(s.Nagged, s.Steps)}; in the plan with the star seen 1 s {Share(s.LongPlan, s.Long)} of {s.Long}, before the answer {Share(s.LatePlan, s.Late)} of {s.Late}; " +
        $"other choices {s.Choices}, the star {Share(s.ChoicesStarred, s.Choices)}";

    /// <summary>For the periodic line: a game that is simply closed has no other.</summary>
    internal static string Numbers() => Stat() is { } s ? Text(s) : "no run";

    private static void RunLine(string how, Stats s)
    {
        RunState run = _run;
        int mate = 0;
        Player me = _me;
        Log.Info($"[{Entry.Id}] run end: {how} {Where(run)} ascension {run.AscensionLevel} | " +
                 string.Join(", ", run.Players.Select(p => (ReferenceEquals(p, me) ? "me " : $"mate{++mate} ") + p.Character.Id.Entry)) +
                 $" | advisor {Entry.Version}, network {Brain.Network}, cards {(Settings.DeckByPoints ? "points" : "winners")}{(Settings.SecondMark ? ", second mark" : "")}, " +
                 $"off: {string.Join(" ", Settings.KindFeatures.Concat(Settings.ViewFeatures).Where(static f => !f.On).Select(static f => f.Key))} | " +
                 $"minutes {s.Ms / 60000}, hidden {s.HiddenMs / 60000} | " +
                 $"fights won {s.Fights}, lost {s.FightsLost}, left {s.Reloads}, damage to me per won fight {(s.Fights == 0 ? "-" : ((double)s.Damage / s.Fights).ToString("0.0", CultureInfo.InvariantCulture))}, " +
                 $"elites and bosses won {s.Big}, at the first try {s.BigFirst} | {Text(s)} | {Time}", 1);
    }
}
