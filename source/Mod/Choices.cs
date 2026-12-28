using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>Where the number on an option comes from. The display (<see cref="Choices"/>, Hud) only draws what it gets from here, so another
/// source needs one more class and one line in <see cref="Choices.SourceFor"/>.</summary>
internal abstract class Numbers
{
    /// <summary>The value of an option; NaN: this source says nothing about it.</summary>
    internal abstract float Of(Advisor.Ranked r);

    /// <summary>As it is written on the screen; "": no number.</summary>
    internal abstract string Text(Advisor.Ranked r, float value, bool star);

    /// <summary>So close to the starred one that both get the star.</summary>
    internal abstract bool AsGood(Advisor.Ranked r, float value, Advisor.Ranked first, float best);

    /// <summary>The number has to catch the eye.</summary>
    internal virtual bool Warn(float value) => false;

    internal virtual int MaxStars => 3;

    internal virtual int MaxNumbers => int.MaxValue;

    /// <summary>"Take nothing" can be as good as an option and then gets a star like one.</summary>
    internal virtual bool NothingCounts => false;
}

/// <summary>The network's probability, or the rating in the style of winners: a share of 100 %.</summary>
internal sealed class ShareNumbers : Numbers
{
    internal override float Of(Advisor.Ranked r)
    {
        if (!Advisor.Ranking.Any(static x => x.Taken))
        {
            return r.Number;
        }
        // Relics of a chest that teammates took are out: the shares of what is left.
        float left = Advisor.Ranking.Where(static x => !x.Taken && !Choices.Potion(x)).Sum(static x => x.P);
        return r.Taken || left <= 0 ? float.NaN : r.P / left;
    }

    /// <summary>Below 5 % a number says nothing; the cards of a card reward always keep theirs.</summary>
    internal override string Text(Advisor.Ranked r, float value, bool star) =>
        star || value >= 0.05f || r.A.Verb == Verb.PickOfferCard ? $"{Math.Round(100.0 * value)}%" : "";

    internal override bool AsGood(Advisor.Ranked r, float value, Advisor.Ranked first, float best) => value >= 0.8f * best;
}

/// <summary>Card rewards, one card to upgrade or to remove: what an option costs against the best one in points of win chance
/// (0.01 = one point). Close to the best: a star without a number. At card rewards the others carry a small number, at
/// removals the three best others; one that costs much stands out while the player points at the card, and only then (Hud). What "close" and "much" are depends on the number of
/// players, because one card of one player moves the chance of a team less: "star" and "warn" in the file with the points.</summary>
internal sealed class PointNumbers : Numbers
{
    private static bool Solo => MegaCrit.Sts2.Core.Runs.RunManager.Instance?.State?.Players.Count is null or < 2;

    private static double Star => Solo ? Settings.PointLimits.StarSolo : Settings.PointLimits.StarMulti;

    private static double WarnFrom => Solo ? Settings.PointLimits.WarnSolo : Settings.PointLimits.WarnMulti;

    internal override float Of(Advisor.Ranked r) => r.Points;

    /// <summary>Whole points, in a team one decimal below two points; always rounded down, so a number never says more than it costs.</summary>
    internal static string Cost(float value)
    {
        double points = 100.0 * value + 1e-4;
        return !Solo && points < 2
            ? "\u2212" + (Math.Floor(10 * points) / 10).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%"
            : $"\u2212{Math.Max(1, (int)Math.Floor(points))}%";
    }

    /// <summary>No number that would round to nothing: such an option is simply not named.</summary>
    internal override string Text(Advisor.Ranked r, float value, bool star) =>
        star || !(Advisor.Kind == DecisionKind.CardReward || Advisor.Prompt == CardSelectKind.DeckRemoval) || 100.0 * value + 1e-4 < (Solo ? 1 : 0.1) ? "" : Cost(value);

    /// <summary>As good as the best one.</summary>
    internal static bool Near(float value, float best = 0) => value <= best + Star + 1e-6;

    /// <summary>
    /// In a team a card reward of act 1 hardly moves the win chance, so by the points alone two or three of three cards were "as good" (143 real
    /// rewards: 2.0 stars on average, all of them in 29 %). There the network must also like the option at least a third as much as the starred
    /// one, and two stars are the most: 1.3 on average, one star in 69 %.
    /// </summary>
    internal override bool AsGood(Advisor.Ranked r, float value, Advisor.Ranked first, float best) => // best: that of the starred one, which a refusal can have moved
        Near(value, best) && (Solo || Advisor.Kind != DecisionKind.CardReward || 3 * r.P >= first.P - 1e-6);

    internal static bool Costly(float value) => value >= WarnFrom - 1e-6;

    internal override bool Warn(float value) => Costly(value);

    /// <summary>A deck has many cards about as good: the three best will do.</summary>
    internal override int MaxStars => Advisor.Kind != DecisionKind.CardReward ? 3 : Solo ? int.MaxValue : 2;

    /// <summary>A deck has thirty cards: numbers on the best of them only.</summary>
    internal override int MaxNumbers => Advisor.Kind == DecisionKind.CardReward ? int.MaxValue : 3;

    internal override bool NothingCounts => true;
}

/// <summary>What stands on the options of a choice: outside fights a number on each and a star on the best (or the two or three best).</summary>
internal static class Choices
{
    internal readonly record struct Mark(Advisor.Ranked R, string Number, bool Star, bool Warn = false)
    {
        /// <summary>The option brings a curse: a warning in red, whether it is recommended or not.</summary>
        internal bool Curse => R.Curse.Length > 0 && !R.Taken;

        /// <summary>The card the mark stands on: another copy of the option's card when several copies are to be taken.</summary>
        internal CardModel Card { get; init; } = R.A.Verb is Verb.SelectCard or Verb.PickOfferCard ? R.A.Source.Card as CardModel : null;
    }

    private static readonly Numbers Shares = new ShareNumbers(), Points = new PointNumbers();

    private static Numbers SourceFor(DecisionKind kind) => Advisor.ByPoints ? Points : Shares;

    private static readonly List<Mark> Shown = new List<Mark>();
    private static bool _built;

    /// <summary>The ranking or the plan changed.</summary>
    internal static void Reset() => _built = false;

    /// <summary>A fight is on: only stars on the screen, unless "战斗里显示百分比" is on.</summary>
    internal static bool InFight => CombatManager.Instance?.IsInProgress == true;

    /// <summary>The shown choice belongs to a fight (a play, or cards of the hand and the piles), not to the deck.</summary>
    internal static bool OfFight => Advisor.Kind == DecisionKind.Combat
        || (Advisor.Kind == DecisionKind.CardSelect && InFight && !(Advisor.Prompt is { } k && k.ToString().StartsWith("Deck", StringComparison.Ordinal)));

    /// <summary>Something is chosen for the deck, or a relic or a potion: these options get numbers. Map, events and rest sites only a star.</summary>
    internal static bool Numbered => !OfFight && Advisor.Kind switch
    {
        DecisionKind.CardReward or DecisionKind.Shop or DecisionKind.Treasure or DecisionKind.CardSelect => true,
        DecisionKind.Event => RelicChoice,
        _ => false,
    };

    /// <summary>An ancient (or another event) that offers relics to choose from.</summary>
    private static bool RelicChoice => Advisor.Ranking.Count(static r => r.A.Source.Kind == RefKind.EventOption && r.A.Source.EventOption?.Relic != null) >= 2;

    /// <summary>One of the ancients: each relic is there once a run, so exactly one star, never two or three.</summary>
    internal static bool Ancient => Advisor.Kind == DecisionKind.Event && RelicChoice && MegaCrit.Sts2.Core.Runs.RunManager.Instance is { State: { } run } rm
        && Advisor.Me(run) is { } me && rm.EventSynchronizer?.GetEventForPlayer(me) is AncientEventModel;

    /// <summary>Relics of the ancients that people take most often of all and that cost them about five points of win chance
    /// (2125 and 1940 offers in runs people have published).</summary>
    private static readonly HashSet<string> Traps = new HashSet<string> { "ARCANE_SCROLL", "HEFTY_TABLET" };

    private static bool Trap(Advisor.Ranked r) => r.A.Source.Kind == RefKind.EventOption && r.A.Source.EventOption?.Relic is { } relic && Traps.Contains(relic.Id.Entry);

    /// <summary>A potion can be used or thrown away during any choice: not one of its options.</summary>
    internal static bool Potion(Advisor.Ranked r) => r.A.Verb is Verb.UsePotion or Verb.DiscardPotion;

    /// <summary>Taking nothing: skip, leave, confirm without a card.</summary>
    internal static bool Nothing(Advisor.Ranked r) => r.A.Verb is Verb.Skip or Verb.Proceed or Verb.ConfirmSelection or Verb.Cancel
        || r.A.Source.Kind == RefKind.CardRewardAlt;

    /// <summary>"Skip" of a card reward: it is left lying, back to where it was opened. (Rolling again or giving it away is something else.)</summary>
    internal static bool LeavesReward(Advisor.Ranked r) => r.A.Source.Kind == RefKind.CardRewardAlt
        && r.A.Source.CardRewardAlt?.AfterSelected == MegaCrit.Sts2.Core.Entities.Rewards.PostAlternateCardRewardAction.EndSelectionAndDoNotCompleteReward;

    /// <summary>The options that get a mark, the recommended one first.</summary>
    internal static List<Mark> Marks()
    {
        if (_built)
        {
            return Shown;
        }
        _built = true;
        Shown.Clear();
        if (Advisor.Ranking.Count == 0)
        {
            return Shown;
        }
        Advisor.Ranked best = Advisor.Ranking[0];
        bool done = Advisor.Kind == DecisionKind.CardSelect && Picks.Any && Nothing(best); // "take none" is over, the check mark means "take these" by now
        if (!Numbered || Potion(best))
        {
            Shown.Add(new Mark(best, "", true));
            Shown.AddRange(Advisor.Ranking.Skip(1).Where(static r => r.Curse.Length > 0).Select(static r => new Mark(r, "", false)));
            return Shown;
        }
        Numbers source = SourceFor(Advisor.Kind);
        float top = source.Of(best);
        int stars = 0, numbers = 0;
        Advisor.Ranked second = OtherThanStrike(best);
        bool strike = Advisor.Prompt == CardSelectKind.DeckRemoval && Strike(best);
        bool several = Advisor.Several && Advisor.Plan.Count > 0;
        int most = Ancient ? 1 : source.MaxStars;
        bool traps = most == 1;
        for (int i = 0; i < Advisor.Ranking.Count; i++)
        {
            Advisor.Ranked r = Advisor.Ranking[i];
            float v = source.Of(r);
            // An option the star was moved away from (refused before, brings a curse, of no use to him) stays without a mark: its number would be the highest.
            if (Potion(r))
            {
                continue;
            }
            if (i == 0 && Picks.Enough)
            {
                Shown.Add(new Mark(r, "", true)); // these are enough: the check mark
                stars++;
                continue;
            }
            if (i == 0 && done || several && r.A.Verb == Verb.SelectCard && Picks.Has(r.A.Source.Card as CardModel))
            {
                continue; // nothing to say about it any more
            }
            if (i == 0 && float.IsNaN(v))
            {
                Shown.Add(new Mark(r, "", true)); // recommended, but this source has no number for it (roll again)
                continue;
            }
            if (float.IsNaN(v) || (i > 0 && (r.Declined || r.Lacks.Length > 0 || (Advisor.CurseMoved && v > top))))
            {
                if (r.Curse.Length > 0)
                {
                    Shown.Add(new Mark(r, "", false));
                }
                continue;
            }
            bool star = i == 0;
            if (several)
            {
                star = r.A.Verb == Verb.SelectCard && Advisor.Plan.Any(c => ReferenceEquals(c, r.A.Source.Card));
            }
            else if (i > 0 && stars < most && (source.NothingCounts || (!Nothing(best) && !Nothing(r))) && !(strike && Basic(r))) // first the Strikes, then the Defends
            {
                star = ReferenceEquals(r, second) || source.AsGood(r, v, best, float.IsNaN(top) ? 0 : top);
            }
            stars += star ? 1 : 0;
            string number = second != null && !Advisor.ByPoints || numbers >= source.MaxNumbers ? "" : source.Text(r, v, star); // "98 %" and "2 %" would contradict the two stars
            if (traps && !star && Trap(r))
            {
                number = T("常见误选");
            }
            numbers += number.Length > 0 && !star ? 1 : 0;
            if (star || number.Length > 0 || r.Curse.Length > 0)
            {
                Shown.Add(new Mark(r, number, star, source.Warn(v)));
            }
        }
        if (Shown.Count == 1 && Advisor.Ranking.Count(r => !float.IsNaN(source.Of(r)) && !Potion(r)) == 1)
        {
            Shown[0] = Shown[0] with { Number = "" }; // the only one left (teammates took the other relics): "100 %" would say nothing
        }
        if (several)
        {
            // Equal cards are one option; when two copies are to be taken the second gets its star as well.
            foreach (CardModel c in Advisor.Plan.Where(static c => !Shown.Any(m => m.Star && ReferenceEquals(m.Card, c))).ToList())
            {
                CardModel option = Advisor.OptionOf(c);
                Mark same = Shown.FirstOrDefault(m => m.R.A.Verb == Verb.SelectCard && ReferenceEquals(m.R.A.Source.Card, option));
                Advisor.Ranked row = same.R ?? Advisor.Ranking.Find(r => r.A.Verb == Verb.SelectCard && ReferenceEquals(r.A.Source.Card, option)) ?? best;
                Shown.Add((same.R != null ? same : new Mark(row, "", true)) with { Star = true, Card = c });
            }
        }
        return Shown;
    }

    private static bool Basic(Advisor.Ranked r) => r.A.Verb == Verb.SelectCard && r.A.Source.Card is CardModel { IsBasicStrikeOrDefend: true };

    private static bool Strike(Advisor.Ranked r) => Basic(r) && r.A.Source.Card is CardModel { Type: MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack };

    /// <summary>
    /// One card is to be removed and the best is a basic Strike: the best card that is neither Strike nor Defend gets a star as well when it is about
    /// as good as the best one that is no Strike. Measured in 299 simulated games: nobody ever removing a Strike won 251, the
    /// network's own choices 252. A Defend is not starred next to a Strike. Null: no such card here.
    /// </summary>
    private static Advisor.Ranked OtherThanStrike(Advisor.Ranked best)
    {
        if (Advisor.Prompt != CardSelectKind.DeckRemoval || Advisor.Several || !Strike(best))
        {
            return null;
        }
        List<Advisor.Ranked> others = Advisor.Ranking.Where(static r => r.A.Verb == Verb.SelectCard && !r.Declined && !Strike(r)).ToList();
        Advisor.Ranked first = others.FirstOrDefault(), own = others.Find(static r => !Basic(r));
        return own == null || !(Advisor.ByPoints ? PointNumbers.Near(own.Points, first.Points) : 3 * own.P >= first.P) ? null : own;
    }

    /// <summary>With two stars, on a Strike and on that other card, the points of all cards but the Strikes count from the second star: the simulated games say
    /// that not removing a Strike costs nothing, so the curve's "3.5 points behind the Strike" is too steep and would contradict the star.</summary>
    internal static void LevelRemoval()
    {
        if (Advisor.Ranking.Count == 0 || OtherThanStrike(Advisor.Ranking[0]) is not { } second || float.IsNaN(second.Points))
        {
            return;
        }
        float from = second.Points;
        foreach (Advisor.Ranked r in Advisor.Ranking.Where(static r => !Strike(r)))
        {
            r.Points = Math.Max(0, r.Points - from);
        }
    }

    /// <summary>A card reward or the shop: a card that needs something this player's deck and relics never give (<see cref="Needs"/>) gets no star and no number; the star goes to
    /// the best other option, and the points of the others count from the best that is left. When there is nothing else to take everything stays as it is.
    /// Returns the words for the log.</summary>
    internal static string LeaveUseless(RunState run, Player me, List<Advisor.Ranked> ranking)
    {
        if (me == null)
        {
            return "";
        }
        List<string> deck = me.Deck.Cards.Select(static c => c.Id.Entry).ToList(), relics = me.Relics.Select(static r => r.Id.Entry).ToList();
        foreach (Advisor.Ranked r in ranking)
        {
            CardModel c = r.A.Verb == Verb.PickOfferCard ? r.A.Source.Card as CardModel
                : r.A.Source.Kind == RefKind.ShopEntry && r.A.Source.ShopEntry is MerchantCardEntry e ? e.CreationResult?.Card : null;
            r.Lacks = c == null ? "" : Needs.Lacks(c.Id.Entry, c.HasStarCostX || c.CurrentStarCost > 0, deck, relics);
        }
        int at = ranking.FindIndex(static r => r.Lacks.Length == 0 && (!Potion(r) || FakeShop.IsThrow(r.A))); // a potion that could be drunk now is no answer to these two screens: with the star on it no number is shown
        if (at < 0 || !ranking.Exists(static r => r.Lacks.Length > 0))
        {
            ranking.ForEach(static r => r.Lacks = "");
            return "";
        }
        Advisor.Ranked star = ranking[at];
        ranking.RemoveAt(at);
        ranking.Insert(0, star);
        string words = "";
        foreach (Advisor.Ranked r in ranking.Where(static r => r.Lacks.Length > 0))
        {
            r.Points = float.NaN;
            words += $" | no {r.Lacks} for {Advisor.ActionKey(run, r.A)}";
        }
        float from = ranking.Where(static r => !float.IsNaN(r.Points)).Select(static r => r.Points).DefaultIfEmpty(0).Min();
        foreach (Advisor.Ranked r in ranking.Where(static r => !float.IsNaN(r.Points)))
        {
            r.Points -= from;
        }
        return words;
    }

    internal static IEnumerable<Advisor.Ranked> Starred() => Marks().Where(static m => m.Star).Select(static m => m.R);
}
