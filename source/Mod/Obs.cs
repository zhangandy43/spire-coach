#if COACH_TEST
using System.Security.Cryptography;
#endif
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;
using SpireHost.Driver.Rooms;
using SpireHost.Obs;
using SpireHost.Obs.Encoding;
using SpireHost.Obs.Schema;
using SpireHost.Obs.Vocab;
using SpireHost;

namespace SpireCoach;

/// <summary>The calculated numbers for one player's turn (see <see cref="Obs.CalcFor"/>).</summary>
internal sealed class SeatCalc
{
    internal bool Valid;
    internal int Incoming, EndBlock, EndDmg, EndLoss, LossNow, LossMin, BlockReachable, Flags;
    internal readonly List<(Creature Foe, int ToKill, int Dmg, int Flags)> Foes = new List<(Creature, int, int, int)>();

    internal bool LethalNow => (Flags & TurnFlag.LethalNow) != 0;
    internal bool LethalUnavoidable => (Flags & TurnFlag.LethalUnavoidable) != 0;
    internal bool Unknown => (Flags & TurnFlag.UnknownIncoming) != 0;
}

/// <summary>
/// The questions for the network: what the game shows the local player now and the list of moves he can make, as the
/// block of numbers the network learned with. The game is only read; nothing is ever carried out here.
///
/// A question can take some milliseconds, more than one picture of the game has to spare. So it is built in slices:
/// <see cref="Begin"/> once, then <see cref="Tick"/> once per picture until it says Ready, then <see cref="Bytes"/>.
/// <see cref="Encode"/> builds one in a single piece, for the moments between two actions when it cannot wait.
/// Everything runs on the game's main thread.
/// </summary>
internal static class Obs
{
    internal enum State
    {
        Working,
        Ready,
        ThrownAway,
    }

    /// <summary>Time per picture for one question.</summary>
    private const double SliceMs = 2.0;

    /// <summary>
    /// Stands in every question: the check sum of the list of the game's things the network was taught with. The list
    /// itself holds texts of the game and is not part of the mod.
    /// </summary>
    private const int CatalogHash = 435026937;

    private static VocabSet _names;
    private static ObsEncoder _enc;
    private static QuestionInSlices _slices;
    private static CanonicalCardClasses _classes;
    private static int _encFlags = -1;
    private static bool _loadFailed;
    private static RunContext _ctx;

    internal static bool Failed => _loadFailed;

    /// <summary>Why the last combat decision could not be built (for the log line and the watchdog).</summary>
    internal static string LastNotReady = "";

    // ---- loading ----

    /// <summary>
    /// Loads the encoder whenever the main menu has been built and the mod is on (the first time only, see
    /// <see cref="EnsureLoaded"/>). Entry.cs hooks the menu before this does, so it is known by then whether the mod is on.
    /// </summary>
    internal static void InstallMenuLoad(Harmony h)
    {
        try
        {
            h.Patch(AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu), "_Ready"), postfix: new HarmonyMethod(typeof(Obs), nameof(MenuReady)));
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] the encoder is loaded with the first run instead of at the main menu ({e.Message}).", 1);
        }
    }

    private static void MenuReady()
    {
        if (Entry.Active && Settings.Enabled)
        {
            EnsureLoaded(); // catches everything itself
        }
    }

    private static readonly Type[] OwnTypesForWarmUp =
    {
        typeof(Obs), typeof(SeatCalc), typeof(Between), typeof(DrawKnowledge), typeof(Advisor), typeof(Team),
        // what an answer goes through before its star is drawn, and what is noted for the log
        typeof(Choices), typeof(Curses), typeof(FakeShop), typeof(FightHealth), typeof(IdlePotions), typeof(Needs), typeof(Journal), typeof(KillCheck), typeof(KillRules), typeof(OrderRules), typeof(PassedPotions),
        typeof(Philosophers), typeof(PlayOrder), typeof(PotionLooks), typeof(Refused), typeof(ReloadRules), typeof(ReloadStore), typeof(ReloadWatch), typeof(RunMemory), typeof(WinRate),
        typeof(Picks), typeof(Watchdog), typeof(Guard), typeof(Status), typeof(Hud), typeof(Board), typeof(Texts), typeof(Brain),
        // the decisions outside a fight
        typeof(Settings), typeof(Prompts), typeof(CardRewardCapture), typeof(SeatStatus), typeof(EventContext), typeof(EventOptionInfo), typeof(MapContext), typeof(ShopContext), typeof(RestContext),
        typeof(TreasureContext), typeof(CardRewardContext), typeof(BundleContext), typeof(RewardContext), typeof(Windows), typeof(List<LegalAction>),
    };

    /// <summary>
    /// Reads the names and makes the encoders (0.3 s), once. Meant for the main menu: everything it needs is there by then,
    /// other mods' names included, and nobody waits for the picture.
    /// </summary>
    internal static bool EnsureLoaded()
    {
        if (_enc != null || _loadFailed || _background != null)
        {
            return _enc != null;
        }
        try
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Parts parts = Make();
            foreach (Action hook in Hooks)
            {
                hook();
            }
            Use(parts);
            if (RunManager.Instance?.State == null)
            {
                // .NET translates a method at its first call; for the first question that would be half a second at once. Done here
                // on a thread of its own, after all mods have loaded. It ends with a clean-up of memory, which can hold the picture
                // for a moment: that may happen at the menu, never in a run.
                WarmUp.Start(AllForWarmUp(), Say);
            }
            Log.Info($"[{Entry.Id}] encoder loaded (names {_names.Hash:X8}, {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms).", 1);
        }
        catch (Exception e)
        {
            NotLoaded(e);
        }
        return _enc != null;
    }

    private static void NotLoaded(Exception e)
    {
        _loadFailed = true;
        Log.Error($"[{Entry.Id}] the encoder did not load, the advisor stays off: {e}", 1);
    }

    private static void Say(string line) => Log.Info($"[{Entry.Id}] {line}", 1);

    private static Type[] AllForWarmUp() => ObsRuntime.TypesForWarmUp.Concat(OwnTypesForWarmUp).ToArray();

    /// <summary>What <see cref="Make"/> has made and <see cref="Use"/> takes.</summary>
    private sealed class Parts
    {
        internal VocabSet Names;
        internal ObsEncoder Questions, Numbers;
        internal CanonicalCardClasses Classes;
    }

    /// <summary>Reads the names and makes the encoders. Asks nothing of the game, so it can run on any thread.</summary>
    private static Parts Make()
    {
        byte[] file = Store.Shipped("names.txt") ?? throw new FileNotFoundException("names.txt is missing in the folder of the mod");
        VocabSet names = VocabSet.FromJson(CanonicalJson.Parse(Encoding.UTF8.GetString(file)));
        return new Parts
        {
            Names = names, Questions = ObsRuntime.NewEncoder(names, CatalogHash), Numbers = ObsRuntime.NewEncoder(names, CatalogHash), Classes = ObsRuntime.NewEncoder(names, CatalogHash).CanonicalClasses,
        };
    }

    private static void Use(Parts p)
    {
        _names = p.Names;
        _slices = new QuestionInSlices(p.Questions, SliceMs);
        _calcEnc = p.Numbers;
        _calcSlices = new QuestionInSlices(_calcEnc, SliceMs);
        _classes = p.Classes;
        _enc = p.Questions;
    }

    /// <summary>The places in the game where the mod looks on, main thread only.</summary>
    private static readonly Action[] Hooks =
    {
        static () => ListenerScope.Install(Entry.Harmony), static () => EnemyTurns.Install(Entry.Harmony), static () => DrawKnowledge.Install(Entry.Harmony), InstallPrompts,
    };

    private static void InstallPrompts()
    {
        try
        {
            Prompts.Install(Entry.Harmony);
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] card prompts are not observed (no advice for them): {e}", 1);
        }
    }

    // ---- loading in the middle of a run: the mod was off at the main menu and has been switched on ----

    private sealed class Background
    {
        internal Parts Made;
        internal Exception Error;
        internal volatile bool Done;
        internal int Hooked;
    }

    private static Background _background;

    /// <summary>There are no questions yet, but there will be.</summary>
    internal static bool Loading => _background != null;

    /// <summary>The names, the encoders and the warm-up on a thread of their own; <see cref="LoadStep"/> does the rest.</summary>
    internal static void LoadInBackground()
    {
        if (_enc != null || _loadFailed || _background != null)
        {
            return;
        }
        var b = new Background();
        try
        {
            new Thread(() => // catches everything: an exception that leaves a thread of its own would end the game
            {
                try
                {
                    b.Made = Make();
                    WarmUp.Run(AllForWarmUp(), typeof(MegaCrit.Sts2.Core.Models.AbstractModel).Assembly, Say, cleanUp: false);
                }
                catch (Exception e)
                {
                    b.Error = e;
                }
                b.Done = true;
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = Entry.Id + " loading" }.Start();
            _background = b;
        }
        catch (Exception e)
        {
            NotLoaded(e);
        }
    }

    /// <summary>Once per picture. True: still loading. The places in the game are hooked by the main thread, one group per picture.</summary>
    internal static bool LoadStep()
    {
        if (_background is not { } b)
        {
            return false;
        }
        if (!b.Done)
        {
            return true;
        }
        try
        {
            if (b.Error != null)
            {
                throw new InvalidOperationException("the loading failed", b.Error);
            }
            if (b.Hooked < Hooks.Length)
            {
                Hooks[b.Hooked++]();
                return true;
            }
            Use(b.Made);
            Say("encoder loaded during a run.");
        }
        catch (Exception e)
        {
            NotLoaded(e);
        }
        _background = null;
        return false;
    }

    /// <summary>Follow this run from its first frame: what is known about the draw piles starts with a fight's first shuffle.</summary>
    internal static void Follow(RunState run)
    {
        if (run != null && (_ctx == null || !ReferenceEquals(_ctx.Run, run)) && EnsureLoaded())
        {
            Context(run);
        }
    }

    /// <summary>The mod rests: nothing is noted about this run any more.</summary>
    internal static void Unfollow() => RunContext.Current = _ctx = null;

    private static RunContext Context(RunState run)
    {
        if (_ctx == null || !ReferenceEquals(_ctx.Run, run))
        {
            RunContext.Current = _ctx = new RunContext(run) { CanonicalCardClasses = _classes };
        }
        return _ctx;
    }

    // ---- the decisions: what can be done now ----

    private static Decision Seal(Decision d, RunContext ctx, bool roomLevel, Player foulPotion = null)
    {
        if (roomLevel)
        {
            // as in training, the uses of a potion outside a fight come after the room's own moves
            OutOfCombatPotions.Extend(ctx, d);
            if (foulPotion != null)
            {
                FakeShop.AddThrow(d, d.ActingSeat, foulPotion);
            }
        }
        d.Seal(allowAbandon: false);
        d.Episode = ctx;
        return d;
    }

    /// <summary>The local player's combat decision now (null when it is not this player's move).</summary>
    /// <param name="ended">For a player who has ended the turn while others still play: his only move is to take that back. Never asked of the network, the
    /// team's numbers need a decision of his own.</param>
    internal static Decision Combat(RunManager rm, int seat, bool ended = false)
    {
        Decision d = CombatWith(rm, seat, whileOthersAct: false, out string why, ended);
        LastNotReady = why;
        return d;
    }

    /// <param name="whileOthersAct">Also while the queue of actions is not empty (<see cref="Between"/>).</param>
    internal static Decision CombatWith(RunManager rm, int seat, bool whileOthersAct, out string notReady, bool ended = false)
    {
        notReady = "";
        if (!EnsureLoaded())
        {
            notReady = "encoder not loaded";
            return null;
        }
        RunState run = rm.State;
        RunContext ctx = Context(run);
        var info = new CombatContext();
        Decision d = new Decision().Reset(DecisionKind.Combat, actingSeat: seat, context: info);
        NotReady why;
        ctx.OfferUndoEndTurn = ended;
        try
        {
            why = CombatHandler.Enumerate(CombatManager.Instance, rm, run.Players, run.Players[seat], info, d, ctx, whileOthersAct);
        }
        finally
        {
            ctx.OfferUndoEndTurn = false;
        }
        if (why != NotReady.Ready)
        {
            notReady = why.ToString();
            return null;
        }
        int all = d.Actions.Count;
        d.Actions.RemoveAll(a => a.Seat != seat);
        if (d.Actions.Count == 0)
        {
            notReady = $"no rows for seat {seat} ({all} for other seats)";
            return null;
        }
        d.ActingSeat = seat;
        return Seal(d, ctx, roomLevel: false);
    }

    /// <summary>The local player's card reward screen: one PickOfferCard per card, one ChooseOption per button.</summary>
    internal static Decision CardReward(RunState run, int seat, CardReward reward, IReadOnlyList<MegaCrit.Sts2.Core.Entities.Cards.CardCreationResult> options,
        IReadOnlyList<CardRewardAlternative> alts)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        RunContext ctx = Context(run);
        var context = new CardRewardContext { Reward = reward, Options = options.ToList(), Alternatives = alts };
        Decision d = new Decision().Reset(DecisionKind.CardReward, actingSeat: seat, context: context);
        for (int i = 0; i < options.Count; i++)
        {
            d.Add(Verb.PickOfferCard, seat, GameRef.OfCard(options[i].Card, i));
        }
        for (int k = 0; k < alts.Count; k++)
        {
            d.Add(Verb.ChooseOption, seat, GameRef.OfCardRewardAlt(alts[k], k));
        }
        return d.Actions.Count == 0 ? null : Seal(d, ctx, roomLevel: false);
    }

    /// <summary>The choice between bundles of cards: one ChooseOption per bundle in the order of the screen, Skip only where the game allows it. As in training without the potions.</summary>
    internal static Decision Bundle(RunState run, int seat, Player me, IReadOnlyList<IReadOnlyList<MegaCrit.Sts2.Core.Models.CardModel>> bundles, bool canSkip)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        RunContext ctx = Context(run);
        Decision d = new Decision().Reset(DecisionKind.Bundle, actingSeat: seat, context: new BundleContext { Player = me, Bundles = bundles, CanSkip = canSkip });
        for (int i = 0; i < bundles.Count; i++)
        {
            d.Add(Verb.ChooseOption, seat, GameRef.OfBundle(bundles[i], i));
        }
        if (canSkip)
        {
            d.Add(Verb.Skip, seat);
        }
        return Seal(d, ctx, roomLevel: false);
    }

    /// <summary>The list of rewards: one ChooseOption for everything that can be taken now, Proceed, and the potions of the belt.</summary>
    internal static Decision Reward(RunState run, int seat, Player me, RewardsSet set, bool terminal)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        RunContext ctx = Context(run);
        Decision d = new Decision().Reset(DecisionKind.Reward, actingSeat: seat, context: new RewardContext { Set = set, Terminal = terminal });
        bool left = false;
        for (int i = 0; i < set.Rewards.Count; i++)
        {
            Reward r = set.Rewards[i];
            if (r.SuccessfullySelected)
            {
                continue;
            }
            left = true;
            if (r is LinkedRewardSet || r.ParentRewardSet != null)
            {
                return null; // the game has no such reward yet, and the network has never seen one
            }
            if (Takes(run, me, r))
            {
                d.Add(Verb.ChooseOption, seat, GameRef.OfReward(r, i), flags: r is GoldReward ? ActionFlags.AutoGold : ActionFlags.None);
            }
        }
        if (!(left && set.DisallowSkipping) && MegaCrit.Sts2.Core.Hooks.Hook.ShouldProceedToNextMapPoint(run))
        {
            d.Add(Verb.Proceed, seat);
        }
        Seal(d, ctx, roomLevel: true);
        return d.Actions.Count == 0 ? null : d;
    }

    /// <summary>As in training: a click that does nothing is no option (a potion without room for it, an upgrade or a removal without a card for it).</summary>
    private static bool Takes(RunState run, Player me, Reward r) => r switch
    {
        PotionReward p => me.HasOpenPotionSlots || p.Potion == null || !MegaCrit.Sts2.Core.Hooks.Hook.ShouldProcurePotion(run, me.Creature.CombatState, p.Potion, me),
        _ when Versions.IsUpgradeReward(r) => me.Deck.Cards.Any(static c => c.IsUpgradable),
        CardRemovalReward => me.Deck.Cards.Any(static c => c.IsRemovable),
        _ => true,
    };

    /// <summary>The local player's event page (own instance, or the team vote of a shared event).</summary>
    internal static Decision Event(RunManager rm, int seat, Player me)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        var es = rm.EventSynchronizer;
        if (es == null || es._canonicalEvent == null)
        {
            return null;
        }
        var ev = es.GetEventForPlayer(me);
        if (ev == null || ev.IsFinished)
        {
            return null;
        }
        bool shared = es.IsShared;
        if (shared && es.GetPlayerVote(me) != null)
        {
            return null; // already voted on this page
        }
        RunContext ctx = Context(rm.State);
        var context = new EventContext();
        context.BeginPage(ev);
        context.SeatVotes.Clear();
        if (shared)
        {
            foreach (Player p in rm.State.Players)
            {
                uint? v = es.GetPlayerVote(p);
                context.SeatVotes.Add(v.HasValue ? (int)v.Value : -1);
            }
        }
        Decision d = new Decision().Reset(DecisionKind.Event, actingSeat: seat, context: context);
        bool multi = rm.State.Players.Count > 1;
        var options = ev.CurrentOptions;
        for (int i = 0; i < options.Count; i++)
        {
            var o = options[i];
            bool willKill = o.WillKillPlayer?.Invoke(me) ?? false;
            EventOptionInfo view = context.AddOption(o, i, willKill);
            if (o.IsLocked || (o.WasChosen && o.DisableOnChosen) || (multi && willKill) || o.IsProceed)
            {
                continue;
            }
            view.Legal = true;
            d.Add(Verb.ChooseOption, seat, GameRef.OfEventOption(o, i));
        }
        return d.Actions.Count < 2 ? null : Seal(d, ctx, roomLevel: true);
    }

    /// <summary>The local player's rest site, as long as there is something to choose: also after a cancelled choice (the options stay), and with the
    /// Miniature Tent after a choice. Otherwise a choice empties the list.</summary>
    internal static Decision Rest(RunManager rm, int seat, Player me)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        var rs = rm.RestSiteSynchronizer;
        if (rs == null)
        {
            return null;
        }
        IReadOnlyList<RestSiteOption> options = rs.GetOptionsForPlayer(me) ?? (IReadOnlyList<RestSiteOption>)Array.Empty<RestSiteOption>();
        RunContext ctx = Context(rm.State);
        int done = rm.State.CurrentMapPointHistoryEntry?.PlayerStats?.FirstOrDefault(e => e.PlayerId == me.NetId)?.RestSiteChoices?.Count ?? 0; // only what was carried out
        var context = new RestContext { Options = options, Successes = done };
        int seats = rm.State.Players.Count;
        Decision d = new Decision().Reset(DecisionKind.Rest, actingSeat: seat, context: context);
        for (int i = 0; i < options.Count; i++)
        {
            if (!options[i].IsEnabled)
            {
                continue;
            }
            if (options[i] is MendRestSiteOption)
            {
                for (int t = 0; t < seats; t++)
                {
                    if (t != seat)
                    {
                        d.Add(Verb.ChooseOption, seat, GameRef.OfRestOption(options[i], i), aux: t);
                    }
                }
                continue;
            }
            d.Add(Verb.ChooseOption, seat, GameRef.OfRestOption(options[i], i));
        }
        if (done > 0)
        {
            d.Add(Verb.Proceed, seat);
        }
        return d.Actions.Count < 2 ? null : Seal(d, ctx, roomLevel: true);
    }

    /// <summary>
    /// The relics of the opened treasure chest (training: TREASURE / RELIC page, one ChooseOption per relic). Alone "skip" is an option too; with
    /// several players there is none, and the votes the other seats cast so far are part of the frame. Null once this player has chosen.
    /// </summary>
    internal static Decision Treasure(RunManager rm, int seat, Player me)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        var trs = rm.TreasureRoomRelicSynchronizer;
        var relics = trs?.CurrentRelics;
        if (rm.State.CurrentRoom is not MegaCrit.Sts2.Core.Rooms.TreasureRoom room || relics == null || relics.Count == 0
            || trs.GetPlayerVote(me) is not { voteReceived: false })
        {
            return null;
        }
        RunContext ctx = Context(rm.State);
        var context = new TreasureContext { Room = room, Relics = relics };
        bool alone = rm.State.Players.Count == 1;
        foreach (Player p in alone ? Array.Empty<Player>() : rm.State.Players)
        {
            var v = trs.GetPlayerVote(p);
            context.SeatVotes.Add(v != null && v.voteReceived && v.index.HasValue ? v.index.Value : -1);
        }
        Decision d = new Decision().Reset(DecisionKind.Treasure, actingSeat: seat, subKind: (int)TreasurePhase.Relic, context: context);
        for (int i = 0; i < relics.Count; i++)
        {
            d.Add(Verb.ChooseOption, seat, GameRef.OfTreasureRelic(relics[i], i));
        }
        if (alone)
        {
            d.Add(Verb.Skip, seat);
        }
        return Seal(d, ctx, roomLevel: true);
    }

    /// <summary>The team's next map point (training: one MAP decision for the team, the votes cast so far shown).</summary>
    internal static Decision Map(RunManager rm, int seat, IReadOnlyList<MegaCrit.Sts2.Core.Map.MapPoint> travelable)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        RunState run = rm.State;
        var ms = rm.MapSelectionSynchronizer;
        RunContext ctx = Context(run);
        var context = new MapContext { Map = run.Map };
        context.Travelable.AddRange(travelable);
        context.SeatVotes.Clear();
        foreach (Player p in run.Players)
        {
            var v = ms?.GetVote(p);
            context.SeatVotes.Add(v != null && v.Value.mapGenerationCount == ms.MapGenerationCount
                                  && travelable.Any(t => t.coord == v.Value.coord) ? run.Map.GetPoint(v.Value.coord) : null);
        }
        Decision d = new Decision().Reset(DecisionKind.Map, actingSeat: seat, context: context);
        foreach (var point in travelable)
        {
            d.Add(Verb.Travel, seat, GameRef.OfMapPoint(point));
        }
        return d.Actions.Count < 2 ? null : Seal(d, ctx, roomLevel: true);
    }

    /// <summary>The local player's shop: buy any purchasable entry, or leave.</summary>
    internal static Decision Shop(RunManager rm, int seat, Player me)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        RunState run = rm.State;
        var fake = FakeShop.Event(rm, me);
        if ((fake != null ? fake.Inventory : Versions.ShopOf(rm, me)) is not { } inventory || Versions.Buying(inventory))
        {
            return null;
        }
        RunContext ctx = Context(run);
        var context = new ShopContext { Inventory = inventory, FakeMerchant = fake != null };
        Decision d = new Decision().Reset(DecisionKind.Shop, actingSeat: seat, context: context);
        var entries = Versions.Entries(inventory);
        for (int i = 0; i < entries.Count; i++)
        {
            if (Purchasable(entries[i], me, run))
            {
                d.Add(Verb.ChooseOption, seat, GameRef.OfShopEntry(entries[i], i));
            }
        }
        d.Add(Verb.Proceed, seat);
        return Seal(d, ctx, roomLevel: true, me); // a foul potion can be thrown at both merchants; only "leave" is left when nothing can be paid: that is said as well
    }

    /// <summary>As in training: stocked, affordable, and a take that does something.</summary>
    private static bool Purchasable(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry e, Player player, RunState run)
    {
        if (!e.IsStocked || !e.EnoughGold)
        {
            return false;
        }
        switch (e)
        {
            case MegaCrit.Sts2.Core.Entities.Merchant.MerchantPotionEntry pe:
                return pe.Model != null && player.HasOpenPotionSlots && MegaCrit.Sts2.Core.Hooks.Hook.ShouldProcurePotion(run, player.Creature.CombatState, pe.Model, player);
            case MegaCrit.Sts2.Core.Entities.Merchant.MerchantCardRemovalEntry:
                return player.Deck.Cards.Any(c => c.IsRemovable);
            default:
                return true;
        }
    }

    /// <summary>
    /// The question for a card prompt of the local player: the cards his screen shows and the limits of the entry point.
    /// It is only read: the player answers on the game's own screen.
    /// </summary>
    internal static CardSelectFrame SelectFrame(RunState run, int seat, SelectionPrompt p)
    {
        if (!EnsureLoaded())
        {
            return null;
        }
        List<MegaCrit.Sts2.Core.Models.CardModel> list = RemoteCandidates.Rebuild(p);
        if (list == null || list.Count == 0)
        {
            return null;
        }
        Context(run);
        return new CardSelectFrame(seat, p, list, p.ExpectMin, p.ExpectMax);
    }

    /// <summary>The frame's decision with the picks made so far (SELECT_CARD per candidate, SKIP / CONFIRM / CANCEL).</summary>
    internal static Decision SelectStep(RunState run, CardSelectFrame f)
    {
        RunContext ctx = Context(run);
        Decision d;
        try
        {
            d = f.Build(ctx);
        }
        catch (Exception e)
        {
            Log.Info($"[{Entry.Id}] the open prompt has changed, asked anew: {e.GetBaseException().Message}", 1);
            Advisor.AskAgain();
            return null;
        }
        return d.Actions.Count == 0 ? null : Seal(d, ctx, roomLevel: false);
    }

    /// <summary>This card of a prompt that wants several is picked. Returns the copy to take: equal cards are one option, the action always names the first of them, and some of them may be
    /// <paramref name="taken"/> by the player or by an earlier pick.</summary>
    internal static MegaCrit.Sts2.Core.Models.CardModel SelectPick(CardSelectFrame f, LegalAction a, List<MegaCrit.Sts2.Core.Models.CardModel> taken)
    {
        int option = a.Source.Index;
        MegaCrit.Sts2.Core.Models.CardModel free = Copies(f, option).FirstOrDefault(c => !Picks.Holds(taken, c));
        f.Pick(option);
        return free;
    }

    /// <summary>What the player has picked himself: the next question is the one after these picks.</summary>
    internal static void SelectPicked(CardSelectFrame f, List<MegaCrit.Sts2.Core.Models.CardModel> picked)
    {
        foreach (MegaCrit.Sts2.Core.Models.CardModel c in picked)
        {
            for (int option = 0; option < f.Context.Options.Count; option++)
            {
                if (Copies(f, option).Any(x => ReferenceEquals(x, c)))
                {
                    f.Pick(option);
                    break;
                }
            }
        }
    }

    private static IEnumerable<MegaCrit.Sts2.Core.Models.CardModel> Copies(CardSelectFrame f, int option)
    {
        int count = f.Context.OptionCounts?[option] ?? 1;
        for (int i = 0; i < count; i++)
        {
            yield return f.InstanceOf(option, i);
        }
    }

    // ---- a question in slices ----

    private static long _signature, _signatureNow;
    private static bool _overtaken;
    private static DecisionKind _kind;

    /// <summary>The finished question; valid after Ready until the next <see cref="Begin"/>.</summary>
    internal static byte[] Bytes { get; private set; }

    /// <summary>Begins the question for a decision; one that was still being built is forgotten.</summary>
    /// <param name="signature">The caller's own number for what the game shows now. It must change with everything a question reads.</param>
    internal static void Begin(Decision d, int stepId, long signature)
    {
        Bytes = null;
        _signature = signature;
        _overtaken = false;
        _kind = d.Kind;
        SetFlags(_enc, ref _encFlags, Brain.ResetFlags);
        d.Episode.Fights.Read(d.Episode.Run);
        _enc.GiveUp();
        _slices.Start(d, 1, stepId, 0, static () => _signatureNow == _signature);
    }

    /// <summary>
    /// One slice of at most 2 ms (and the rest of the step it is in). ThrownAway: the game shows something else by now, or
    /// <see cref="Encode"/> was needed in between; build a new decision and begin again. An error of the encoder comes out
    /// here as an exception, as from <see cref="Encode"/>, and the question is gone.
    /// </summary>
    internal static State Tick(long signature)
    {
        if (Bytes != null)
        {
            return signature == _signature ? State.Ready : State.ThrownAway;
        }
        if (_overtaken || _enc is not { Busy: true })
        {
            return State.ThrownAway;
        }
        _signatureNow = signature;
        switch (_slices.Tick())
        {
            case QuestionInSlices.State.Working:
                return State.Working;
            case QuestionInSlices.State.Ready:
                Bytes = Finished(_enc, _kind);
                return State.Ready;
            default:
                return State.ThrownAway;
        }
    }

    /// <summary>The question for a decision in one piece. One that is being built in slices is given up.</summary>
    internal static byte[] Encode(Decision d, int resetFlags, int stepId)
    {
        _overtaken |= _enc.Busy;
        _enc.GiveUp();
        SetFlags(_enc, ref _encFlags, resetFlags);
        d.Episode.Fights.Read(d.Episode.Run);
        _enc.EncodeDecision(d, 1, stepId, 0);
        return Finished(_enc, d.Kind);
    }

    /// <summary>Which tables belong into a question is written in the network's file.</summary>
    private static void SetFlags(ObsEncoder enc, ref int current, int flags)
    {
        if (current != flags)
        {
            current = flags;
            enc.Options = EncoderOptions.FromResetFlags(flags, 0, -1);
        }
    }

    private static int _unknownTold;

    private static byte[] Finished(ObsEncoder enc, DecisionKind kind)
    {
        if (_unknownTold < _names.UnknownLog.Count && _unknownTold < 40)
        {
            // cards and other things of other mods: "unknown" to the network, everything else of the advice stays as it is
            Log.Info($"[{Entry.Id}] not known to the network: {string.Join(", ", _names.UnknownLog.Skip(_unknownTold).Take(40))}", 1);
            _unknownTold = _names.UnknownLog.Count;
        }
        byte[] bytes = enc.Payload.ToArray();
#if COACH_TEST
        TestDoor.Note(kind, bytes);
#endif
        return bytes;
    }

    // ---- the calculated numbers for the team panel ----

    private struct Done
    {
        internal SeatCalc Calc;
        internal long Signature;
        internal bool Any, Ended;
    }

    private static readonly Done[] _calcs = new Done[RunContext.MaxSeats];
    private static ObsEncoder _calcEnc;
    private static QuestionInSlices _calcSlices;
    private static int _calcFlags = -1, _calcSeat = -1;
    private static long _calcSignature, _calcSignatureNow;
    private static bool _calcEnded;
    private static Creature _calcBody;
    private static ulong _calcFrame;

    /// <summary>The number of the picture that is being drawn (a check outside the game sets its own).</summary>
    internal static Func<ulong> FrameNumber = static () => Godot.Engine.GetProcessFrames();

    /// <summary>
    /// The numbers for one player's turn: what will hit him, what his hand can do about it and to each enemy. His combat
    /// decision is built as if it were the local player's, on an encoder of its own; nothing is sent anywhere.
    ///
    /// Call it for every seat in every picture until each has its numbers. It works on one question at a time and on one
    /// slice per picture. Null until the numbers of this very state are ready, and also when there are none (not his
    /// move); <see cref="LastCalc"/> tells the two apart. Nothing is begun between two actions of a busy queue, except
    /// when it waits for a player's choice (<see cref="Between.AtRest"/>): the next action would make it useless.
    /// </summary>
    internal static SeatCalc CalcFor(RunManager rm, int seat, Creature body, bool between = false, bool ended = false)
    {
        if (Brain.ResetFlags == 0 || (uint)seat >= (uint)_calcs.Length || !EnsureLoaded() || rm.State is not { } run)
        {
            return null; // without the network's file nobody knows which numbers belong in
        }
        long now = Advisor.CombatSignature(run);
        ref Done done = ref _calcs[seat];
        if (done.Any && done.Signature == now && done.Ended == ended)
        {
            return done.Calc;
        }
        if (between && !Between.AtRest(CombatManager.Instance, rm))
        {
            return null;
        }
        ulong frame = FrameNumber();
        if (frame == _calcFrame)
        {
            return null; // this picture has had its slice
        }
        if (_calcEnc.Busy && (_calcSignature != now || frame - _calcFrame > 30))
        {
            _calcSlices.Stop(); // the game has moved on, or nobody asks for that player any more
        }
        if (_calcEnc.Busy && _calcSeat != seat)
        {
            return null; // another player's numbers come first
        }
        _calcFrame = frame;
        try
        {
            if (!_calcEnc.Busy || _calcEnded != ended)
            {
                string notReady = LastNotReady;
                Decision d = between ? Between.Build(rm, seat, count: false, ended) : Combat(rm, seat, ended);
                LastNotReady = notReady;
                if (d == null)
                {
                    // He may still get a move without the signature changing (his hand is just being dealt), so he is asked again,
                    // unless he has ended the turn: then all have, and nobody has a move.
                    done = ended ? new Done { Any = true, Signature = now, Ended = true } : default;
                    return null;
                }
                _calcSeat = seat;
                _calcSignature = now;
                _calcEnded = ended;
                _calcBody = body;
                SetFlags(_calcEnc, ref _calcFlags, Brain.ResetFlags);
                d.Episode.Fights.Read(run);
                _calcEnc.GiveUp();
                _calcSlices.Start(d, 1, 0, 0, static () => _calcSignatureNow == _calcSignature);
            }
            _calcSignatureNow = now;
            if (_calcSlices.Tick() != QuestionInSlices.State.Ready)
            {
                return null;
            }
        }
        catch
        {
            _calcEnc.GiveUp();
            done = new Done { Any = true, Signature = now, Ended = ended }; // the same error would come back in every picture
            throw;
        }
        done = new Done { Any = true, Signature = now, Ended = ended, Calc = ReadCalc(_calcEnc, _calcBody) };
        return done.Calc;
    }

    /// <summary>
    /// The numbers worked out last for a seat, and the signature (Advisor.CombatSignature) of the state they belong to.
    /// Null together with the signature of now means: finished, and there are none.
    /// </summary>
    internal static SeatCalc LastCalc(int seat, out long signature)
    {
        Done done = (uint)seat < (uint)_calcs.Length ? _calcs[seat] : default;
        signature = done.Any ? done.Signature : long.MinValue;
        return done.Calc;
    }

    private static SeatCalc ReadCalc(ObsEncoder enc, Creature body)
    {
        FrameWriter w = enc.Writer;
        IReadOnlyDictionary<Creature, int> rows = enc.CreatureRows;
        if (!rows.TryGetValue(body, out int me))
        {
            return null;
        }
        var c = new SeatCalc();
        for (int i = 0; i < w.CalcCount(FrameWriter.CalcTurn); i++)
        {
            Span<int> r = w.CalcRow(FrameWriter.CalcTurn, i);
            if (r[TurnC.OwnerRow] != me)
            {
                continue;
            }
            c.Valid = true;
            c.Incoming = r[TurnC.Incoming];
            c.EndBlock = r[TurnC.EndBlock];
            c.EndDmg = r[TurnC.EndDmg];
            c.EndLoss = r[TurnC.EndLoss];
            c.LossNow = r[TurnC.HpLossNow];
            c.LossMin = r[TurnC.HpLossMin];
            c.BlockReachable = r[TurnC.BlockReachable];
            c.Flags = r[TurnC.Flags];
        }
        if (!c.Valid)
        {
            return null;
        }
        var byRow = new Dictionary<int, Creature>();
        foreach (var kv in rows)
        {
            byRow[kv.Value] = kv.Key;
        }
        for (int i = 0; i < w.CalcCount(FrameWriter.CalcFoe); i++)
        {
            Span<int> r = w.CalcRow(FrameWriter.CalcFoe, i);
            if (byRow.TryGetValue(r[FoeC.OwnerRow], out Creature foe))
            {
                c.Foes.Add((foe, r[FoeC.ToKill], r[FoeC.DmgReachable], r[FoeC.Flags]));
            }
        }
        return c;
    }

#if COACH_TEST
    /// <summary>
    /// Only in a test build: --coach-test=FOLDER writes one line per question (kind, length, check sum without the
    /// question's number and building time), so that two versions of the mod can be compared in the same game.
    /// </summary>
    private static class TestDoor
    {
        private static readonly string Target =
            MegaCrit.Sts2.Core.Helpers.CommandLineHelper.GetValue("coach-test") is { Length: > 0 } folder ? Path.Combine(folder, "questions.txt") : null;

        internal static void Note(DecisionKind kind, byte[] question)
        {
            if (Target == null)
            {
                return;
            }
            byte[] copy = (byte[])question.Clone();
            copy.AsSpan(Hd.StepId * 4, 4).Clear();
            copy.AsSpan(Hd.HostUs * 4, 4).Clear();
            File.AppendAllText(Target, $"{kind} {copy.Length} {Convert.ToHexString(SHA256.HashData(copy), 0, 10)}\n");
        }
    }
#endif
}
