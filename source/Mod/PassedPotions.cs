using System.Diagnostics;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;

namespace SpireCoach;

/// <summary>
/// Potions the player has passed over in this fight: the star was on one and the player did something else. That kind of potion is not starred
/// again until the fight is won, also when it is loaded again (<see cref="RunMemory"/>): the star goes to the best other
/// move and the potion keeps its percentage. Two exceptions: the network is very sure (0.9), or the player would die this turn. What counts as passed over: <see cref="PotionLooks"/>.
/// </summary>
internal static class PassedPotions
{
    internal const float VerySure = 0.9f;

    private static readonly PotionLooks Looks = new PotionLooks();
    private static object _fight;
    private static WeakReference<GameAction> _last;
    private static RunMemory.Run _run;
    private static int _floor;
    private static string _where = "";

    /// <summary>The kinds without a star in the shown ranking, with the percentage of all their rows.</summary>
    internal static readonly List<(string Id, int Slot, string Name, float P)> Shown = new List<(string, int, string, float)>();

    /// <summary>A row of a potion without a star now; it is listed once, quietly, at the end.</summary>
    internal static bool Is(Advisor.Ranked r) => Shown.Count > 0 && r.A.Verb is Verb.UsePotion or Verb.DiscardPotion && Of(Advisor.Me(RunManager.Instance?.State), r.A) is { } p && Shown.Any(s => s.Id == p.Id.Entry);

    /// <summary>The star is on this kind all the same.</summary>
    internal static bool Starred(string id) => Advisor.Ranking.Count > 0 && Of(Advisor.Me(RunManager.Instance?.State), Advisor.Ranking[0].A)?.Id.Entry == id;

    private static long Now => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    internal static PotionModel Of(Player me, LegalAction a) => a.Verb is Verb.UsePotion or Verb.DiscardPotion ? me?.GetPotionAtSlotIndex(a.Source.Index) : null;

    private static int Turn(Player me) => me?.PlayerCombatState?.TurnNumber ?? 0;

    /// <summary>Once per frame, after the advice of this frame is settled: what is starred on the screen, and has the player just done something?</summary>
    internal static void Tick(RunManager rm, Player me, bool visible)
    {
        object fight = CombatManager.Instance?.IsInProgress == true ? me?.Creature.CombatState : null;
        if (!ReferenceEquals(fight, _fight))
        {
            _fight = fight;
            Looks.Clear();
            Shown.Clear();
            if (fight != null && rm.State is { } run)
            {
                _floor = run.TotalFloor;
                _where = Advisor.FightId(run);
                _run = RunMemory.Of(Advisor.RunId(run));
                _run.At(_floor);
                Looks.Passed.UnionWith(_run.Potions.Where(static p => p.Floor == _floor && p.Fight == _where).Select(static p => p.Potion)); // the same fight before a reload
            }
        }
        if (fight == null)
        {
            return;
        }
        GameAction own = Own(rm, me);
        if (own != null)
        {
            Acted(own, me);
            return; // the star of the next question counts from its own appearance
        }
        string star = visible && Advisor.Kind == DecisionKind.Combat && Advisor.Ranking.Count > 0 ? Of(me, Advisor.Ranking[0].A)?.Id.Entry : null;
        Looks.Frame(star, Turn(me), Now);
    }

    /// <summary>The local player's newest action that waits or is being carried out.</summary>
    private static GameAction Own(RunManager rm, Player me)
    {
        GameAction own = rm.ActionExecutor.CurrentlyRunningAction is { } now && now.OwnerId == me.NetId && !Between.Cancelled(now) ? now : null;
        foreach (var q in rm.ActionQueueSet._actionQueues)
        {
            if (q.ownerId == me.NetId)
            {
                foreach (GameAction a in q.actions)
                {
                    own = Between.Cancelled(a) ? own : a;
                }
            }
        }
        return own;
    }

    /// <summary>Also called by the game right before an action begins: a short one could come and go between two frames.</summary>
    internal static void Acted(GameAction a, Player me)
    {
        if (a.OwnerId != me.NetId || (_last != null && _last.TryGetTarget(out GameAction old) && ReferenceEquals(old, a)))
        {
            return;
        }
        _last = new WeakReference<GameAction>(a);
        string star = Looks.Acts(Turn(me), Now);
        if (star == null || a is not (PlayCardAction or EndPlayerTurnAction or UsePotionAction))
        {
            return;
        }
        if (a is UsePotionAction u && me.GetPotionAtSlotIndex((int)u.PotionIndex) is var used && (used == null || used.Id.Entry == star))
        {
            return; // taken (its slot may be empty already)
        }
        if (Looks.Left(star, Turn(me)))
        {
            if (_run != null && _run.Potions.Add((_floor, _where, star)))
            {
                RunMemory.Save();
            }
            Log.Info($"[{Entry.Id}] potion passed over in this fight: {star}, instead {a.GetType().Name}.", 1);
        }
    }

    /// <summary>Moves the star away from a potion that was passed over. Called before the order of the cards is settled.</summary>
    internal static void Apply(List<Advisor.Ranked> ranking, Player me, bool dying)
    {
        Shown.Clear();
        if (Looks.Passed.Count == 0 || me == null || ranking.Count == 0)
        {
            return;
        }
        foreach (var g in ranking.Where(r => Of(me, r.A) is { } p && Looks.Passed.Contains(p.Id.Entry)).GroupBy(r => Of(me, r.A).Id.Entry).ToList())
        {
            float p = g.Sum(static r => r.P);
            if (p < VerySure && !dying)
            {
                Advisor.Ranked first = g.First();
                Shown.Add((g.Key, first.A.Source.Index, Advisor.PotionName(Of(me, first.A)), p));
            }
        }
        bool Off(Advisor.Ranked r) => Of(me, r.A) is { } p && Shown.Any(s => s.Id == p.Id.Entry);
        if (Shown.Count == 0 || !Off(ranking[0]))
        {
            return;
        }
        int at = ranking.FindIndex(r => !Off(r));
        if (at < 0)
        {
            Shown.Clear(); // nothing else was named
            return;
        }
        Advisor.Ranked star = ranking[at];
        ranking.RemoveAt(at);
        ranking.Insert(0, star);
    }
}
