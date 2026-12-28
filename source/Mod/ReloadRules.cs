using System.Globalization;

namespace SpireCoach;

/// <summary>One thing a player did in a fight: a card, a potion, the end of the turn, or the answer to a prompt.</summary>
internal sealed class ReloadPlay
{
    internal int Seat, Round;
    /// <summary>"PLAY:STRIKE_SILENT", with "+" when upgraded; "POTION:FIRE_POTION"; "END"; "SELECT:A,B".</summary>
    internal string What = "";
    /// <summary>The combat id of the target, "" without one.</summary>
    internal string Target = "";
    /// <summary>The star stood on exactly this (only known for the own seat).</summary>
    internal bool Star;

    internal bool Same(ReloadPlay o) => What == o.What && Target == o.Target;
}

/// <summary>One finished (or the present) try of a fight.</summary>
internal sealed class ReloadTry
{
    internal const string Lost = "lost", Left = "left", Won = "won";
    internal readonly List<ReloadPlay> Plays = new List<ReloadPlay>();
    internal string End = "";
    /// <summary>The team's health in thousandths of its maximum: at the door and at the last decision.</summary>
    internal int Door, Share;
    /// <summary>A win that was given up for a better one: it was left in round <see cref="Until"/>, in which the fight could be won, because the
    /// advisor had said "load again" (<see cref="ReloadRules.GivenUp"/>). Everything else that was left counts as lost.</summary>
    internal bool Near;
    internal int Until;
    /// <summary>In so many tries in a row, the newest ones, somebody has left the line of this win.</summary>
    internal int Aside;
    /// <summary>It was taken for a given-up win, but playing it again did not win: neither gone back to nor held against its cards (the try that
    /// repeated it is written down itself).</summary>
    internal bool Void;

    internal bool Bad => !Near && !Void && End != Won;
}

/// <summary>A fight that was begun more than once: the run, the floor, the encounter and what everybody had at the door.</summary>
internal sealed class ReloadRoom
{
    internal string Run = "", Fight = "", Door = "";
    internal int Floor;
    internal readonly List<ReloadTry> Tries = new List<ReloadTry>();
}

/// <summary>
/// The star after a reload. Nothing but what the game shows is used: what everybody played in the earlier tries of this fight, and how they ended.
/// </summary>
internal static class ReloadRules
{
    /// <summary>Taken off the log-probability of what was played on the line that lost.</summary>
    internal const double Off = 2.0;
    /// <summary>From the fourth try on the best win that was given up is played again.</summary>
    internal const int BackAfter = 3;
    /// <summary>"Clearly more health", in thousandths of the team's maximum: worth one more loading.</summary>
    internal const int Better = 50;

    /// <summary>Has everybody done until now what he did first in try <paramref name="t"/>? The order between the players does not matter.</summary>
    internal static bool Same(ReloadTry t, List<ReloadPlay> now)
    {
        foreach (var g in now.GroupBy(static p => p.Seat))
        {
            int i = 0;
            List<ReloadPlay> then = t.Plays.Where(p => p.Seat == g.Key).ToList();
            foreach (ReloadPlay p in g)
            {
                if (i >= then.Count || !p.Same(then[i++]))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>What was played from here to the end of this round in the tries that lost: how often it counts against an option.</summary>
    internal static Dictionary<string, int> Times(List<ReloadTry> tries, List<ReloadPlay> now, int seat, int round)
    {
        var any = new HashSet<string>();
        var full = new Dictionary<string, int>();
        List<ReloadTry> lost = tries.Where(static t => t.Bad).ToList();
        int mine = now.Count(p => p.Seat == seat);
        foreach (ReloadTry t in lost.Count > 0 ? lost : tries)
        {
            if (!Same(t, now))
            {
                continue;
            }
            List<ReloadPlay> own = t.Plays.Where(p => p.Seat == seat).ToList();
            var rest = new HashSet<string>(own.Skip(mine).Where(p => p.Round == round).SelectMany(static p => Parts(p.What)));
            any.UnionWith(rest);
            if (own.All(static p => p.Star))
            {
                foreach (string w in rest) // a try counts once, however many copies of the card it played
                {
                    full[w] = full.TryGetValue(w, out int n) ? n + 1 : 1;
                }
            }
        }
        return any.ToDictionary(static w => w, w => Math.Max(1, full.TryGetValue(w, out int n) ? n : 0));
    }

    /// <summary>A prompt for several cards counts card by card.</summary>
    private static IEnumerable<string> Parts(string what) =>
        what.StartsWith("SELECT:", StringComparison.Ordinal) ? what[7..].Split(',').Select(static c => "SELECT:" + c) : new[] { what };

    /// <summary>The option that gets the star; the options in the order of the network, the best one first.</summary>
    internal static int Pick(IReadOnlyList<(string What, double LnP)> options, Dictionary<string, int> times)
    {
        int best = 0;
        double top = double.NegativeInfinity;
        for (int i = 0; times.Count > 0 && i < options.Count; i++)
        {
            double x = options[i].LnP - Off * (times.TryGetValue(options[i].What, out int n) ? n : 0);
            if (x > top)
            {
                (best, top) = (i, x);
            }
        }
        return best;
    }

    /// <summary>The given-up win to go back to: the one with the most health, from the fourth try on; null: none.</summary>
    internal static ReloadTry Back(List<ReloadTry> tries) => tries.Count < BackAfter ? null : Best(tries);

    internal static ReloadTry Best(List<ReloadTry> tries) => tries.Where(static t => t.Near).OrderByDescending(static t => t.Share).FirstOrDefault();

    /// <summary>
    /// Is the present position a win that may be given up? Only when the advisor itself says "load again" there: who leaves on his own account may
    /// be about to lose. And not when somebody is sure to die in this round: "can end" is a guess.
    /// </summary>
    internal static bool GivenUp(bool said, bool dying) => said && !dying;

    /// <summary>Has nobody done anything else than in the recorded line? What comes after its last play is not part of it.</summary>
    internal static bool Kept(ReloadTry win, List<ReloadPlay> now) => now.GroupBy(static p => p.Seat).All(g =>
        win.Plays.Where(p => p.Seat == g.Key).Zip(g).All(static x => x.First.Same(x.Second)));

    /// <summary>
    /// A try that went after this win is over (or, in the middle of it, has come so far): is the win to be forgotten? For good when everybody kept
    /// to the line and it did not win in its round. When somebody left the line it stays, a wrong click is no proof; twice in a row: they do not want it.
    /// Kept to and left again before the end: that proves nothing. The whole line played and left once more counts like a left line.
    /// </summary>
    internal static bool Failed(ReloadTry win, List<ReloadPlay> now, int round, bool lost) => Kept(win, now) && (lost || round > win.Until);

    /// <summary>Everything that was written down has been done again.</summary>
    private static bool Whole(ReloadTry win, List<ReloadPlay> now) => win.Plays.GroupBy(static p => p.Seat).All(g => now.Count(p => p.Seat == g.Key) >= g.Count());

    /// <summary>The same at the end of a try that was not won; true: it is forgotten now. Who leaves again at the end of the whole line has seen no win there.</summary>
    internal static bool Judge(ReloadTry win, List<ReloadPlay> now, int round, bool lost)
    {
        win.Aside = Kept(win, now) && !Whole(win, now) ? 0 : win.Aside + 1;
        if (win.Aside >= 2 || Failed(win, now, round, lost))
        {
            Drop(win);
            return true;
        }
        return false;
    }

    /// <summary>This win is never gone back to again.</summary>
    internal static void Drop(ReloadTry win) => (win.Near, win.Void) = (false, true);

    /// <summary>In a team: is what the enemies have left no more than the team can still do in this round? Its best round of this fight, less what it
    /// has done in this one already: a turn that is mostly played does not do it a second time.</summary>
    internal static bool InReach(int left, int bestRound, int thisRound) => left <= Math.Max(bestRound, thisRound) - thisRound;

    /// <summary>The next recorded play of this seat, while everybody has kept to the record; <paramref name="turn"/>: it is also the next one of all.</summary>
    internal static ReloadPlay Next(ReloadTry t, List<ReloadPlay> now, int seat, out bool turn, out int step, out int of)
    {
        turn = false;
        int mine = now.Count(p => p.Seat == seat);
        List<ReloadPlay> own = t.Plays.Where(p => p.Seat == seat).ToList();
        (step, of) = (mine + 1, own.Count);
        if (mine >= own.Count || !Same(t, now))
        {
            return null;
        }
        // The first recorded play that has not been made yet, whoever's it is.
        var done = now.GroupBy(static p => p.Seat).ToDictionary(static g => g.Key, static g => g.Count());
        foreach (ReloadPlay p in t.Plays)
        {
            if (done.TryGetValue(p.Seat, out int n) && n > 0)
            {
                done[p.Seat] = n - 1;
                continue;
            }
            turn = p.Seat == seat;
            break;
        }
        return own[mine];
    }

    /// <summary>Worth a new try although the fight can be won now? Health in thousandths of the maximum, <paramref name="n"/> = number of this try.</summary>
    /// <param name="way">There is a way back to a win that is given up: the higher limit at the second last boss.</param>
    /// <param name="best">The best win given up so far, null: none. From the third try on it is the only reason: it left clearly more health.</param>
    internal static bool Again(bool secondLast, bool boss, int n, int door, int share, bool way, ReloadTry best)
    {
        if (boss && !secondLast)
        {
            return false; // the last boss: won is won; the bosses of acts 1 and 2: most of the health comes back
        }
        if (n > 2)
        {
            return n == 3 && way && best != null && best.Share - share >= Better;
        }
        int limit = secondLast && way ? 600 : 400, drop = secondLast && !way ? 100 : 300;
        return share < limit && door - share >= drop;
    }
}

/// <summary>
/// The tries on the disk, so that they survive a restart of the game: a small text file in the mod's storage, without names and ids (a run is its seed
/// and the number of players, a player his seat). Of a run only the newest floor is kept, of the runs the last five.
/// </summary>
internal static class ReloadStore
{
    private const int Keep = 5, MostTries = 30;
    private const string File = "reload.txt";
    private static readonly List<ReloadRoom> Rooms = new List<ReloadRoom>(); // the newest last

    internal static ReloadRoom Of(string run, int floor, string fight)
    {
        ReloadRoom r = Rooms.Find(x => x.Run == run && x.Floor == floor && x.Fight == fight);
        Rooms.RemoveAll(x => x.Run == run && !ReferenceEquals(x, r));
        Rooms.Remove(r);
        r ??= new ReloadRoom { Run = run, Floor = floor, Fight = fight };
        Rooms.Add(r);
        while (Rooms.Count > Keep)
        {
            Rooms.RemoveAt(0);
        }
        while (r.Tries.Count > MostTries)
        {
            r.Tries.RemoveAt(0);
        }
        return r;
    }

    private static string Out(string s) => s.Length == 0 ? "-" : Uri.EscapeDataString(s);

    private static string In(string s) => s == "-" ? "" : Uri.UnescapeDataString(s);

    private static bool Int(string s, out int n) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);

    /// <summary>Once, at the main menu.</summary>
    internal static void Read()
    {
        if (Store.Text(File) is not { } text)
        {
            return;
        }
        try
        {
            ReloadRoom room = null;
            ReloadTry t = null;
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = line.Split(' ');
                if (p[0] == "room" && p.Length == 5 && Int(p[2], out int floor))
                {
                    Rooms.Add(room = new ReloadRoom { Run = In(p[1]), Floor = floor, Fight = In(p[3]), Door = In(p[4]) });
                    t = null;
                }
                else if (p[0] == "try" && p.Length == 5 && room != null && Int(p[2], out int door) && Int(p[3], out int share))
                {
                    room.Tries.Add(t = new ReloadTry { End = p[1] == "-" ? ReloadTry.Left : p[1], Door = door, Share = share, Void = p[4] == "v" }); // without an end: the game was closed in the middle of it
                    string[] w = p[4].TrimStart('w').Split('/');
                    if (p[4].StartsWith('w') && w.Length == 2 && Int(w[0], out int until) && Int(w[1], out int aside))
                    {
                        (t.Near, t.Until, t.Aside) = (true, until, aside);
                    }
                }
                else if (p[0] == "p" && p.Length == 6 && t != null && Int(p[1], out int seat) && Int(p[2], out int round))
                {
                    t.Plays.Add(new ReloadPlay { Seat = seat, Round = round, Star = p[3] == "1", What = In(p[4]), Target = In(p[5]) });
                }
            }
        }
        catch (UriFormatException e)
        {
            MegaCrit.Sts2.Core.Logging.Log.Warn($"[{Entry.Id}] {File} is damaged, the rest of it is not used: {e.Message}", 1);
        }
    }

    /// <summary>After every play: the game can be closed in the middle of a fight.</summary>
    /// <param name="now">The try that is being played, written as unfinished.</param>
    internal static void Save(ReloadRoom of = null, ReloadTry now = null)
    {
        var lines = new List<string>();
        foreach (ReloadRoom r in Rooms)
        {
            lines.Add(FormattableString.Invariant($"room {Out(r.Run)} {r.Floor} {Out(r.Fight)} {Out(r.Door)}"));
            foreach (ReloadTry t in ReferenceEquals(r, of) && now != null ? r.Tries.Append(now) : r.Tries)
            {
                lines.Add(FormattableString.Invariant($"try {Out(t.End)} {t.Door} {t.Share} {(t.Near ? $"w{t.Until}/{t.Aside}" : t.Void ? "v" : "0")}"));
                lines.AddRange(t.Plays.Select(static p => FormattableString.Invariant($"p {p.Seat} {p.Round} {(p.Star ? 1 : 0)} {Out(p.What)} {Out(p.Target)}")));
            }
        }
        Store.Save(File, string.Join('\n', lines) + "\n");
    }
}
