using System.Globalization;

namespace SpireCoach;

/// <summary>
/// What the advisor remembers about a run beyond the run's current session: cards refused at upgrades and removals, potions passed over in a
/// fight, how often a fight was begun. It survives a reload and a restart of the game. One small text file in the mod's storage, the last 20 runs, no
/// names and no ids: a run is its seed and the number of players.
/// </summary>
internal static class RunMemory
{
    internal sealed class Run
    {
        internal string Id = "";
        /// <summary>(kind of choice, card) -> the floor of the refusal.</summary>
        internal readonly Dictionary<(string Kind, string Card), int> Refused = new Dictionary<(string, string), int>();
        internal readonly HashSet<(int Floor, string Fight, string Potion)> Potions = new HashSet<(int, string, string)>();
        internal readonly Dictionary<(int Floor, string Fight), int> Tries = new Dictionary<(int, string), int>();

        /// <summary>The run stands on this floor now. Later ones have not happened: an older save, or a new run with the same seed.</summary>
        internal void At(int floor)
        {
            bool gone = Potions.RemoveWhere(p => p.Floor > floor) > 0;
            foreach (var k in Tries.Keys.Where(k => k.Floor > floor).ToList())
            {
                gone |= Tries.Remove(k);
            }
            if (gone)
            {
                Save();
            }
        }
    }

    private const int Keep = 20;
    private const string File = "runs.txt";
    private static readonly List<Run> Runs = new List<Run>(); // the newest last

    internal static Run Of(string id)
    {
        Run r = Runs.Find(x => x.Id == id);
        if (r == null)
        {
            r = new Run { Id = id };
        }
        else if (ReferenceEquals(r, Runs[^1]))
        {
            return r;
        }
        Runs.Remove(r);
        Runs.Add(r);
        while (Runs.Count > Keep)
        {
            Runs.RemoveAt(0);
        }
        return r;
    }

    private static string Out(string s) => Uri.EscapeDataString(s ?? "");

    private static string In(string s) => Uri.UnescapeDataString(s);

    /// <summary>Once, at the main menu.</summary>
    internal static void Read()
    {
        if (Store.Text(File) is not { } text)
        {
            return;
        }
        try
        {
            Run r = null;
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = line.Split(' ');
                if (p[0] == "run" && p.Length == 2)
                {
                    Runs.Add(r = new Run { Id = In(p[1]) });
                }
                else if (r == null || p.Length != 4)
                {
                    continue; // a damaged line costs one entry, not the file
                }
                else if (p[0] == "refused" && int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int floor))
                {
                    r.Refused[(In(p[1]), In(p[2]))] = floor;
                }
                else if (int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out floor))
                {
                    if (p[0] == "potion")
                    {
                        r.Potions.Add((floor, In(p[2]), In(p[3])));
                    }
                    else if (p[0] == "try" && int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    {
                        r.Tries[(floor, In(p[2]))] = n;
                    }
                }
            }
        }
        catch (UriFormatException e)
        {
            MegaCrit.Sts2.Core.Logging.Log.Warn($"[{Entry.Id}] {File} is damaged, the rest of it is not used: {e.Message}", 1);
        }
    }

    internal static void Save()
    {
        var lines = new List<string>();
        foreach (Run r in Runs)
        {
            lines.Add("run " + Out(r.Id));
            lines.AddRange(r.Refused.Select(static x => FormattableString.Invariant($"refused {Out(x.Key.Kind)} {Out(x.Key.Card)} {x.Value}")));
            lines.AddRange(r.Potions.Select(static x => FormattableString.Invariant($"potion {x.Floor} {Out(x.Fight)} {Out(x.Potion)}")));
            lines.AddRange(r.Tries.Select(static x => FormattableString.Invariant($"try {x.Key.Floor} {Out(x.Key.Fight)} {x.Value}")));
        }
        Store.Save(File, string.Join('\n', lines) + "\n");
    }
}
