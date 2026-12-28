#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using SpireHost;

namespace SpireCoach;

/// <summary>One card or potion of a kill sequence.</summary>
public sealed class KillStep
{
    public CardModel? Card;
    public PotionModel? Potion;
    public int PerHit, Hits, Energy, Stars;
    /// <summary>What it costs after another card: something that makes only the next card cheaper is used up by then.</summary>
    public int EnergyLater, StarsLater;
    public List<string> Modifiers = new List<string>();
    public int Damage => PerHit * Hits;
    public string Id => (Card?.Id ?? Potion!.Id).Entry;
    public string Title => Card != null ? Card.Title : Potion!.Title.GetFormattedText();
    public object Source => (object?)Card ?? Potion!;
}

/// <summary>"This player can kill this enemy now, with exactly these cards."</summary>
public sealed class KillClaim
{
    public Creature Foe = null!;
    public List<KillStep> Steps = new List<KillStep>();
}

/// <summary>
/// Kills that can be promised. The damage of every card and potion is the game's own (Hook.ModifyDamage: strength, weak, vulnerable,
/// intangible, caps, relics, enchantments, all of them). A promise is a concrete sequence, and only made from cards, modifiers, powers and
/// relics for which it was confirmed in many real positions; anything else: nothing is said. It never says that a kill is impossible.
/// Nothing in the game is changed.
/// </summary>
public static class KillCheck
{
    /// <summary>What each hand card / potion of <paramref name="p"/> does to <paramref name="foe"/> if used first.</summary>
    public static List<KillStep> Steps(Player p, Creature foe, HashSet<string>? only = null)
    {
        var steps = new List<KillStep>();
        var pcs = p.PlayerCombatState;
        ICombatState? cs = p.Creature.CombatState;
        if (pcs == null || cs == null || !foe.IsAlive || !foe.IsHittable)
        {
            return steps;
        }
        foreach (CardModel c in pcs.Hand.Cards)
        {
            if (c.Type != CardType.Attack || (only != null && !only.Contains(c.Id.Entry)) || c.EnergyCost.CostsX || c.HasStarCostX || c.TargetType is not (TargetType.AnyEnemy or TargetType.AllEnemies)
                || !c.CanPlay() || (c.TargetType == TargetType.AnyEnemy && !c.CanPlayTargeting(foe)))
            {
                continue;
            }
            decimal amount;
            ValueProp props;
            if (c.DynamicVars.ContainsKey("CalculatedDamage"))
            {
                CalculatedDamageVar v = c.DynamicVars.CalculatedDamage;
                amount = v.Calculate(foe);
                props = v.Props;
            }
            else if (c.DynamicVars.ContainsKey("Damage"))
            {
                amount = c.DynamicVars.Damage.BaseValue;
                props = c.DynamicVars.Damage.Props;
            }
            else
            {
                continue;
            }
            int hits = OlderCards.Hits(c) is { } old ? old : c.DynamicVars.ContainsKey("HitCount") ? (int)c.DynamicVars["HitCount"].BaseValue : c.DynamicVars.ContainsKey("Repeat") ? (int)c.DynamicVars.Repeat.BaseValue : 1;
            var s = new KillStep { Card = c, Hits = hits, Energy = Math.Max(0, c.EnergyCost.GetAmountToSpend()), Stars = Math.Max(0, c.GetStarCostWithModifiers()) };
            s.EnergyLater = Math.Max(s.Energy, c.EnergyCost.GetWithModifiers(CostModifiers.Local));
            s.StarsLater = Math.Max(s.Stars, c.CurrentStarCost);
            s.PerHit = PerHit(p, cs, foe, amount, props, c, s.Modifiers);
            if (s.Damage > 0)
            {
                steps.Add(s);
            }
        }
        foreach (PotionModel? o in p.PotionSlots)
        {
            if (o == null || (only != null && !only.Contains(o.Id.Entry)) || o.IsQueued || o.TargetType is not (TargetType.AnyEnemy or TargetType.AllEnemies) || !o.PassesCustomUsabilityCheck
                || !o.DynamicVars.ContainsKey("Damage") || (o.TargetType == TargetType.AnyEnemy && !o.IsValidTarget(foe)))
            {
                continue;
            }
            var s = new KillStep { Potion = o, Hits = 1 };
            s.PerHit = PerHit(p, cs, foe, o.DynamicVars.Damage.BaseValue, o.DynamicVars.Damage.Props, null, s.Modifiers);
            if (s.Damage > 0)
            {
                steps.Add(s);
            }
        }
        return steps;
    }

    private static int PerHit(Player p, ICombatState cs, Creature foe, decimal amount, ValueProp props, CardModel? card, List<string> modifiers)
    {
        decimal d = Hook.ModifyDamage(p.RunState, cs, foe, p.Creature, amount, props, card, null, ModifyDamageHookType.All, CardPreviewMode.Normal, out IEnumerable<AbstractModel> by);
        foreach (AbstractModel m in by)
        {
            modifiers.Add(m.Id.Entry);
        }
        // What of it would really arrive (block and HP): the game's own preview knows the caps that work on HP loss (hard to kill, slippery ...).
        int arrives = Versions.PreviewDamage(p.RunState, cs, foe, d, props, p.Creature, card).Where(r => ReferenceEquals(r.Receiver, foe)).Sum(r => r.BlockedDamage + r.UnblockedDamage + r.OverkillDamage);
        return Math.Max(0, Math.Min((int)d, arrives));
    }

    /// <summary>The shortest sequence of <paramref name="steps"/> that adds up to the enemy's HP and block (cards before potions), or null.</summary>
    public static KillClaim? Sequence(Player p, Creature foe, List<KillStep> steps, Func<List<KillStep>, bool>? together = null)
    {
        int need = foe.CurrentHp + foe.Block, energy = p.PlayerCombatState!.Energy, stars = p.PlayerCombatState.Stars;
        List<KillStep>? best = null;
        together ??= _ => true;
        var sorted = steps.OrderBy(s => s.Potion != null).ThenByDescending(s => s.Damage).ToList();
        var now = new List<KillStep>();
        int visited = 0;
        bool Affordable(List<KillStep> q) => q.Count == 1 || (q.Sum(s => s.EnergyLater) <= energy && q.Sum(s => s.StarsLater) <= stars);
        void Go(int i, int left, int e, int st)
        {
            if (left <= 0)
            {
                if (now.Count > 1 && !(Affordable(now) && together(now)))
                {
                    return;
                }
                if (best == null || Cost(now) < Cost(best))
                {
                    best = new List<KillStep>(now);
                }
                return;
            }
            if (i >= sorted.Count || now.Count >= 6 || ++visited > 20000)
            {
                return;
            }
            KillStep s = sorted[i];
            if (s.Energy <= e && s.Stars <= st)
            {
                now.Add(s);
                Go(i + 1, left - s.Damage, e - s.Energy, st - s.Stars);
                now.RemoveAt(now.Count - 1);
            }
            Go(i + 1, left, e, st);
        }
        Go(0, need, energy, stars);
        // A card that asks for a choice (discard, put back ...) goes last: it could take away the next one.
        return best == null ? null : new KillClaim { Foe = foe, Steps = best.OrderBy(s => KillRules.LastOnly.Contains(s.Id)).ToList() };
    }

    /// <summary>A kill of <paramref name="foe"/> that is certain, or null (then nothing is said).</summary>
    public static KillClaim? Promise(Player p, Creature foe)
    {
        if (p.Creature.CombatState is not { } cs || !Known(foe.Powers, KillRules.FoePowers) || !Known(p.Creature.Powers, KillRules.OwnPowers)
            || !p.Relics.All(r => KillRules.Relics.Contains(r.Id.Entry)) || !cs.Enemies.Where(e => e.IsAlive).All(e => Known(e.Powers, KillRules.FieldPowers)))
        {
            return null;
        }
        var steps = Steps(p, foe, KillRules.Cards).Where(s => s.Modifiers.All(KillRules.Modifiers.Contains)
                                             && (s.Card?.Enchantment == null || KillRules.Enchantments.Contains(s.Card.Enchantment.Id.Entry))).ToList();
        return steps.Count == 0 ? null : Sequence(p, foe, steps, several => several.Count(s => KillRules.LastOnly.Contains(s.Id)) <= 1
                                                                            && several.All(s => s.Modifiers.All(KillRules.ModifiersOfSequences.Contains))
                                                                            && Known(p.Creature.Powers, KillRules.OwnPowersOfSequences));
    }

    /// <summary>
    /// Is "HP lost if you end the turn now" certain for <paramref name="p"/>? Not with anything the engine showed to change it: effects on the
    /// player that the calculation does not follow, a player with another turn before the enemies', the cap of the Beating Remnant, a molten wax relic that the calculation still counts, and poison, doom or an
    /// arrow on one of two claws of the crab (when one dies the other hits harder).
    /// </summary>
    public static bool LossCertain(Player p)
    {
        if (p.Creature.CombatState is not { } cs || p.Creature.Powers.Any(w => KillRules.LossUncertain.Contains(w.Id.Entry))
            || p.RunState.Players.Any(q => q.Creature.IsAlive && q.Creature.Powers.Any(w => w.Id.Entry == "EXTRA_TURN_POWER")))
        {
            return false;
        }
        if (p.Relics.Any(r => r.Id.Entry == "BEATING_REMNANT" || (r.IsMelted && r.Id.Entry is "ORICHALCUM" or "FAKE_ORICHALCUM" or "CLOAK_CLASP" or "RIPPLE_BASIN" or "GOLD_PLATED_CABLES"
                                                                                or "TUNGSTEN_ROD" or "VAMBRACE" or "PAELS_LEGION")))
        {
            return false;
        }
        if (cs.Enemies.Any(e => e.IsAlive && e.Powers.Any(w => w.Id.Entry == "PAPER_CUTS_POWER")) && p.Creature.CurrentHp > p.Creature.MaxHp - 10)
        {
            return false; // it lowers the maximum HP, near full health the HP with it
        }
        if (p.Creature.Powers.Any(w => w.Id.Entry == "FEEL_NO_PAIN_POWER") && p.PlayerCombatState?.Hand.Cards.Any(c => c.Keywords.Contains(CardKeyword.Ethereal)) == true)
        {
            return false;
        }
        var foes = cs.Enemies.Where(e => e.IsAlive).ToList();
        return !(foes.Count > 1 && p.Creature.Powers.Any(w => w.Id.Entry == "SURROUNDED_POWER") && foes.Any(e => e.Powers.Any(w => w.Id.Entry is "POISON_POWER" or "DOOM_POWER" or "IMPALED_POWER")));
    }

    /// <summary>
    /// How much more block keeps <paramref name="p"/> alive this turn; 0: not certain (then only "dies" is said). Only when the loss is plain
    /// arithmetic (hits minus block, plus what goes past block) and no relic gives its block only to a player without any.
    /// </summary>
    public static int BlockMissing(Player p, int hp, int block, int incoming, int endBlock, int endDamage, int endLoss, int loss)
    {
        int open = incoming + endDamage - block - endBlock, need = loss - hp + 1;
        return loss >= hp && open > 0 && open + endLoss == loss && need <= open && !p.Relics.Any(r => r.Id.Entry is "ORICHALCUM" or "FAKE_ORICHALCUM") ? need : 0;
    }

    private static bool Known(IEnumerable<PowerModel> powers, HashSet<string> set) => powers.All(w => set.Contains(w.Id.Entry));

    private static int Cost(List<KillStep> s) => s.Count + 10 * s.Count(x => x.Potion != null);
}
