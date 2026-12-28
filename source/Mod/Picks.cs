using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;

namespace SpireCoach;

/// <summary>
/// The open card prompt as it stands now: what the player has picked in it, which cards it offers and, with teammates, what they have done to the fight meanwhile.
/// Whenever one of these changes the prompt is asked anew, with his picks. A card that had a star when he picked it keeps the star; the other stars are always the
/// network's picks after his.
/// </summary>
internal static class Picks
{
    private static SelectionPrompt _prompt;
    private static long _sig, _cards, _nextLook, _board, _boardNow, _movedAt, _movedSince;
    private static int _offered;

    /// <summary>All he has picked.</summary>
    private static List<CardModel> _picked = new List<CardModel>();

    /// <summary>The picks the question is asked with. In the hand a click beyond the limit takes the place of the last pick, so there the question for a full hand is the one for that last
    /// place. The same for a prompt for a single card.</summary>
    internal static List<CardModel> Asked { get; private set; } = new List<CardModel>();

    /// <summary>Picked cards that had a star when they were picked.</summary>
    internal static readonly List<CardModel> Kept = new List<CardModel>();

    /// <summary>Stars of the answer before, pale until the new one is there.</summary>
    internal static readonly List<CardModel> Fading = new List<CardModel>();

    /// <summary>A teammate has changed the fight and it has not come to rest: the shown stars are for the board before.</summary>
    internal static bool Stale { get; private set; }

    /// <summary>He has picked something: "take none" is over.</summary>
    internal static bool Any => _picked.Count > 0;

    /// <summary>The network has been asked with all he has picked, and it wants no more: "enough, confirm".</summary>
    internal static bool Enough => Any && Asked.Count == _picked.Count && Advisor.Kind == DecisionKind.CardSelect && Advisor.Plan.Count == 0
        && Advisor.Ranking.Count > 0 && Advisor.Ranking[0].A.Verb == Verb.ConfirmSelection;

    /// <summary>No more cards can be taken: there is nothing to ask.</summary>
    internal static bool Full { get; private set; }

    internal static bool Has(CardModel c) => Holds(_picked, c);

    internal static bool Holds(List<CardModel> all, CardModel c) => all.Exists(x => ReferenceEquals(x, c));

    /// <summary>A card out of <paramref name="all"/> that is the same for the player; the very card first.</summary>
    internal static CardModel Same(List<CardModel> all, CardModel c)
    {
        if (all.Count == 0 || c == null)
        {
            return null;
        }
        if (Holds(all, c))
        {
            return c;
        }
        string face = CardClassKey.Of(c);
        return all.Find(x => CardClassKey.Of(x) == face);
    }

    internal static void Reset()
    {
        _prompt = null;
        _picked.Clear();
        Asked.Clear();
        Kept.Clear();
        Fading.Clear();
        Stale = Full = false;
    }

    private static bool InHand(SelectionPrompt p) => p.Kind is CardSelectKind.Hand or CardSelectKind.HandDiscard or CardSelectKind.HandUpgrade;

    /// <summary>The number of this state of the prompt, in every frame. It changes when the prompt has to be asked anew.</summary>
    internal static long Look(SelectionPrompt p, RunState run, Player me, long now)
    {
        bool begins = !ReferenceEquals(p, _prompt);
        if (begins)
        {
            Reset();
            _prompt = p;
        }
        else if (Prompts.Closing(p))
        {
            return _sig; // answered: the cards are on their way
        }
        List<CardModel> picked = Prompts.Picked(p);
        bool other = !picked.SequenceEqual(_picked);
        if (begins || other || now >= _nextLook)
        {
            _nextLook = now + 100;
            LookAtCards(p);
        }
        LookAtBoard(run, me, now, begins);
        int most = Math.Min(p.ExpectMax, _offered);
        List<CardModel> asked = p.ExpectMax == 1 ? new List<CardModel>() : InHand(p) && picked.Count >= p.ExpectMax ? picked.Take(p.ExpectMax - 1).ToList() : picked;
        long sig = 53 * 1000003L + p.Serial;
        unchecked
        {
            sig = sig * 31 + _cards;
            sig = sig * 31 + _board;
            foreach (CardModel c in asked)
            {
                sig = sig * 1000003 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c);
            }
        }
        if (!begins && sig != _sig)
        {
            Moves(asked, picked, asked.Count >= most ? int.MaxValue : p.ExpectMax - asked.Count);
        }
        if (other)
        {
            Choices.Reset();
        }
        (_sig, _picked, Asked, Full) = (sig, picked, asked, _offered > 0 && asked.Count >= most);
        return sig;
    }

    /// <summary>From one state to the next: which stars stay on picked cards, and which of the others are still wanted (pale) while the new answer is on its way. With the full number picked
    /// no answer comes any more: then all the others stay pale, so that he sees which ones the network would have taken.</summary>
    /// <param name="left">so many cards can still be wanted</param>
    private static void Moves(List<CardModel> asked, List<CardModel> picked, int left)
    {
        List<CardModel> open = Advisor.Ranking.Count > 0 ? Advisor.Plan.ToList() : Fading.ToList();
        foreach (CardModel c in asked.Where(static c => !Holds(Asked, c)))
        {
            if (Same(open, c) is { } star)
            {
                Kept.Add(c);
                open.RemoveAll(x => ReferenceEquals(x, star));
            }
        }
        List<CardModel> back = Kept.Where(c => !Holds(asked, c)).ToList(); // put back: wanted once more
        Kept.RemoveAll(c => !Holds(asked, c));
        open.InsertRange(0, back);
        Fading.Clear();
        Fading.AddRange(open.Where(c => !Holds(picked, c)).Distinct<CardModel>(ReferenceEqualityComparer.Instance).Take(Math.Max(0, left)));
    }

    private static void LookAtCards(SelectionPrompt p)
    {
        List<CardModel> all = RemoteCandidates.Rebuild(p);
        long h = 11;
        unchecked
        {
            foreach (CardModel c in all ?? new List<CardModel>())
            {
                h = h * 1000003 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c);
                h = h * 31 + c.CurrentUpgradeLevel;
                h = h * 31 + (c.Enchantment == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c.Enchantment));
                h = h * 31 + (c.Affliction == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c.Affliction));
            }
        }
        (_cards, _offered) = (h, all?.Count ?? 0);
    }

    /// <summary>With teammates the fight goes on while the prompt is open. Every blow of theirs is a new board: it is asked when the board has been quiet for a tenth of a second,
    /// or after a whole one.</summary>
    private static void LookAtBoard(RunState run, Player me, long now, bool begins)
    {
        if (run.Players.Count < 2 || CombatManager.Instance?.IsInProgress != true)
        {
            _board = 0;
            Stale = false;
            return;
        }
        long board = Advisor.BoardSignature(run, me);
        if (begins || _board == 0 || board == _board)
        {
            _board = _boardNow = board;
            Stale = false;
            return;
        }
        if (!Stale)
        {
            (Stale, _movedSince) = (true, now);
        }
        if (board != _boardNow)
        {
            (_boardNow, _movedAt) = (board, now);
        }
        if (now - _movedAt >= 100 || now - _movedSince >= 1000)
        {
            _board = board;
            Stale = false;
        }
    }

    /// <summary>The cards with a gold star: the picked ones that had it, and what the network would take now. For a last place that is already filled with an equal card the star is on that one.</summary>
    internal static List<CardModel> Stars()
    {
        var stars = Kept.ToList();
        List<CardModel> plan = Advisor.Plan.ToList();
        foreach (CardModel last in _picked.Where(static c => !Holds(Asked, c)))
        {
            if (Same(plan, last) is { } star)
            {
                plan.RemoveAll(x => ReferenceEquals(x, star));
                stars.Add(last);
            }
        }
        stars.AddRange(plan.Where(c => !Holds(stars, c)));
        return stars;
    }

    /// <summary>The card a mark of this option stands on, when he has picked an equal one in its place.</summary>
    internal static CardModel Instead(CardModel c) => _prompt is { ExpectMax: 1 } && _picked.Count > 0 ? Same(_picked, c) ?? c : c;
}
