namespace SpireCoach;

/// <summary>One player's health in a fight, for the line at its end (<see cref="Journal"/>).</summary>
internal sealed class FightHealth
{
    internal readonly int Start;
    internal int Last, Lost;

    internal FightHealth(int start) => Start = Last = start;

    /// <summary>The health of this moment. When the run is given up the game kills everybody at once: that is no damage, the health of the moment before stays.
    /// <paramref name="end"/>: the fight is over; healing after a won fight does not count.</summary>
    internal void Now(int hp, bool givenUp, bool end = false)
    {
        if (givenUp)
        {
            return;
        }
        Lost += Math.Max(0, Last - hp);
        Last = end ? Math.Min(Last, hp) : hp;
    }

    /// <summary>How a fight ended, one word (scripts read these lines). <paramref name="here"/>: the run is still the same one; else the player went to the menu or loaded it again.</summary>
    internal static string How(bool givenUp, bool dead, bool here) => givenUp ? "given_up" : dead ? "lost" : here ? "won" : "left";
}

/// <summary>
/// Cards that need something only one character gets by himself: the stars of the Regent (a cost: without any the card can never be played), Osty of the
/// Necrobinder (his attacks do nothing without him), the orbs of the Defect (evoking nothing does nothing). They are offered to others by some events and relics,
/// and there the network recommended them now and then.
/// </summary>
internal static class Needs
{
    private static HashSet<string> Set(string names) => new HashSet<string>(names.Split(' '));

    internal static readonly HashSet<string> StarCards = Set("BIG_BANG CONVERGENCE GATHER_LIGHT GENESIS GLOW HIDDEN_CACHE KNOCKOUT_BLOW SHINING_STRIKE SOLAR_STRIKE VENERATE");
    internal static readonly HashSet<string> StarRelics = Set("DIVINE_DESTINY DIVINE_RIGHT LUNAR_PASTRY");

    internal static readonly HashSet<string> OstyUsers = Set("BONE_SHARDS CALCIFY FETCH FLATTEN HIGH_FIVE POKE PROTECTOR RATTLE RIGHT_HAND_HAND SACRIFICE SIC_EM SNAP SQUEEZE SWEEPING_GAZE UNLEASH");
    internal static readonly HashSet<string> OstyCards = Set("AFTERLIFE BODYGUARD CLEANSE DEVOUR_LIFE DIRGE INVOKE LEGION_OF_BONE NECRO_MASTERY PULL_AGGRO REANIMATE SPUR");
    internal static readonly HashSet<string> OstyRelics = Set("BOUND_PHYLACTERY PHYLACTERY_UNBOUND");

    internal static readonly HashSet<string> OrbUsers = Set("DUALCAST MULTI_CAST QUADCAST");
    internal static readonly HashSet<string> OrbCards = Set("BALL_LIGHTNING CHAOS CHILL COLD_SNAP CONSUMING_SHADOW COOLHEADED DARKNESS FUSION GLACIER GLASSWORK HIBERNATE ICE_LANCE LIGHTNING_ROD METEOR_STRIKE NULL RAINBOW " +
        "REFRACT SHADOW_SHIELD SPINNER STORM TEMPEST THE_MAGICIAN TRASH_TO_TREASURE ZAP");
    internal static readonly HashSet<string> OrbRelics = Set("CRACKED_CORE INFUSED_CORE SYMBIOTIC_VIRUS");

    /// <summary>What this card needs and neither deck nor relics ever give; "": nothing. <paramref name="stars"/>: it costs stars.</summary>
    internal static string Lacks(string card, bool stars, IReadOnlyCollection<string> deck, IReadOnlyCollection<string> relics)
    {
        bool None(HashSet<string> cards, HashSet<string> from) => !deck.Any(cards.Contains) && !relics.Any(from.Contains);
        return stars && None(StarCards, StarRelics) ? "stars" : OstyUsers.Contains(card) && None(OstyCards, OstyRelics) ? "Osty" : OrbUsers.Contains(card) && None(OrbCards, OrbRelics) ? "orbs" : "";
    }
}
