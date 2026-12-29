using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using SpireHost.Driver;

namespace SpireCoach;

/// <summary>
/// Potions that would do nothing at all in this very moment, by the game's own code (the same in v0.111.1 and v0.115.0). The network starred such a one now and then: "keep the hand" although a
/// relic keeps it anyway. Only what is certain is here; every other potion stays with the network.
/// </summary>
internal static class IdlePotions
{
    /// <summary>
    /// Stable Serum: the only thing it does is that the hand is not discarded, which Runic Pyramid and Well-Laid Plans do for the whole fight. Fortifier: twice the block of its target, and there is
    /// none. Blessing of the Forge: upgrades the cards in the hand, and none can be upgraded. Not while a relic of the drinker does something with every potion that is used.
    /// </summary>
    internal static bool Is(PotionModel potion, Player me, Creature target)
    {
        if (potion is not (StableSerum or Fortifier or BlessingOfTheForge) || target?.Player is not { PlayerCombatState: { } fight } who
            || me.Relics.Any(static r => r is ReptileTrinket or BeltBuckle))
        {
            return false;
        }
        return potion switch
        {
            StableSerum => who.Relics.Any(static r => r is RunicPyramid { IsMelted: false }) || target.Powers.Any(static p => p is WellLaidPlansPower),
            Fortifier => target.Block <= 0,
            _ => fight.Hand.Cards.All(static c => !c.IsUpgradable),
        };
    }

    /// <summary>Takes these potions off the list of a fight; the star goes to the best other move, and the shares of the others are counted without them. When nothing else was named everything
    /// stays: rather a star that brings nothing than none. Returns the words for the log.</summary>
    internal static string Leave(List<Advisor.Ranked> ranking, Player me)
    {
        if (me == null)
        {
            return "";
        }
        List<Advisor.Ranked> idle = ranking.Where(r => r.A.Verb == Verb.UsePotion && r.A.Target.Kind == RefKind.Creature && Is(PassedPotions.Of(me, r.A), me, r.A.Target.Creature)).ToList();
        float rest = ranking.Where(r => !idle.Contains(r)).Sum(static r => r.P);
        if (idle.Count == 0 || rest <= 0)
        {
            return "";
        }
        ranking.RemoveAll(idle.Contains);
        foreach (Advisor.Ranked r in ranking)
        {
            r.P /= rest;
        }
        return string.Concat(idle.Select(r => $" | does nothing now: {PassedPotions.Of(me, r.A)?.Id.Entry},{r.P:0.00}"));
    }
}
