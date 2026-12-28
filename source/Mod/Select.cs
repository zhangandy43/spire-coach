using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver.Combat;

namespace SpireCoach;

/// <summary>
/// The card-selection prompts the game shows the local player: "choose a card to discard / exhaust / upgrade", a card
/// from the draw or discard pile, choose-a-card screens, deck removal / upgrade / transform (rest site, shop, events).
///
/// The capture (SelectionCapture: read-only prefixes on every CardSelectCmd.From* entry point,
/// the prompt's kind, filter, bounds and source) is installed as it is. One more read-only prefix, run after the
/// capture's, notes each prompt it created; a prompt is open while the Task its entry point returned is unfinished -
/// for the local player that is while the game's selection screen waits for a click.
///
/// That Task alone is not enough. When a teammate ends the fight while the local player's card waits for its choice, the game
/// cancels the card's action and simply never goes on with it: the Task stays unfinished for good (there was no
/// advice at all after a boss until the run was loaded again). So a prompt is dropped as soon as its action is cancelled, its
/// fight is over or its run is gone, and one without a selection screen on display for some seconds does not count as open.
/// </summary>
internal static class Prompts
{
    /// <summary>A prompt with where it was opened and the game's own selection screen for it.</summary>
    private sealed class Asked
    {
        internal SelectionPrompt P;
        internal RunState Run;
        internal CombatState Fight;    // null: not opened in a fight
        internal object Room;
        internal object Screen;        // the overlay, or the hand's own selection; null: none seen yet
        internal long NoScreenMs = -1; // since when there is no screen
        internal bool Warned;
    }

    /// <summary>So long a prompt may be without a screen: before the game shows it, and after the choice until the card goes on.</summary>
    private const long NoScreenLimitMs = 3000;

    private static readonly List<Asked> Open = new List<Asked>();
    private static bool _installed;

    internal static void Install(Harmony h)
    {
        if (_installed)
        {
            return;
        }
        _installed = true;
        SelectionCapture.Install(h);
        int n = 0;
        foreach (MethodInfo m in typeof(CardSelectCmd).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            // Bundles of cards are no choice of single cards: Windows sees them.
            if (!m.Name.StartsWith("From", StringComparison.Ordinal) || m.Name == nameof(CardSelectCmd.FromChooseABundleScreen))
            {
                continue;
            }
            try
            {
                h.Patch(m, prefix: new HarmonyMethod(typeof(Prompts), nameof(Seen)) { priority = Priority.Last });
                n++;
            }
            catch (Exception e)
            {
                Log.Warn($"[{Entry.Id}] card prompt hook {m.Name} skipped: {e.Message}", 1);
            }
        }
        Log.Info($"[{Entry.Id}] card prompts observed ({SelectionCapture.PatchCount} captures, {n} hooks).", 1);
    }

    /// <summary>After the capture's prefix: <see cref="SelectionCapture.Current"/> is this call's prompt.</summary>
    private static void Seen()
    {
        if (Guard.Off || !Settings.Enabled)
        {
            return;
        }
        try
        {
            SelectionPrompt p = SelectionCapture.Current;
            if (p == null || Open.Exists(o => ReferenceEquals(o.P, p)))
            {
                return;
            }
            RunState run = RunManager.Instance?.State;
            Open.Add(new Asked { P = p, Run = run, Room = run?.CurrentRoom, Fight = Fight() });
            if (Open.Count > 32)
            {
                Open.RemoveAt(0);
            }
        }
        catch
        {
            // observation only: never in the game's way
        }
    }

    /// <summary>The local player's prompt the game is waiting on now (the newest), or null.</summary>
    internal static SelectionPrompt Active(Player me)
    {
        if (me == null)
        {
            return null;
        }
        RunState run = RunManager.Instance?.State;
        CombatState fight = Fight();
        for (int i = Open.Count - 1; i >= 0; i--)
        {
            Asked o = Open[i];
            if (o.P.Task is { IsCompleted: true })
            {
                Open.RemoveAt(i);
            }
            else if (Over(o, run, fight) is { } why)
            {
                Open.RemoveAt(i);
                if (!o.P.Remote && ReferenceEquals(o.P.Player, me))
                {
                    Log.Info($"[{Entry.Id}] card prompt dropped ({why}): {Name(o)}.", 1);
                }
            }
        }
        SelectionPrompt waiting = null;
        bool newest = true;
        for (int i = Open.Count - 1; i >= 0; i--)
        {
            Asked o = Open[i];
            if (o.P.Task == null || o.P.Remote || !ReferenceEquals(o.P.Player, me))
            {
                continue;
            }
            if (OnDisplay(o, newest, run, out bool screen))
            {
                if (screen)
                {
                    return o.P;
                }
                waiting ??= o.P;
            }
            newest = false; // an older prompt must not take a newer one's screen for its own
        }
        return waiting;
    }

    /// <summary>The newest prompt of this player that is not answered yet, a teammate's too: the cards behind an answer by place (<see cref="ReloadWatch"/>).</summary>
    internal static SelectionPrompt Of(Player p) => Open.FindLast(o => ReferenceEquals(o.P.Player, p) && o.P.Task is not { IsCompleted: true })?.P;

    /// <summary>The watchdog: the local player's prompts without a selection screen on display are forgotten. Their names, for the log.</summary>
    internal static string Forget(Player me)
    {
        var gone = Open.Where(o => !o.P.Remote && ReferenceEquals(o.P.Player, me) && SelectionScreen(o.Screen) == null).ToList();
        foreach (Asked o in gone)
        {
            Open.Remove(o);
        }
        return string.Join(", ", gone.Select(Name));
    }

    private static CombatState Fight() => CombatManager.Instance is { IsInProgress: true } cm ? cm._turnState?.State : null;

    /// <summary>Why the game will never go on with this prompt, or null.</summary>
    private static string Over(Asked o, RunState run, CombatState fight)
    {
        if (!ReferenceEquals(o.Run, run))
        {
            return "another run";
        }
        if (o.Fight != null && !ReferenceEquals(o.Fight, fight))
        {
            return "its fight is over";
        }
        return ActionOf(o.P.ChoiceContext)?.State == GameActionState.Canceled ? "its action was cancelled" : null;
    }

    /// <summary>The game action that waits for this choice; null when there is none (a rest site, a shop) or it is not known.</summary>
    private static GameAction ActionOf(PlayerChoiceContext c)
    {
        for (int depth = 0; depth < 8; depth++)
        {
            switch (c)
            {
                case GameActionPlayerChoiceContext g:
                    return g.Action;
                case HookPlayerChoiceContext h:
                    return h._gameAction;
                case BranchingPlayerChoiceContext b:
                    c = b._createdContext ?? b._originalContext;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }

    /// <summary>Is the game's selection screen for this prompt there (also behind the map or while the player peeks past it)?
    /// Without one it still counts for a moment, unless the player is in another room already. A screen that comes later counts again.</summary>
    private static bool OnDisplay(Asked o, bool newest, RunState run, out bool seen)
    {
        object screen = SelectionScreen(o.Screen);
        seen = screen != null && (ReferenceEquals(screen, o.Screen) || (o.Screen == null && newest && !Open.Exists(x => ReferenceEquals(x.Screen, screen))));
        if (seen)
        {
            o.Screen = screen;
            o.NoScreenMs = -1;
            return true;
        }
        long now = System.Environment.TickCount64;
        if (o.NoScreenMs < 0)
        {
            o.NoScreenMs = now;
        }
        bool moved = !ReferenceEquals(o.Room, run?.CurrentRoom);
        if (!moved && now - o.NoScreenMs < NoScreenLimitMs)
        {
            return true;
        }
        if (!o.Warned)
        {
            o.Warned = true;
            Log.Warn($"[{Entry.Id}] card prompt ignored: {(moved ? "the room has changed" : $"no selection screen for {(now - o.NoScreenMs) / 1000.0:0.0} s")}, " +
                     $"screen {(o.Screen == null ? "never seen" : "closed")}, action {ActionOf(o.P.ChoiceContext)?.State.ToString() ?? "-"}: {Name(o)}.", 1);
        }
        return false;
    }

    /// <summary>The part of the game's scene that shows this prompt: its overlay, or the hand. Null: it is not there yet.</summary>
    internal static Node ScreenOf(SelectionPrompt p) => SelectionScreen(Open.Find(o => ReferenceEquals(o.P, p))?.Screen) switch
    {
        null => null,
        Node screen => screen,
        _ => NPlayerHand.Instance,
    };

    /// <summary>The screen of this prompt was there and has closed: the choice is made, only the card behind it has not gone on yet.</summary>
    internal static bool Closing(SelectionPrompt p) => Open.Find(o => ReferenceEquals(o.P, p)) is { Screen: not null } o && SelectionScreen(o.Screen) == null;

    /// <summary>The cards the player has picked in the open prompt until now, in the order in which the game keeps them.</summary>
    internal static List<CardModel> Picked(SelectionPrompt p)
    {
        IEnumerable<CardModel> picked = ScreenOf(p) switch
        {
            NPlayerHand hand => hand._selectedCards,
            NCombatPileCardSelectScreen pile => pile._selectedCards,
            NSimpleCardSelectScreen grid => grid._selectedCards,
            NDeckCardSelectScreen deck => deck._selectedCards,
            NDeckUpgradeSelectScreen upgrade => upgrade._selectedCards,
            NDeckTransformSelectScreen transform => transform._selectedCards,
            NDeckEnchantSelectScreen enchant => enchant._selectedCards,
            _ => null,
        };
        return picked?.Where(static c => c != null).ToList() ?? new List<CardModel>();
    }

    /// <summary>The window that shows what is about to happen to the picked cards ("before and after") lies over the deck.</summary>
    internal static bool Preview(SelectionPrompt p)
    {
        static bool On(Control c) => c != null && GodotObject.IsInstanceValid(c) && c.Visible;
        return ScreenOf(p) switch
        {
            NDeckCardSelectScreen s => On(s._previewContainer),
            NDeckUpgradeSelectScreen s => On(s._upgradeSinglePreviewContainer) || On(s._upgradeMultiPreviewContainer),
            NDeckTransformSelectScreen s => On(s._previewContainer),
            NDeckEnchantSelectScreen s => On(s._enchantSinglePreviewContainer) || On(s._enchantMultiPreviewContainer),
            _ => false,
        };
    }

    /// <summary>The player looks at the fight behind the open prompt (the button with the eye): the game hides the cards or the check mark of the prompt as long as he does.</summary>
    internal static bool Peeking(SelectionPrompt p) => ScreenOf(p) switch
    {
        NPlayerHand hand => hand.PeekButton,
        NCardGridSelectionScreen grid => grid._peekButton,
        NChooseACardSelectionScreen three => three._peekButton,
        _ => null,
    } is { IsPeeking: true };

    /// <summary>The selection screen the game has open: <paramref name="mine"/> if it is still there, else the topmost one.</summary>
    private static object SelectionScreen(object mine)
    {
        object found = null;
        if (NOverlayStack.Instance is { } stack && GodotObject.IsInstanceValid(stack))
        {
            for (int i = stack._overlays.Count - 1; i >= 0; i--)
            {
                if (stack._overlays[i] is GodotObject s and (NCardGridSelectionScreen or NChooseACardSelectionScreen) && GodotObject.IsInstanceValid(s))
                {
                    if (ReferenceEquals(s, mine))
                    {
                        return s;
                    }
                    found ??= s;
                }
            }
        }
        if (NPlayerHand.Instance is { } hand && GodotObject.IsInstanceValid(hand) && hand.IsInCardSelection && hand._selectionCompletionSource is { } h)
        {
            if (ReferenceEquals(h, mine))
            {
                return h;
            }
            found ??= h;
        }
        return found;
    }

    private static string Name(Asked o) => $"#{o.P.Serial} {o.P.Kind} for {o.P.SourceModel?.Id.ToString() ?? "-"}";
}
