using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using SpireHost.Driver;
using SpireHost;

namespace SpireCoach;

/// <summary>
/// The windows of the game in which something else is chosen than single cards: bundles of cards ("choose a pack"), the list of rewards after a fight, and the crystal sphere.
/// They lie on top of the room, so what is chosen there comes before the room's own choice. Only read.
/// </summary>
internal static class Windows
{
    private static object Top => NOverlayStack.Instance is { } stack && GodotObject.IsInstanceValid(stack) && stack._overlays.Count > 0 ? stack._overlays[^1] : null;

    // ---- bundles of cards ----

    /// <summary>The open choice between bundles of cards: the bundles in the order of the screen, and the game's own promise of the choice.</summary>
    internal sealed record BundleChoice(NChooseABundleSelectionScreen Window, IReadOnlyList<IReadOnlyList<CardModel>> All, bool CanSkip, Task<IEnumerable<IReadOnlyList<CardModel>>> Choice);

    private static BundleChoice _bundles;

    [MethodImpl(MethodImplOptions.NoInlining)] // the checks without a screen put their own in here
    internal static BundleChoice OpenBundles()
    {
        if (Top is not NChooseABundleSelectionScreen window || !GodotObject.IsInstanceValid(window) || window._bundles is not { Count: > 0 } all)
        {
            return _bundles = null;
        }
        return _bundles != null && ReferenceEquals(_bundles.Window, window) ? _bundles : _bundles = new BundleChoice(window, all, NewScreens.CanSkipBundles(window), window._completionSource.Task);
    }

    /// <summary>The cards of the clicked bundle are shown large, or the player looks at what is behind the window: the bundles are not to be seen, and they have no star.</summary>
    internal static bool BundlesHidden => OpenBundles()?.Window is { } window && (window._bundlePreviewContainer is { Visible: true } || window._peekButton is { IsPeeking: true });

    // ---- the list of rewards ----

    /// <summary>The open list of rewards. Terminal: that of a fight, after which the map comes. After "proceed" at the last boss of an act the list stays there while the others are waited for: over.</summary>
    internal sealed record RewardList(NRewardsScreen Window, RewardsSet Set, bool Terminal);

    private static RewardList _rewards;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static RewardList OpenRewards()
    {
        if (Top is not NRewardsScreen { IsComplete: false, _disableProceedForever: false } window || !GodotObject.IsInstanceValid(window) || window._rewardsSet is not { } set)
        {
            return _rewards = null;
        }
        return _rewards != null && ReferenceEquals(_rewards.Window, window) ? _rewards : _rewards = new RewardList(window, set, window._isTerminal);
    }

    /// <summary>The player has left the list (the map is open to go on), or it is closed.</summary>
    internal static bool Left(RewardList list) => list.Window is { } window && (!GodotObject.IsInstanceValid(window) || !window.IsInsideTree()
        || NMapScreen.Instance is { IsOpen: true, IsTravelEnabled: true } map && GodotObject.IsInstanceValid(map));

    /// <summary>Card rewards the player has opened when their own star said "take none": while the network was taught, a way that led back to the same list was closed as well, so
    /// the star of the list goes on to the next thing. One he has closed against the star keeps it.</summary>
    private static readonly ConditionalWeakTable<Reward, object> NotWanted = new ConditionalWeakTable<Reward, object>();

    internal static void Judged(CardReward reward, bool take)
    {
        NotWanted.Remove(reward);
        if (!take)
        {
            NotWanted.Add(reward, reward);
        }
    }

    internal static bool Unwanted(Reward reward) => NotWanted.TryGetValue(reward, out _);

    /// <summary>A potion is offered and there is no room for it: what to do about that is the question then, and "throw one away" is an answer to it.</summary>
    internal static bool PotionWithoutRoom(Decision d, Player me) => d.Context is RewardContext { Set: { } set } && me is { HasOpenPotionSlots: false } && set.Rewards.Exists(static r => r is PotionReward { SuccessfullySelected: false });

    /// <summary>Short and the same in every language, for the log: "RELIC.VAJRA", "GOLD(15)", "CARD".</summary>
    internal static string Key(Reward r) => r switch
    {
        GoldReward gold => $"GOLD({gold.Amount})",
        PotionReward potion => potion.Potion?.Id.ToString() ?? "POTION",
        RelicReward relic => relic.Relic?.Id.ToString() ?? "RELIC",
        CardReward => "CARD",
        SpecialCardReward special => "SPECIAL_" + (special._card?.Id.ToString() ?? "CARD"),
        _ when Versions.IsUpgradeReward(r) => "UPGRADE",
        CardRemovalReward => "REMOVAL",
        _ => r?.GetType().Name ?? "?",
    };

    /// <summary>The same for a bundle: its cards.</summary>
    internal static string Key(IReadOnlyList<CardModel> bundle) => bundle == null ? "?" : string.Join("+", bundle.Select(static c => c.Id.ToString()));

    // ---- the crystal sphere ----

    /// <summary>The board of the crystal sphere has clicks left. The network of this mod was not taught to look into it.</summary>
    internal static bool CrystalSphere
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        get => Top is NCrystalSphereScreen { _entity.DivinationCount: > 0 } sphere && GodotObject.IsInstanceValid(sphere);
    }
}
