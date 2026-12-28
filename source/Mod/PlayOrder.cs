#nullable enable
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace SpireCoach;

/// <summary>
/// The network often wants to play several attacks this turn and has no opinion about their order (Strike 0.50, Strike 0.29, Kingly Punch
/// 0.20). The star then goes to the one a person expects first: the highest damage. Only where the order was shown not to matter: both
/// cards, everything on both sides and the relics must be on lists that the real engine confirmed (both orders played in copies of the
/// position, the same state afterwards), both can be paid for together, and neither kills the enemy alone.
/// </summary>
public static class PlayOrder
{
    /// <summary>The card to star instead of <paramref name="star"/>, or <paramref name="star"/> itself.</summary>
    public static CardModel First(Player p, Creature foe, CardModel star, IEnumerable<CardModel> close)
    {
        if (p.Creature.CombatState is not { } cs || !Trusted(p.Creature.Powers, OrderRules.OwnPowers) || !p.Relics.All(r => OrderRules.Relics.Contains(r.Id.Entry))
            || !cs.Enemies.Where(e => e.IsAlive).All(e => Trusted(e.Powers, OrderRules.FoePowers)))
        {
            return star;
        }
        List<KillStep> steps = KillCheck.Steps(p, foe, OrderRules.Cards);
        KillStep? best = steps.FirstOrDefault(s => ReferenceEquals(s.Card, star));
        if (best == null || !Plain(best))
        {
            return star;
        }
        KillStep first = best;
        foreach (CardModel c in close)
        {
            KillStep? s = steps.FirstOrDefault(x => ReferenceEquals(x.Card, c));
            if (s != null && Plain(s) && s.Damage > first.Damage && Together(p, foe, best, s))
            {
                first = s;
            }
        }
        return first.Card!;
    }

    /// <summary>Both can be paid for this turn, and neither kills the enemy alone (then the order decides what is left over).</summary>
    public static bool Together(Player p, Creature foe, KillStep a, KillStep b) =>
        a.Card != null && b.Card != null && a.EnergyLater + b.EnergyLater <= p.PlayerCombatState!.Energy && a.StarsLater + b.StarsLater <= p.PlayerCombatState.Stars
        && a.Damage < foe.CurrentHp + foe.Block && b.Damage < foe.CurrentHp + foe.Block;

    private static bool Plain(KillStep s) => s.Card!.TargetType == TargetType.AnyEnemy && s.Card.Enchantment == null && s.Modifiers.All(OrderRules.Modifiers.Contains);

    private static bool Trusted(IEnumerable<PowerModel> powers, HashSet<string> set) => powers.All(w => set.Contains(w.Id.Entry));
}
