using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;

namespace SpireCoach;

/// <summary>
/// The event Colorful Philosophers: three rewards of one card each, all from ONE other character's cards; the player says whose. The network has a habit
/// there (Silent: the Defect in 95 of 100 cases). The star goes by what is known about each class, a weak hint and no more:
/// 1. How the runs went afterwards: 8,194 choices of people (character, ascension, health, gold and number of players held equal) and 4,668 choices the
///    network's own runs drew at random with known chances, put together. The two agree only in part (0.29 +- 0.24
///    of the people's differences show in the network's runs), and part of the people's comes from who chooses what: with the strength of the players held
///    equal the differences are smaller. Nearly sure: the Fool's cards are the worst for people. That this star beats the network's own is not shown.
/// 2. What the player has seen: after "save and quit" the same classes offer the same cards again. A reward that was opened counts by its best card (points
///    against taking nothing), the average of the class only for those nobody has looked at. This is the larger gain: in a simulation over the offers of the
///    network's runs 0.8 points in a team and 1.7 alone, out of 1.5 and 2.8 possible. Nothing is ever said about cards the player has not seen.
/// </summary>
internal static class Philosophers
{
    private const string Key = "OPTION:COLORFUL_PHILOSOPHERS.pages.INITIAL.options.", PoolEnd = "_CARD_POOL";

    internal static readonly string[] Classes = { "IRONCLAD", "SILENT", "DEFECT", "NECROBINDER", "REGENT", "FOOL" };

    /// <summary>Row: the player's character; column: whose cards; points of winning against the average of the five.</summary>
    private static readonly double[,] Worth =
    {
        { 0, 2.3, -0.9, 2.6, -0.7, -3.3 },
        { 2.7, 0, -0.9, 3.4, 0.2, -5.4 },
        { 1.6, 3.2, 0, -0.1, -0.1, -4.6 },
        { 3.4, -0.7, 0.1, 0, 0.3, -3.1 },
        { 5.5, 0.1, -0.7, 1.8, 0, -6.8 },
        { 4.5, -1.8, -4.6, 1.5, 0.4, 0 },
    };

    // What the three rewards together usually bring (points of the best card against nothing): a part of the player's character and a part of the class,
    // alone and with others; and how it is spread over the common, the uncommon and the rare reward.
    private static readonly double[] MineSolo = { 3.7, 1.0, 3.7, 3.4, 2.4, 3.2 }, TheirsSolo = { 2.0, 3.5, 3.9, 3.2, 2.5, 2.2 };
    private static readonly double[] MineTeam = { 1.8, 1.2, 2.5, 1.8, 1.6, 1.7 }, TheirsTeam = { 1.5, 1.9, 2.3, 1.7, 1.9, 1.3 };
    private static readonly double[] Share = { 0.42, 0.31, 0.27 };

    /// <summary>How far such points can be trusted here against the class averages. Two measurements on the 4,668 runs: 1.65 +- 0.68 alone and -0.04 +- 0.41 in a
    /// team (by the offered cards' usual worth), 0.77 +- 0.39 and 0.67 +- 0.54 (by the cards drawn). Without weight once all classes were opened.</summary>
    private const double TrustSolo = 1.0, TrustTeam = 0.5;

    /// <summary>One opened reward: what its best card brings, and its kind (0 common, 1 uncommon, 2 rare).</summary>
    internal readonly record struct Reward(double Gain, int Rarity);

    private static string _where = "";
    private static readonly Dictionary<string, Dictionary<string, Reward>> Opened = new Dictionary<string, Dictionary<string, Reward>>();

    /// <summary>The star of the event on the screen goes by this rule; <see cref="Knows"/>: also by rewards the player has opened before.</summary>
    internal static bool Rules { get; private set; }

    internal static bool Knows { get; private set; }

    /// <summary>What each class is worth (points, only the differences count). Null: a character or a class that is not of the game itself.</summary>
    internal static double[] Values(string mine, bool solo, IReadOnlyList<string> offered, IReadOnlyDictionary<string, Dictionary<string, Reward>> opened)
    {
        int me = Array.IndexOf(Classes, mine);
        int[] at = offered.Select(static c => Array.IndexOf(Classes, c)).ToArray();
        if (me < 0 || at.Length < 2 || at.Any(i => i < 0 || i == me))
        {
            return null;
        }
        double trust = solo ? TrustSolo : TrustTeam;
        double[] theirs = solo ? TheirsSolo : TheirsTeam;
        double usual = (solo ? MineSolo : MineTeam)[me] + theirs.Where((_, c) => c != me).Average(); // one yardstick for all classes
        double[] extra = offered.Select(c => opened.TryGetValue(c, out var r) && r.Count > 0 ? r.Values.Sum(x => x.Gain - Share[Math.Clamp(x.Rarity, 0, 2)] * usual) : double.NaN).ToArray();
        double[] closed = offered.Select(c => opened.TryGetValue(c, out var r) ? Math.Max(0, 1 - r.Values.Sum(static x => Share[Math.Clamp(x.Rarity, 0, 2)])) : 1).ToArray(); // the average of a class speaks only for its rewards nobody has looked at
        double deck = extra.Where(static x => !double.IsNaN(x)).DefaultIfEmpty(0).Average() * 0.15; // a weak deck finds more everywhere; measured: 14 % (alone) and 17 % (team) of "more than usual" is common to the rewards of a visit
        return at.Select((c, i) => Worth[me, c] * closed[i] + trust * (double.IsNaN(extra[i]) ? deck : extra[i])).ToArray();
    }

    private static string Where(RunState run) => $"{Advisor.RunId(run)}/{Advisor.Me(run)?.Character.Id.Entry}/{run.CurrentActIndex}/{run.TotalFloor}";

    private static bool Here(RunState run) => run?.CurrentRoom is EventRoom && RunManager.Instance?.EventSynchronizer?._canonicalEvent is ColorfulPhilosophers;

    /// <summary>Puts the classes in the order of <see cref="Values"/>. <paramref name="all"/>: how many options the event has; the answer has to name them all.
    /// Returns the words for the log, "" when it is another event. The P of the options is this rule's afterwards, not the network's (that stands in the words).</summary>
    internal static string Order(RunState run, Player me, List<Advisor.Ranked> ranking, int all)
    {
        Rules = Knows = false;
        var options = ranking.Select(r => (R: r, Name: Advisor.ActionKey(run, r.A))).Where(static x => x.Name.StartsWith(Key, StringComparison.Ordinal)).ToList();
        if (me == null || options.Count < 2 || options.Count != all)
        {
            return "";
        }
        if (_where != Where(run))
        {
            Opened.Clear();
            _where = Where(run);
        }
        List<string> offered = options.Select(static x => x.Name[Key.Length..]).ToList();
        if (Values(me.Character.Id.Entry, run.Players.Count < 2, offered, Opened) is not { } v)
        {
            return "";
        }
        string model = $" | philosophers: model {offered[0]},{options[0].R.P:0.00}; ";
        double best = v.Max(), sum = v.Sum(x => Math.Exp((x - best) / 2));
        for (int i = 0; i < v.Length; i++)
        {
            options[i].R.P = (float)(Math.Exp((v[i] - best) / 2) / sum); // only for the order
        }
        List<Advisor.Ranked> order = ranking.OrderByDescending(r => options.Exists(x => ReferenceEquals(x.R, r)) ? r.P : -1).ToList();
        ranking.Clear();
        ranking.AddRange(order);
        Rules = true;
        Knows = offered.Exists(static c => Opened.TryGetValue(c, out var r) && r.Count > 0);
        return model + string.Join(", ", offered.Select((c, i) => $"{c} {v[i]:+0.0;-0.0}{(Opened.TryGetValue(c, out var r) ? $" (opened {r.Count}: {r.Values.Sum(static x => x.Gain):0.0})" : "")}"));
    }

    /// <summary>A card reward of this event is on the screen, its options have their points: what was really there is remembered for the next look at the classes.</summary>
    internal static void Seen(RunState run, List<Advisor.Ranked> ranking)
    {
        Advisor.Ranked nothing = ranking.Find(static r => r.A.Verb == Verb.ChooseOption && !float.IsNaN(r.Points));
        List<CardModel> cards = ranking.Where(static r => r.A.Verb == Verb.PickOfferCard).Select(static r => r.A.Source.Card as CardModel).ToList();
        if (nothing == null || cards.Count == 0 || cards.Contains(null) || !Here(run))
        {
            return;
        }
        if (_where != Where(run))
        {
            Opened.Clear();
            _where = Where(run);
        }
        string pool = cards[0].Pool.Id.Entry;
        if (!pool.EndsWith(PoolEnd, StringComparison.Ordinal) || cards.Exists(c => c.Pool.Id.Entry != pool))
        {
            return; // colourless cards or a mixed reward: not of the event
        }
        string name = pool[..^PoolEnd.Length];
        if (!Opened.TryGetValue(name, out var rewards))
        {
            Opened[name] = rewards = new Dictionary<string, Reward>();
        }
        int rarity = cards.Max(static c => c.Rarity switch { CardRarity.Rare => 2, CardRarity.Uncommon => 1, _ => 0 });
        rewards[rarity.ToString()] = new Reward(100 * nothing.Points, rarity); // one reward of each kind: looked at again, or rolled again (Driftwood), it takes the place of the old one
    }
}
