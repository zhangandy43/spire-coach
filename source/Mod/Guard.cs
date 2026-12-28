using MegaCrit.Sts2.Core.Logging;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// Nothing of ours may ever disturb the game. Everything the game calls (the tick of every frame, patches, events, buttons) runs through here: an error is
/// caught and written to the log once. The same place failing twenty times in a row means that something does not fit this game: then the mod switches itself off
/// for this run and says so. With the next run it tries again; after three such runs it stays off until the game is started again.
/// </summary>
internal static class Guard
{
    private const int Most = 20, MostKinds = 100, MostRuns = 3;

    private static readonly Dictionary<string, int> InARow = new Dictionary<string, int>();
    private static readonly HashSet<string> Told = new HashSet<string>();

    private static int _runs; // that were switched off
    private static object _run; // the last of them
    private static bool _runKnown;

    /// <summary>The mod does nothing until the next run (<see cref="NextRun"/>).</summary>
    internal static bool Off { get; private set; }

    /// <summary>Not even then.</summary>
    internal static bool ForGood => _runs >= MostRuns;

    /// <summary>Why it is off, for the player.</summary>
    internal static string Sentence => ForGood
        ? T("尖塔教练第三次因为连续出错而关掉，这次游戏里不再开启。重新打开游戏会再试一次。")
        : T("尖塔教练连续出错，这一局先关掉了。下一局会再试一次。");

    /// <summary>Once per frame while the mod is off; <paramref name="run"/>: the run that is on now, null at the main menu.</summary>
    internal static void NextRun(object run)
    {
        if (!Off || ForGood)
        {
            return;
        }
        if (!_runKnown)
        {
            (_run, _runKnown) = (run, true);
            return;
        }
        if (run == null || ReferenceEquals(run, _run))
        {
            return;
        }
        lock (InARow)
        {
            InARow.Clear();
            (_run, _runKnown) = (null, false);
            Off = false;
        }
        Log.Info($"[{Entry.Id}] another run: the mod tries again.", 1);
    }

    /// <summary>Does the work, unless the mod is off. True: it went well.</summary>
    internal static bool Run(string place, Action work)
    {
        if (Off)
        {
            return false;
        }
        try
        {
            work();
            Fine(place);
            return true;
        }
        catch (Exception e)
        {
            Failed(place, e);
            return false;
        }
    }

    internal static void Fine(string place)
    {
        lock (InARow)
        {
            InARow.Remove(place);
        }
    }

    internal static void Failed(string place, Exception e)
    {
        bool tell, over;
        lock (InARow)
        {
            int n = InARow[place] = InARow.GetValueOrDefault(place) + 1;
            tell = Told.Count < MostKinds && Told.Add(place + e.GetType().Name + e.Message);
            over = n >= Most && !Off;
            if (over)
            {
                Off = true;
                _runs++;
                _runKnown = false;
            }
        }
        if (over)
        {
            Log.Error($"[{Entry.Id}] {place}: {Most} errors in a row, the mod is off for {(ForGood ? "this session" : "this run")}: {e}", 1);
            Notice.Say(static () => Sentence);
        }
        else if (tell)
        {
            Log.Warn($"[{Entry.Id}] {place}: {e}", 1);
        }
    }
}
