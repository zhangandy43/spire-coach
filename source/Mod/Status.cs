using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>What stands in the way of advice, in one plain sentence for the player.</summary>
internal static class Status
{
    private static string NotReading => T("读取游戏状态的部分没有启动，现在没有建议。原因写在游戏日志里。");

    /// <summary>For the panels; "": nothing stands in the way. The files of the network come first: a missing one can stop the other part too, and only its sentence
    /// says what to do.</summary>
    internal static string Now() => Brain.Problem is { Length: > 0 } problem ? problem
        : Obs.Failed ? NotReading
        : Obs.Loading || !Brain.Connected ? T("神经网络加载中…")
        : Advisor.CannotAsk ? T("这一步没有算出来，暂时没有建议。")
        : "";

    /// <summary>For the line at the main menu; "": the mod works, or the player has switched it off.</summary>
    internal static string Off() => Entry.Why is { } why ? why()
        : Guard.Off ? Guard.Sentence
        : !Settings.Enabled ? ""
        : Brain.Broken ? T("尖塔教练没有开启：{0}", Brain.Problem)
        : Obs.Failed ? T("尖塔教练没有开启：{0}", NotReading)
        : "";
}
