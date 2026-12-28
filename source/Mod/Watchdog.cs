using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;

namespace SpireCoach;

/// <summary>
/// A decision that is open and gets no advice must not stay silent for minutes without a trace. When for three seconds no
/// question was sent although nothing stands in the way, one warning with the reason goes to the log, prompts without a screen are forgotten and
/// the decision is asked anew, again every three seconds until a question is sent. While an action of a player is in the way (somebody is choosing
/// cards) that is normal for a long time: then only one line, after twenty seconds.
/// </summary>
internal static class Watchdog
{
    private const long FreeMs = 3000, BlockedMs = 20000;
    private static long _since = -1, _nextReset;
    private static int _sends;
    private static DecisionKind _kind;
    private static bool _blocked, _told;
    internal static int Warnings;

    internal static void Stop() => _since = -1;

    /// <param name="silent">There is a decision, no valid advice for it and no question on its way.</param>
    internal static void Tick(bool silent, DecisionKind kind, RunState run, Player me, long now)
    {
        string blocker = null;
        if (!silent || Advisor.NothingToAsk(kind) || (kind == DecisionKind.Combat && !CanAct(run, me, out blocker)))
        {
            _since = -1;
            return;
        }
        bool blocked = blocker != null;
        if (_since < 0 || _sends != Advisor.Sends || kind != _kind || blocked != _blocked)
        {
            _since = now;
            _sends = Advisor.Sends;
            _kind = kind;
            _blocked = blocked;
            _told = false;
            _nextReset = now + FreeMs;
            return;
        }
        if (blocked ? now - _since < BlockedMs : now < _nextReset)
        {
            return;
        }
        string forgotten = "";
        if (!blocked)
        {
            _nextReset = now + FreeMs;
            forgotten = Prompts.Forget(me);
            Advisor.AskAgain();
        }
        if (!_told)
        {
            _told = true;
            Warnings++;
            Log.Warn($"[{Entry.Id}] watchdog: {kind} open for {(now - _since) / 1000.0:0.0} s and nothing was asked, floor {run.TotalFloor}: " +
                     (blocked ? $"waiting for {blocker}." : $"{Advisor.WhySilent(kind)}; asked anew{(forgotten.Length > 0 ? ", forgotten: " + forgotten : "")}."), 1);
        }
    }

    /// <summary>In a fight: the player at this computer may play (cards can be put in the queue while others are still being carried out).
    /// <paramref name="blocker"/>: what the advice waits for, null: nothing.</summary>
    private static bool CanAct(RunState run, Player me, out string blocker)
    {
        blocker = null;
        CombatManager cm = CombatManager.Instance;
        RunManager rm = RunManager.Instance;
        if (cm == null || rm == null || me == null)
        {
            return false;
        }
        NotReady game = CombatReadiness.Engine(cm, rm, out _);
        if (game is not (NotReady.Ready or NotReady.ExecutorRunning or NotReady.QueueNotEmpty or NotReady.ExecutorPaused))
        {
            return false;
        }
        NotReady seat = CombatReadiness.Seat(cm, rm, me, isLocalSeat: true);
        if (seat is not (NotReady.Ready or NotReady.ExecutingEffect))
        {
            return false;
        }
        if (game != NotReady.Ready || seat != NotReady.Ready)
        {
            blocker = rm.ActionExecutor.CurrentlyRunningAction is { } a ? a.GetType().Name + "/" + a.State : (game != NotReady.Ready ? game : seat).ToString();
        }
        return true;
    }
}
