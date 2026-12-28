using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>One player's state as the team panel shows it (read from the game; nothing is changed).</summary>
internal sealed class SeatStatus
{
    internal Player P;
    internal string Who = "";
    internal string Character = "";
    internal bool Me;
    internal bool Alive;
    internal int Hp, MaxHp, Block;
    internal int Incoming = -1; // this enemy turn's attack damage against this player (before block); -1 out of combat
    internal bool UnknownIncoming;
    internal int Energy, MaxEnergy, Hand;
    internal bool Ended;
    internal int Gold, Deck, Potions, PotionSlots, Relics;
    internal readonly List<(string Name, int Amount, bool Debuff)> Powers = new List<(string, int, bool)>();

    // Deeper data: piles and hand in combat, deck make-up and potions out of it, the training calculator's turn numbers.
    internal int Draw, Discard, Exhaust;
    internal readonly List<string> HandCards = new List<string>();
    internal int Attacks, Skills, PowerCards, Curses, Upgraded;
    internal readonly List<string> PotionNames = new List<string>();
    internal SeatCalc Calc;

    /// <summary>HP lost if this player ends the turn now, end-of-turn effects included; -1: not certain, then nothing is said.
    /// Compared with what really happened in whole fights.</summary>
    internal int Loss => Calc != null && !Calc.Unknown && Certain ? Calc.LossNow : -1;
    /// <summary>False with an effect on this player that the calculation was seen to get wrong.</summary>
    internal bool Certain = true;
    /// <summary>Would die: how much more block saves this player; 0: block alone does not.</summary>
    internal int BlockMissing => Loss < Hp ? 0 : KillCheck.BlockMissing(P, Hp, Block, Calc.Incoming, Calc.EndBlock, Calc.EndDmg, Calc.EndLoss, Calc.LossNow);
}

/// <summary>One enemy as the board shows it: HP, block, this turn's intents, powers.</summary>
internal sealed class FoeStatus
{
    internal Creature C;
    internal string Name = "";
    internal int Hp, MaxHp, Block;
    internal readonly List<string> Intents = new List<string>();
    internal readonly List<(string Name, int Amount, bool Debuff)> Powers = new List<(string, int, bool)>();
    /// <summary>Who can kill it now, and with which cards: only sequences that are certain (<see cref="KillCheck"/>).</summary>
    internal readonly List<(Player Who, string Cards)> Kills = new List<(Player, string)>();
}

/// <summary>
/// The team panel's data: every player's HP / block / energy / hand, the damage the enemies' shown intents will deal
/// to each of them (AttackIntent.GetSingleDamage against that player, as the game computes it for its own client),
/// and short warnings. Refreshed at most every 0.3 s.
/// </summary>
internal static class Team
{
    internal static readonly List<SeatStatus> Seats = new List<SeatStatus>();
    internal static readonly List<FoeStatus> Foes = new List<FoeStatus>();
    internal static bool InCombat;
    private static long _nextMs;
    private static readonly Dictionary<ulong, string> Names = new Dictionary<ulong, string>();
    private static readonly Creature[] NoCreatures = Array.Empty<Creature>();

    internal static void Refresh(long now, bool force = false)
    {
        KillTick();
        CalcTick(now);
        if (now < _nextMs && !force)
        {
            return;
        }
        _nextMs = now + 300;
        Seats.Clear();
        RunState run = RunManager.Instance?.State;
        if (run == null || run.Players.Count == 0)
        {
            return;
        }
        Player me = Advisor.Me(run);
        if (me == null)
        {
            return; // the local player is not known yet
        }
        CombatManager cm = CombatManager.Instance;
        InCombat = cm?.IsInProgress == true;
        IReadOnlyList<Creature> enemies = InCombat && run.Players[0].Creature.CombatState is CombatState cs ? cs.Enemies : null;
        Foes.Clear();
        if (enemies != null)
        {
            foreach (Creature e in enemies)
            {
                if (e != null && e.IsAlive)
                {
                    Foes.Add(ReadFoe(e, me));
                }
            }
        }
        int mate = 0;
        foreach (Player p in run.Players)
        {
            Creature c = p.Creature;
            var s = new SeatStatus
            {
                P = p,
                Me = ReferenceEquals(p, me),
                Alive = c.IsAlive,
                Hp = c.CurrentHp,
                MaxHp = c.MaxHp,
                Block = c.Block,
                Character = Advisor.Esc(Clean(p.Character?.Title?.GetFormattedText()) is { Length: > 0 } t ? t : c.Name),
                Gold = p.Gold,
                Deck = p.Deck?.Cards.Count ?? 0,
                Potions = p.Potions?.Count() ?? 0,
                PotionSlots = p.MaxPotionCount,
                Relics = p.Relics?.Count ?? 0,
            };
            s.Who = s.Me ? T("你") : PlayerName(p, ++mate);
            var pcs = p.PlayerCombatState;
            if (InCombat && pcs != null)
            {
                s.Energy = pcs.Energy;
                s.MaxEnergy = pcs.MaxEnergy;
                s.Hand = pcs.Hand.Cards.Count;
                s.Ended = cm.IsPlayerReadyToEndTurn(p);
                if (enemies != null && s.Alive)
                {
                    s.Incoming = IncomingDamage(p, enemies, out s.UnknownIncoming);
                }
                s.Draw = pcs.DrawPile.Cards.Count;
                s.Discard = pcs.DiscardPile.Cards.Count;
                s.Exhaust = pcs.ExhaustPile.Cards.Count;
                foreach (CardModel card in pcs.Hand.Cards)
                {
                    s.HandCards.Add(Advisor.Esc(card.Title));
                }
                if (s.Alive && CalcOf(run, p) is { } sc)
                {
                    s.Calc = sc;
                    s.Certain = KillCheck.LossCertain(p);
                }
            }
            if (p.Deck != null)
            {
                foreach (CardModel card in p.Deck.Cards)
                {
                    switch (card.Type)
                    {
                        case MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack: s.Attacks++; break;
                        case MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill: s.Skills++; break;
                        case MegaCrit.Sts2.Core.Entities.Cards.CardType.Power: s.PowerCards++; break;
                        case MegaCrit.Sts2.Core.Entities.Cards.CardType.Curse:
                        case MegaCrit.Sts2.Core.Entities.Cards.CardType.Status: s.Curses++; break;
                    }
                    if (card.IsUpgraded)
                    {
                        s.Upgraded++;
                    }
                }
            }
            if (p.Potions != null)
            {
                foreach (PotionModel pm in p.Potions)
                {
                    if (pm != null)
                    {
                        s.PotionNames.Add(Advisor.Esc(Clean(pm.Title?.GetFormattedText())));
                    }
                }
            }
            if (c.Powers != null)
            {
                foreach (PowerModel pw in c.Powers)
                {
                    try
                    {
                        if (!pw.IsVisible)
                        {
                            continue;
                        }
                        string name = Clean(pw.Title?.GetFormattedText());
                        if (name.Length > 0)
                        {
                            s.Powers.Add((Advisor.Esc(name), pw.DisplayAmount, pw.Type == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff));
                        }
                    }
                    catch
                    {
                        // a power whose text cannot be formatted here: left out
                    }
                }
            }
            Seats.Add(s);
        }
    }

    /// <summary>The numbers of one player, and what they were worked out for.</summary>
    private sealed class Known
    {
        internal SeatCalc Calc;
        internal long Fight = long.MinValue; // the state of the whole fight: another one means that they are worked out anew
        internal long Board; // what these numbers themselves depend on: while it is the same they may still be shown
        internal long NextMs;
        internal int Tries;
    }

    private static readonly Known[] Calcs = { new Known(), new Known(), new Known(), new Known() };
    private static int _seat; // whose turn it is to be worked out
    private static long _state = long.MinValue; // the state of the fight that is being worked out
    private static int _calcErrors;
    private const int MostTries = 15; // frames: a question takes one to three of them

    /// <summary>
    /// The numbers of the next player's turn, a piece in every frame. They wait while the main question is being built and while cards are being carried out: the
    /// advice comes first, and a fight in the middle of an action has no numbers. The player at this computer comes first.
    /// </summary>
    private static void CalcTick(long now)
    {
        RunManager rm = RunManager.Instance;
        CombatManager cm = CombatManager.Instance;
        if (rm?.State is not { } run || cm?.IsInProgress != true || Advisor.Me(run) is not { } me)
        {
            foreach (Known k in Calcs)
            {
                (k.Calc, k.Fight) = (null, long.MinValue);
            }
            return;
        }
        bool waiting = Between.QueueBusy(cm, rm); // a teammate is choosing cards: the state holds still for a while
        if (Advisor.Busy || !Brain.Connected || (waiting && !Between.AtRest(cm, rm)))
        {
            return;
        }
        long fight = Advisor.CombatSignature(run);
        int seats = Math.Min(run.Players.Count, Calcs.Length), mine = Advisor.IndexOf(run, me);
        bool Open(int i) => Calcs[i].Fight != fight && now >= Calcs[i].NextMs && run.Players[i].Creature.IsAlive;
        if (fight != _state)
        {
            _state = fight;
            foreach (Known k in Calcs)
            {
                k.Tries = 0;
            }
        }
        bool halfDone = _seat < seats && Open(_seat) && Calcs[_seat].Tries > 0; // his numbers are finished first
        if (mine >= 0 && Open(mine) && !halfDone)
        {
            _seat = mine;
        }
        else if (!halfDone)
        {
            _seat = Enumerable.Range(0, seats).FirstOrDefault(Open, -1);
            if (_seat < 0)
            {
                _seat = 0;
                return;
            }
        }
        Player p = run.Players[_seat];
        Known known = Calcs[_seat];
        try
        {
            bool ended = cm.IsPlayerReadyToEndTurn(p); // he can still die while the others play
            Obs.CalcFor(rm, _seat, p.Creature, between: waiting, ended: ended);
            SeatCalc last = Obs.LastCalc(_seat, out long of);
            if (of == fight) // finished; without numbers when he has no move any more
            {
                (known.Calc, known.Fight, known.Board, known.Tries) = (last, fight, Advisor.BoardSignature(run, p), 0);
            }
            else if (++known.Tries >= MostTries)
            {
                (known.Tries, known.NextMs) = (0, now + 300); // it is not his move: nothing to work out yet, the others are next
            }
        }
        catch (Exception e)
        {
            known.NextMs = now + 1000;
            if (_calcErrors++ < 3)
            {
                MegaCrit.Sts2.Core.Logging.Log.Warn($"[{Entry.Id}] turn calculation for seat {_seat} failed: {e.Message}", 1);
            }
        }
    }

    /// <summary>Only numbers that still hold: the player himself, his cards and the enemies are as they were.</summary>
    private static SeatCalc CalcOf(RunState run, Player p) =>
        Advisor.IndexOf(run, p) is >= 0 and < 4 and var i && Calcs[i].Calc is { } c && Calcs[i].Board == Advisor.BoardSignature(run, p) ? c : null;

    /// <summary>The Steam (platform) name the game's own player list shows, else "队友N".</summary>
    private static string PlayerName(Player p, int mate)
    {
        if (Names.TryGetValue(p.NetId, out string n))
        {
            return n;
        }
        n = "";
        try
        {
            var ns = RunManager.Instance?.NetService;
            if (ns != null)
            {
                n = MegaCrit.Sts2.Core.Platform.PlatformUtil.GetPlayerNameRaw(ns.Platform, p.NetId) ?? "";
            }
        }
        catch
        {
            n = "";
        }
        n = n.Trim();
        if (n.Length == 0 || n.All(char.IsDigit))
        {
            return T("队友{0}", mate); // no platform name (yet): numbered by seat, not remembered
        }
        if (n.Length > 8)
        {
            n = n.Substring(0, 8) + "…";
        }
        n = Advisor.Esc(n);
        Names[p.NetId] = n;
        return n;
    }

    /// <summary>
    /// The attack damage the living enemies' shown intents deal to <paramref name="p"/> this enemy turn (hits x damage,
    /// each enemy's attack hits every player, as training's incoming-damage calculation assumes). The game computes an
    /// intent's damage against the local player (LocalContext), so the local id is set to this player for the call and
    /// restored after it.
    /// </summary>
    private static int IncomingDamage(Player p, IReadOnlyList<Creature> enemies, out bool unknown)
    {
        unknown = false;
        int total = 0;
        ulong? saved = LocalContext.NetId;
        try
        {
            LocalContext.NetId = p.NetId;
            foreach (Creature e in enemies)
            {
                if (!e.IsAlive || e.Monster?.NextMove?.Intents is not { } intents)
                {
                    continue;
                }
                foreach (AbstractIntent it in intents)
                {
                    if (it is AttackIntent atk)
                    {
                        total += Math.Max(0, atk.GetSingleDamage(NoCreatures, e)) * Math.Max(1, atk.Repeats);
                    }
                    else if (it.IntentType == IntentType.Hidden || it.IntentType == IntentType.Unknown)
                    {
                        unknown = true;
                    }
                }
            }
        }
        catch
        {
            unknown = true;
        }
        finally
        {
            LocalContext.NetId = saved;
        }
        return total;
    }

    /// <summary>
    /// The one short line at the top right, readable at a glance: who dies ("差 8 格挡"), else what the player loses ("掉 14 血"),
    /// else "安全". "" when it is not certain or the player has nothing left to decide.
    /// </summary>
    internal static string Line()
    {
        SeatStatus me = Seats.FirstOrDefault(s => s.Me);
        int turn = me?.P.PlayerCombatState?.TurnNumber ?? 0;
        if (!InCombat || me == null || !me.Alive || me.Ended || turn != _saidIn)
        {
            (_said, _saidIn) = ("", turn);
        }
        if (!InCombat || me == null || !me.Alive || me.Ended)
        {
            return "";
        }
        if (me.Calc == null)
        {
            // Somebody's card is being carried out: the numbers are for the board before. What was said stays, pale like the star.
            return _said.Length == 0 ? "" : $"[color=#8c8c94]{_said}[/color]";
        }
        _said = "";
        SeatStatus dying = me.Loss >= me.Hp ? me : Seats.Where(s => s.Alive && s.Loss >= s.Hp).OrderByDescending(s => s.Loss - s.Hp).FirstOrDefault();
        if (dying != null)
        {
            string text = dying.BlockMissing > 0 ? dying.Me ? T("差 {0} 格挡", dying.BlockMissing) : T("{0} 差 {1} 格挡", dying.Who, dying.BlockMissing) : dying.Me ? T("你会死") : T("{0} 会死", dying.Who);
            _said = text;
            return $"[color=#ff6b6b]{text}[/color]";
        }
        if (me.Loss < 0)
        {
            return "";
        }
        _said = me.Loss == 0 ? T("安全") : T("掉 {0} 血", me.Loss);
        return $"[color={(me.Loss == 0 ? "#7ee07e" : me.Loss * 100 >= me.Hp * 40 ? "#ffb15a" : "#e0c080")}]{_said}[/color]";
    }

    private static string _said = "";
    private static int _saidIn;

    private static readonly System.Text.RegularExpressions.Regex Tags = new System.Text.RegularExpressions.Regex(@"\[[^\]]*\]");

    private static FoeStatus ReadFoe(Creature e, Player me)
    {
        var f = new FoeStatus { C = e, Name = Advisor.Name(e), Hp = e.CurrentHp, MaxHp = e.MaxHp, Block = e.Block };
        ulong? saved = LocalContext.NetId;
        try
        {
            LocalContext.NetId = me.NetId; // attack numbers as the game shows them to this player
            if (e.Monster?.NextMove?.Intents is { } intents)
            {
                foreach (AbstractIntent it in intents)
                {
                    f.Intents.Add(it is AttackIntent atk
                        ? T("攻击 {0}", Math.Max(0, atk.GetSingleDamage(NoCreatures, e)) + (atk.Repeats > 1 ? "×" + atk.Repeats : ""))
                        : IntentName(it.IntentType));
                }
            }
        }
        catch
        {
            f.Intents.Add(T("未知"));
        }
        finally
        {
            LocalContext.NetId = saved;
        }
        ReadPowers(e, f.Powers);
        if (KillsOf.TryGetValue(e, out var kills))
        {
            f.Kills.AddRange(kills);
        }
        return f;
    }

    private static readonly Dictionary<Creature, List<(Player, string)>> KillsOf = new Dictionary<Creature, List<(Player, string)>>(ReferenceEqualityComparer.Instance);
    private static readonly Queue<(Player P, Creature Foe)> KillWork = new Queue<(Player, Creature)>();
    private static long _killSig = long.MinValue;

    /// <summary>
    /// Every frame while the details view is open: who can kill whom in the present state of the fight, a few milliseconds at a time
    /// so that no frame of the game gets long. Nothing while cards are being carried out.
    /// </summary>
    private static void KillTick()
    {
        RunState run = RunManager.Instance?.State;
        CombatManager cm = CombatManager.Instance;
        if (!Board.Open || run == null || cm?.IsInProgress != true || Between.QueueBusy(cm, RunManager.Instance))
        {
            KillsOf.Clear();
            KillWork.Clear();
            _killSig = long.MinValue;
            return;
        }
        long sig = Advisor.CombatSignature(run);
        if (sig != _killSig)
        {
            _killSig = sig;
            KillsOf.Clear();
            KillWork.Clear();
            if (run.Players[0].Creature.CombatState is CombatState cs)
            {
                foreach (Creature e in cs.Enemies.Where(e => e.IsAlive))
                {
                    foreach (Player p in run.Players.Where(p => p.Creature.IsAlive && !cm.IsPlayerReadyToEndTurn(p)))
                    {
                        KillWork.Enqueue((p, e));
                    }
                }
            }
        }
        long until = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency * 3 / 1000;
        while (KillWork.Count > 0 && System.Diagnostics.Stopwatch.GetTimestamp() < until)
        {
            (Player p, Creature e) = KillWork.Dequeue();
            if (KillCheck.Promise(p, e) is { } claim)
            {
                if (!KillsOf.TryGetValue(e, out var found))
                {
                    KillsOf[e] = found = new List<(Player, string)>();
                }
                found.Add((p, string.Join(T("、"), claim.Steps.Select(s => Advisor.Esc(Clean(s.Title))))));
            }
        }
    }

    private static string IntentName(IntentType t) => t switch
    {
        IntentType.Buff => T("增益"),
        IntentType.Debuff => T("减益"),
        IntentType.DebuffStrong => T("强力减益"),
        IntentType.Defend => T("格挡"),
        IntentType.Escape => T("逃跑"),
        IntentType.Heal => T("回血"),
        IntentType.Summon => T("召唤"),
        IntentType.Sleep => T("睡觉"),
        IntentType.Stun => T("眩晕"),
        IntentType.StatusCard => T("塞状态牌"),
        IntentType.CardDebuff => T("塞负面牌"),
        IntentType.DeathBlow => T("致命一击"),
        _ => T("未知"),
    };

    private static void ReadPowers(Creature c, List<(string Name, int Amount, bool Debuff)> into)
    {
        if (c.Powers == null)
        {
            return;
        }
        foreach (PowerModel pw in c.Powers)
        {
            try
            {
                if (!pw.IsVisible)
                {
                    continue;
                }
                string name = Clean(pw.Title?.GetFormattedText());
                if (name.Length > 0)
                {
                    into.Add((Advisor.Esc(name), pw.DisplayAmount, pw.Type == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff));
                }
            }
            catch
            {
                // a power whose text cannot be formatted here: left out
            }
        }
    }

    /// <summary>
    /// The rest of this act from where the team stands: the act's boss(es), the floors left to the boss, and for each
    /// kind of room the fewest and the most any path to the boss passes (from the map's own graph).
    /// </summary>
    internal static (string Act, string Boss, int FloorsLeft, List<(string Kind, int Min, int Max)> Rooms)? MapAhead(RunState run)
    {
        var map = run?.Map;
        if (map?.BossMapPoint == null)
        {
            return null;
        }
        string act = Clean(run.Act?.Title?.GetFormattedText());
        var bosses = new List<string>();
        foreach (EncounterModel enc in new[] { run.Act?.BossEncounter, run.Act?.HasSecondBoss == true ? run.Act.SecondBossEncounter : null })
        {
            string n = Clean(enc?.Title?.GetFormattedText());
            if (n.Length > 0)
            {
                bosses.Add(Advisor.Esc(n));
            }
        }
        var here = run.CurrentMapPoint;
        IEnumerable<MegaCrit.Sts2.Core.Map.MapPoint> starts = here != null && map.IsInMap(here)
            ? here.Children
            : map.startMapPoints.Count > 0 ? map.startMapPoints : new[] { map.StartingMapPoint };
        int floorsLeft = map.BossMapPoint.coord.row - (here != null && map.IsInMap(here) ? here.coord.row : 0);
        var kinds = new (string Name, MegaCrit.Sts2.Core.Map.MapPointType Type)[]
        {
            (T("休息处"), MegaCrit.Sts2.Core.Map.MapPointType.RestSite),
            (T("精英"), MegaCrit.Sts2.Core.Map.MapPointType.Elite),
            (T("商店"), MegaCrit.Sts2.Core.Map.MapPointType.Shop),
            (T("宝箱"), MegaCrit.Sts2.Core.Map.MapPointType.Treasure),
            (T("问号"), MegaCrit.Sts2.Core.Map.MapPointType.Unknown),
            (T("普通战斗"), MegaCrit.Sts2.Core.Map.MapPointType.Monster),
        };
        var rooms = new List<(string, int, int)>();
        var startList = starts.Where(s => s != null).ToList();
        if (startList.Count == 0)
        {
            return (act, string.Join(T("、"), bosses), Math.Max(0, floorsLeft), rooms);
        }
        foreach (var (name, type) in kinds)
        {
            var memo = new Dictionary<MegaCrit.Sts2.Core.Map.MapPoint, (int Min, int Max)>();
            (int Min, int Max) Walk(MegaCrit.Sts2.Core.Map.MapPoint p)
            {
                if (memo.TryGetValue(p, out var m))
                {
                    return m;
                }
                int self = p.PointType == type ? 1 : 0;
                var next = p.Children.Where(c => c != null && c != p).ToList();
                (int, int) r = next.Count == 0 ? (self, self)
                    : (self + next.Min(c => Walk(c).Min), self + next.Max(c => Walk(c).Max));
                memo[p] = r;
                return r;
            }
            int lo = startList.Min(s => Walk(s).Min), hi = startList.Max(s => Walk(s).Max);
            rooms.Add((name, lo, hi));
        }
        return (act, string.Join(T("、"), bosses), Math.Max(0, floorsLeft), rooms);
    }

    private static string Clean(string s) => Tags.Replace(s ?? "", "").Trim();
}

/// <summary>
/// The model's estimate that the team wins this run (its P(win) head, trained on how its own A10 co-op games ended),
/// from the latest answered decision; the last value of every floor is kept for the trend.
/// </summary>
internal static class WinRate
{
    /// <summary>The chance that is shown: the network's own one is too sure of itself, a curve measured on finished games corrects it (<see cref="Brain.WinShown"/>).</summary>
    internal static float Now = float.NaN;
    internal static readonly List<(int Floor, float P)> History = new List<(int, float)>();
    private static RunState _run;

    /// <summary>The head's output for the latest answered decision of any kind (for the log).</summary>
    internal static float FrameRaw = float.NaN;

    internal static void Observe(float p, DecisionKind kind)
    {
        FrameRaw = p;
        // Only combat decisions: on the same floor the head reads several times lower on event / rest / reward /
        // map frames than on combat frames, so mixing them makes the number jump. Between fights it holds.
        if (float.IsNaN(p) || p < 0f || p > 1f || kind != DecisionKind.Combat)
        {
            return;
        }
        RunState run = RunManager.Instance?.State;
        if (run == null)
        {
            return;
        }
        if (!ReferenceEquals(run, _run))
        {
            _run = run;
            History.Clear();
        }
        int floor = run.TotalFloor;
        double q = Math.Clamp(p, 1e-5, 1 - 1e-5);
        p = (float)Brain.WinShown(Math.Log(q / (1 - q)), run.Players.Count);
        if (float.IsNaN(p))
        {
            return; // not known for this network and party size: nothing is shown
        }
        Now = p;
        if (History.Count > 0 && History[^1].Floor == floor)
        {
            History[^1] = (floor, p);
        }
        else
        {
            History.Add((floor, p));
            if (History.Count > 60)
            {
                History.RemoveAt(0);
            }
        }
    }

    internal static bool Known
    {
        get
        {
            RunState run = RunManager.Instance?.State;
            return !float.IsNaN(Now) && run != null && ReferenceEquals(run, _run);
        }
    }

    /// <summary>Change since the last value of the previous floor (null when there is none).</summary>
    internal static float? Delta => History.Count >= 2 ? Now - History[^2].P : null;
}
