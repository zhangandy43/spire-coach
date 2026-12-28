using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using MegaCrit.Sts2.Core.Logging;
using SpireHost.Obs.Schema;
using SpireNet.Brain;
using static SpireCoach.Texts;
using Helpers = SpireNet.Brain.Team;

namespace SpireCoach;

/// <summary>
/// The neural network behind the advice. It runs inside the game, in plain C#, on one background thread with a few helpers: no other program, no connection. The game's
/// main thread hands in a question (the numbers that describe one decision) and looks once per frame whether the answer is there; it never waits.
/// There is room for one question only: a newer one takes the place of one that has not been started, because only the present state of the game matters.
/// </summary>
internal static class Brain
{
    internal const string PointsFile = "points.txt";
    private const string NamesFile = "names.txt", SideFile = "side.bin";

    private enum State
    {
        Asleep,
        Loading,
        Ready,
        Missing, // a file is not there
        Damaged, // or cannot be used
    }

    private static readonly AutoResetEvent Bell = new AutoResetEvent(false);
    private static readonly ConcurrentQueue<Answer> Answers = new ConcurrentQueue<Answer>();
    private static readonly HashSet<string> Told = new HashSet<string>();
    private static byte[] _question; // the newest one, until the thread takes it
    private static int _started;
    private static volatile int _state, _flags;
    private static volatile bool _lastFailed;
    private static WinCurve _curve;

    /// <summary>Which tables the encoder has to fill for this network; 0 until it is loaded.</summary>
    internal static int ResetFlags => _flags;

    /// <summary>The network is loaded and can be asked.</summary>
    internal static bool Connected => _flags != 0;

    /// <summary>The files of the network are missing or damaged: there is no advice until the game is started again.</summary>
    internal static bool Broken => (State)_state is State.Missing or State.Damaged;

    /// <summary>Why there is no advice, in one sentence for the player; "": nothing is wrong.</summary>
    internal static string Problem => (State)_state switch
    {
        State.Missing => T("缺少神经网络的文件，现在没有建议。请重新安装模组（创意工坊：取消订阅后重新订阅；手动安装：重新下载并替换全部文件）。"),
        State.Damaged => T("神经网络的文件损坏了，现在没有建议。请重新安装模组（创意工坊：取消订阅后重新订阅；手动安装：重新下载并替换全部文件）。"),
        _ => _lastFailed ? T("这一步没有算出来，暂时没有建议。") : "",
    };

    /// <summary>The number of the network, for the log.</summary>
    internal static string Network { get; private set; } = "-";

    /// <summary>The file with the points of win chance was not there or could not be used.</summary>
    internal static bool NoPoints { get; private set; }

    /// <summary>Is there a measured curve for the win chance of this network?</summary>
    internal static bool KnowsWinChance => Connected && _curve is { Off: null };

    /// <summary>The win chance to show for the network's own one (the logarithm of its odds); NaN: not known for this number of players.</summary>
    internal static double WinShown(double own, int players) => KnowsWinChance ? _curve.Shown(own, players) : double.NaN;

    // Of the answer that was read last:

    /// <summary>For each of its rows: the chance that the card is still played this turn. Null: there is no plan of the turn for this network.</summary>
    internal static float[] Plan { get; private set; }

    /// <summary>Card reward or upgrade in the style of people who won; null at other questions.</summary>
    internal static List<(int Row, float P, float Lost, float Won)> Winners { get; private set; }

    /// <summary>Card reward, one card to upgrade or to remove: win chance lost against the best option; null at other questions.</summary>
    internal static List<(int Row, float Below)> Points { get; private set; }

    /// <summary>The best option of an event without a curse, when the best one brings one for certain; else -1.</summary>
    internal static int NoCurseRow { get; private set; } = -1;

    /// <summary>Loads the network on its own thread. Called at the main menu; again: nothing happens.</summary>
    internal static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _state = (int)State.Loading;
            new Thread(ThinkSafely) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = Entry.Id + " network" }.Start();
        }
    }

    /// <summary>Hands in the newest question. The bytes must not be changed afterwards.</summary>
    internal static bool SendAdvice(byte[] question)
    {
        if (!Connected)
        {
            return false;
        }
        Interlocked.Exchange(ref _question, question);
        Bell.Set();
        return true;
    }

    /// <summary>The next answer, if there is one. No rows: the question could not be answered.</summary>
    internal static bool TryReadAnswer(out int step, out int row, out List<(int Row, float P)> top, out float win)
    {
        if (!Answers.TryDequeue(out Answer a))
        {
            (step, row, top, win) = (-1, -1, null, float.NaN);
            return false;
        }
        (step, row, top, win) = (a.Step, a.Row, a.Top, a.Win);
        (Plan, Winners, Points, NoCurseRow) = (a.Plan, a.Winners, a.Points, a.NoCurseRow);
        return true;
    }

    /// <summary>An exception that leaves a thread of its own would end the game.</summary>
    private static void ThinkSafely()
    {
        try
        {
            Think();
        }
        catch (Exception)
        {
            _flags = 0; // no questions any more; the panel says why
            _state = (int)State.Damaged;
        }
    }

    private static void Think()
    {
        Scorer scorer;
        try
        {
            scorer = Load();
        }
        catch (Exception e)
        {
            _state = (int)(e is FileNotFoundException ? State.Missing : State.Damaged);
            Log.Error($"[{Entry.Id}] no advice, the network was not loaded: {e}", 1);
            return;
        }
        _state = (int)State.Ready;
        _flags = scorer.ResetFlags; // last: from here on questions come
        while (true)
        {
            Bell.WaitOne();
            if (Interlocked.Exchange(ref _question, null) is not { } question)
            {
                continue;
            }
            try
            {
                Answers.Enqueue(scorer.Score(question));
                _lastFailed = false;
            }
            catch (Exception e)
            {
                _lastFailed = true;
                if (Told.Count < 20 && Told.Add(e.GetType().Name + e.Message))
                {
                    Log.Error($"[{Entry.Id}] a question could not be answered: {e}", 1);
                }
                const int number = 4 * Hd.StepId;
                Answers.Enqueue(new Answer { Step = question.Length >= number + 4 ? BitConverter.ToInt32(question, number) : -1 });
            }
        }
    }

    private static Scorer Load()
    {
        long from = Stopwatch.GetTimestamp();
        var parts = new List<byte[]>();
        while (Store.Shipped($"net-{parts.Count + 1}.bin") is { } part)
        {
            parts.Add(part);
        }
        if (parts.Count == 0)
        {
            throw new FileNotFoundException("net-1.bin is missing");
        }
        var file = new NetFile(parts.ToArray()); // says when a part is missing
        Func<string, string, int> id = Names(Store.ShippedText(NamesFile) ?? throw new FileNotFoundException(NamesFile + " is missing"));
        var net = new Net(file, new Helpers(Helpers.Most - 1), new Mechs(file, id));
        // Without the two other files there is advice all the same, only less of it.
        NetFile side = Optional(SideFile, static bytes => new NetFile(bytes));
        CardPoints points = Optional(PointsFile, bytes => new CardPoints(System.Text.Encoding.UTF8.GetString(bytes), id));
        NoPoints = points == null;
        string noPlan = "order of the turn: off", noCurve = "win chance: off";
        TurnPlan plan = null;
        Winners winners = null;
        if (side != null)
        {
            plan = Part("the order of the turn", () => TurnPlan.For(file, side, out noPlan));
            winners = Part("the style of winners", () => new Winners(side, id));
            _curve = Part("the win chance", () => new WinCurve(file, side));
            noCurve = _curve?.Off;
        }
        var scorer = new Scorer(file, net, new Rules(id), points, plan, winners);
        Network = file.Has("network") ? file.Int("network").ToString("x8") : "-";
        double read = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        string tuned = scorer.Warm();
        Log.Info($"[{Entry.Id}] network {Network} ready: {parts.Count} parts, loaded in {read:0} ms, warm after {Stopwatch.GetElapsedTime(from).TotalMilliseconds:0} ms; {tuned}; " +
                 $"{noPlan ?? "order of the turn: on"}; {noCurve ?? "win chance: on"}; points: {(NoPoints ? "off" : "on")}.", 1);
        return scorer;
    }

    private static T0 Optional<T0>(string name, Func<byte[], T0> read) where T0 : class
    {
        byte[] bytes = Store.Shipped(name);
        if (bytes == null)
        {
            Log.Warn($"[{Entry.Id}] {name} is missing: a part of the advice is off.", 1);
            return null;
        }
        return Part(name, () => read(bytes));
    }

    private static T0 Part<T0>(string what, Func<T0> make) where T0 : class
    {
        try
        {
            return make();
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] {what} is off, its numbers cannot be used: {e.Message}", 1);
            return null;
        }
    }

    /// <summary>The number of every name the network was taught with, by kind and name; -1 for one it does not know.</summary>
    private static Func<string, string, int> Names(string json)
    {
        var ids = new Dictionary<(string Kind, string Name), int>();
        using JsonDocument doc = JsonDocument.Parse(json);
        foreach (JsonProperty kind in doc.RootElement.GetProperty("categories").EnumerateObject())
        {
            int number = 0;
            foreach (JsonElement name in kind.Value.GetProperty("entries").EnumerateArray())
            {
                ids[(kind.Name, name.GetString())] = number++;
            }
        }
        return (kind, name) => ids.TryGetValue((kind, name), out int number) ? number : -1;
    }
}
