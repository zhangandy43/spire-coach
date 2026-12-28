using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;

namespace SpireCoach;

/// <summary>
/// Combat advice while other players' cards are being carried out. In training a question was asked only when the action queue was
/// empty; in a co-op game it can stay busy for seconds although the local player may already play. The game carries out one
/// action at a time and calls these events right before an action begins and right after it has finished: at that moment no
/// action is half done, so the state is the one training would see if the waiting actions had not been queued yet. The
/// frame is built inside the event (the next action can begin in the same frame of the game). Nothing is ever read in the
/// middle of an action. With a card of the local player's own still waiting nothing is asked: the advice would ignore it.
/// </summary>
internal static class Between
{
    private static ActionExecutor _executor;
    private static int _errors; // of this run
    private static object _run;
    internal static int AskedAtRest, Asked, OwnWaiting, NotReadyCount, Unchanged, Same, Different, Moved;
    /// <summary>Why no question could be asked at a pause (reason: count).</summary>
    internal static readonly Dictionary<string, int> Reasons = new Dictionary<string, int>();

    internal static string Stats() => $"asked {Asked} ({AskedAtRest} while a teammate was choosing), unchanged {Unchanged}, own card waiting {OwnWaiting}, not ready {NotReadyCount}" +
        (Reasons.Count == 0 ? "" : " (" + string.Join(", ", Reasons.OrderByDescending(r => r.Value).Take(4).Select(r => $"{r.Key} {r.Value}")) + ")") +
        (Same + Different > 0 ? $"; check: same {Same}, different {Different}, state moved on {Moved}" : "");

    internal static bool Off => _errors >= 5 || Resting;

    private static bool Resting => Guard.Off || !Settings.Enabled || !Entry.Active;

    /// <summary>Once per tick: listen to the current run's executor.</summary>
    internal static void Tick()
    {
        if (RunManager.Instance?.State is { } run && !ReferenceEquals(run, _run))
        {
            (_run, _errors) = (run, 0); // another run, another try
        }
        ActionExecutor ex = RunManager.Instance?.ActionExecutor;
        if (ReferenceEquals(ex, _executor))
        {
            return;
        }
        if (_executor != null)
        {
            _executor.BeforeActionExecuted -= OnBefore;
            _executor.AfterActionExecuted -= OnAfter;
        }
        _executor = ex;
        if (ex != null && !Off)
        {
            ex.BeforeActionExecuted += OnBefore;
            ex.AfterActionExecuted += OnAfter;
        }
    }

    /// <summary>The mod rests: the game calls nothing here any more.</summary>
    internal static void Stop()
    {
        if (_executor != null)
        {
            _executor.BeforeActionExecuted -= OnBefore;
            _executor.AfterActionExecuted -= OnAfter;
            _executor = null;
        }
    }

    private static void OnBefore(GameAction a)
    {
        if (Resting)
        {
            return;
        }
        try
        {
            if (Advisor.Me(RunManager.Instance?.State) is { } me)
            {
                Journal.Own(a, me); // first: it also needs what was starred
                PassedPotions.Acted(a, me);
                ReloadWatch.Before(a);
            }
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] own action: {e.Message}", 1); // never into the game's own action loop
        }
        Boundary(null);
    }

    private static void OnAfter(GameAction a) => Boundary(a);

    private static void Boundary(GameAction finished)
    {
        if (Off)
        {
            return;
        }
        try // an exception must never reach the game's own action loop
        {
            Advisor.AskBetween(finished);
        }
        catch (Exception e)
        {
            _errors++;
            Log.Warn($"[{Entry.Id}] advice between two actions failed ({_errors} of 5, then it waits for an empty queue again): {e}", 1);
        }
    }

    /// <summary>
    /// The list of moves for a queue that is not empty: the same steps as always, only "the queue is busy" is not a reason to refuse here.
    /// Null when the player's seat has no move for another reason.
    /// </summary>
    /// <param name="ended">Also for a player who has ended the turn (<see cref="Obs.CombatWith"/>).</param>
    internal static Decision Build(RunManager rm, int seat, bool count = true, bool ended = false)
    {
        Decision d = Obs.CombatWith(rm, seat, whileOthersAct: true, out string why, ended);
        if (d == null && count)
        {
            Reasons[why] = Reasons.TryGetValue(why, out int n) ? n + 1 : 1;
        }
        return d;
    }

    /// <summary>The game has given this action up (the fight ended while it waited for a choice). It can stay "currently running", or in the
    /// queue, until another action comes along: nothing waits for it any more.</summary>
    internal static bool Cancelled(GameAction a) => a.State == MegaCrit.Sts2.Core.Entities.Actions.GameActionState.Canceled;

    /// <summary>The local player's own action is being carried out or waits in the queue.</summary>
    internal static bool OwnBusy(RunManager rm, Player me, GameAction finished)
    {
        if (me == null || rm?.ActionExecutor == null || rm.ActionQueueSet == null)
        {
            return true; // the run has just been left: an answer that arrives now belongs to nothing any more
        }
        GameAction now = rm.ActionExecutor.CurrentlyRunningAction;
        if (now != null && !ReferenceEquals(now, finished) && now.OwnerId == me.NetId && !Cancelled(now))
        {
            return true;
        }
        foreach (ActionQueueSet.ActionQueue q in rm.ActionQueueSet._actionQueues)
        {
            if (q.ownerId != me.NetId)
            {
                continue;
            }
            foreach (GameAction a in q.actions)
            {
                if (!ReferenceEquals(a, finished) && !Cancelled(a))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// A player's card waits for that player's choice and no other action can go on, so the state holds still. The game then keeps the
    /// waiting card as its "currently running" action (it clears that only when an action has finished); the executor itself has stopped.
    /// </summary>
    internal static bool AtRest(CombatManager cm, RunManager rm) =>
        cm != null && !rm.ActionExecutor.IsRunning && QueueBusy(cm, rm)
        && (rm.ActionExecutor.CurrentlyRunningAction is not { } a || Cancelled(a) || a.State == MegaCrit.Sts2.Core.Entities.Actions.GameActionState.GatheringPlayerChoice);

    /// <summary>Only the queue stands between now and a normal question (the player's side, play phase, not over).</summary>
    internal static bool QueueBusy(CombatManager cm, RunManager rm) =>
        cm != null && CombatReadiness.Engine(cm, rm, out _) is NotReady.ExecutorRunning or NotReady.QueueNotEmpty;
}
