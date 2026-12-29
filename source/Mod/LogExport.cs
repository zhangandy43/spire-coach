using System.Globalization;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Logging;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// The logs, for somebody who is asked to look at a problem. The game keeps its own log only for the last few starts, so a copy of the log of every session goes into the mod's own storage, under the
/// time the session began: at every main menu, every minute (a long log every three) and when the game is closed, so that hardly anything is missing when it ends in the middle. The last <see cref="Most"/> sessions stay. "保存日志" in the
/// settings panel brings the copy of this session up to date and shows it. The game itself hands out the text and has replaced account numbers and the path of the user's folder in it; nothing is sent anywhere.
/// </summary>
internal static class LogExport
{
    internal const int Most = 20;
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20), Often = TimeSpan.FromMinutes(1), Seldom = TimeSpan.FromMinutes(3);
    private const int Long = 2_000_000;
    private static readonly Regex Ours = new Regex(@"^log \d{4}-\d\d-\d\d \d\d-\d\d-\d\d\.txt$", RegexOptions.CultureInvariant);

    /// <summary>The copy of this session, named by the time it began.</summary>
    internal static readonly string FileName = "log " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".txt";

    private static readonly object One = new object();
    private static System.Threading.Timer _clock;
    private static string _end; // of the last copy: when nothing was added since then, nothing is written
    private static bool _tidy;

    /// <summary>At every main menu, on the game's main thread. Comes back at once.</summary>
    internal static void Keep()
    {
        if (_clock == null)
        {
            _clock = new System.Threading.Timer(static _ => Copy(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            if (Engine.GetMainLoop() is SceneTree { Root: { } root })
            {
                root.TreeExiting += Last;
            }
        }
        _clock.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The game is being closed: nobody is playing any more, so this once the main thread waits, for two seconds at most.</summary>
    private static void Last() => Task.Run(static () => Copy() && Store.Finish(TimeSpan.FromSeconds(2))).Wait(TimeSpan.FromSeconds(2));

    /// <summary>The player is waiting for it. The result: what went wrong, null when nothing did.</summary>
    internal static Task<Func<string>> Make() => Task.Run<Func<string>>(static () =>
    {
        if (!Copy())
        {
            return static () => T("没有找到游戏日志。");
        }
        return Store.Finish(Longest) && Store.Text(FileName) != null ? null : static () => T("日志没有写进文件夹。");
    });

    /// <summary>Never on the game's main thread: a log can have many megabytes. False: there is no log to be read.</summary>
    private static bool Copy()
    {
        try
        {
            lock (One)
            {
                string log = Storage.LogText();
                _clock?.Change(log == null || log.Length < Long ? Often : Seldom, Timeout.InfiniteTimeSpan); // the next time
                if (string.IsNullOrEmpty(log))
                {
                    return false;
                }
                string end = log.Length + "|" + log[Math.Max(0, log.Length - 400)..];
                if (end != _end)
                {
                    Store.Save(FileName, log);
                    _end = end;
                }
                if (!_tidy)
                {
                    _tidy = true;
                    Tidy();
                }
                return true;
            }
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] the log was not copied: {e.Message}", 1);
            return false;
        }
    }

    /// <summary>Once per start: this session and the ones before it, <see cref="Most"/> together; the oldest go.</summary>
    private static void Tidy()
    {
        List<string> earlier = Store.Files.List().Where(static f => Ours.IsMatch(f) && f != FileName).OrderByDescending(static f => f, StringComparer.Ordinal).ToList();
        int gone = earlier.Skip(Most - 1).Count(static f => Store.Files.Delete(f));
        Log.Info($"[{Entry.Id}] logs of earlier sessions: {earlier.Count - gone} kept, {gone} deleted.", 1);
    }
}
