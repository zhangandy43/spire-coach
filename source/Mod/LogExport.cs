using System.Globalization;
using MegaCrit.Sts2.Core.Modding;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// "保存日志" in the settings panel: a copy of the game's log of this session, for somebody who is asked to look at a problem. The game itself hands out the text and
/// has replaced account numbers and the name of the user's folder in it. The copy lies in the mod's own storage; nothing is sent anywhere.
/// </summary>
internal static class LogExport
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    /// <summary>A name a person understands: when, and which characters. Made on the main thread, because it asks the run.</summary>
    internal static string FileName(DateTime now, IReadOnlyCollection<string> characters)
    {
        string name = "log " + now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + (characters.Count > 0 ? " " + string.Join("+", characters) : "");
        return (name.Length > 60 ? name[..60] : name).TrimEnd() + ".txt";
    }

    /// <summary>Reads and writes on another thread: the log of a long session is many megabytes. The result: what went wrong, null when nothing did.</summary>
    internal static Task<Func<string>> Make(string name) => Task.Run<Func<string>>(() =>
    {
        string log = Storage.LogText();
        if (string.IsNullOrEmpty(log))
        {
            return () => T("没有找到游戏日志。");
        }
        Store.Save(name, log);
        return Store.Finish(Longest) && Store.Text(name) != null ? null : () => T("日志没有写进文件夹。");
    });
}
