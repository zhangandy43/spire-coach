using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;

namespace SpireCoach;

/// <summary>
/// The event with the fake merchant (single player only): a shop with six relics inside an event room, until a foul potion is thrown at him and
/// the fight begins. Training asks one shop question there whether his window is open or not, with the throw among the options; the game lets the
/// player throw only while the window is closed. So with the window open a recommended throw is a star on "back", and then one on the potion.
/// At the real merchant the throw gives gold; there it is the same question and the same way to show it.
/// </summary>
internal static class FakeShop
{
    /// <summary>His event while he is still a merchant; null anywhere else and once the fight has begun. (Without options the game calls it finished
    /// from the start: that says nothing here.)</summary>
    internal static FakeMerchant Event(RunManager rm, Player me) =>
        me != null && rm?.State is { CurrentRoom: EventRoom, Players.Count: 1 } && rm.EventSynchronizer is { _canonicalEvent: FakeMerchant } es
        && es.GetEventForPlayer(me) is FakeMerchant { StartedFight: false, Inventory: not null } fm ? fm : null;

    private static FakeMerchant Now => RunManager.Instance is { State: { } run } rm ? Event(rm, Advisor.Me(run)) : null;

    internal static NMerchantInventory Window(FakeMerchant fm) =>
        fm?.Node is NFakeMerchant room && GodotObject.IsInstanceValid(room) && room.Inventory is { } w && GodotObject.IsInstanceValid(w) ? w : null;

    /// <summary>The window of the shop the player is in, the real one or his, while it is open.</summary>
    internal static NMerchantInventory OpenWindow()
    {
        NMerchantInventory w = Now is { } fm ? Window(fm) : NMerchantRoom.Instance?.Inventory;
        return w != null && GodotObject.IsInstanceValid(w) && w.IsOpen ? w : null;
    }

    internal static bool HasFoulPotion(Player me)
    {
        for (int i = 0; i < me.PotionSlots.Count; i++)
        {
            if (me.PotionSlots[i] is FoulPotion { IsQueued: false })
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The move is the throw of a foul potion at a merchant.</summary>
    internal static bool IsThrow(LegalAction a) => a.Verb == Verb.UsePotion && Advisor.Kind == DecisionKind.Shop && Advisor.Me(RunManager.Instance?.State) is { } me
        && a.Source.Index >= 0 && a.Source.Index < me.PotionSlots.Count && me.PotionSlots[a.Source.Index] is FoulPotion;

    /// <summary>The recommended throw at him while his window is still open: the game wants it closed first.</summary>
    internal static bool CloseFirst(LegalAction a) => IsThrow(a) && OpenWindow() != null;

    /// <summary>With the window closed: the merchant himself for something that is to be bought, else the button that leaves the room.</summary>
    internal static Control Outside(LegalAction a)
    {
        (Control merchant, NClickableControl leave) = Now is { } fm ? fm.Node is NFakeMerchant room && GodotObject.IsInstanceValid(room) ? (room.MerchantButton, room._proceedButton) : (null, null)
            : NMerchantRoom.Instance is { } real && GodotObject.IsInstanceValid(real) ? ((Control)real.MerchantButton, (NClickableControl)real.ProceedButton) : (null, null);
        return a.Source.Kind == RefKind.ShopEntry ? merchant : leave is { IsEnabled: true } ? leave : null;
    }

    /// <summary>As in training the throw is an option with the window open as well. Goes after the potion options of the frame.</summary>
    internal static void AddThrow(Decision d, int seat, Player me)
    {
        for (int i = 0; i < me.PotionSlots.Count; i++)
        {
            int slot = i;
            if (me.PotionSlots[i] is FoulPotion && d.Actions.Exists(a => a.Verb == Verb.DiscardPotion && a.Source.Index == slot)
                && !d.Actions.Exists(a => a.Verb == Verb.UsePotion && a.Source.Index == slot))
            {
                d.Add(Verb.UsePotion, seat, GameRef.OfPotionSlot(me, i));
            }
        }
    }
}
