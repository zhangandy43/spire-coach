using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// Help for a player who loads a fight again. It writes down what every player does in a fight (the game carries out everybody's actions here
/// as well) and how the fight ended (<see cref="ReloadStore"/>), and from the second try on it moves the star away from the line that lost, or
/// along the best win that was given up (<see cref="ReloadRules"/>). Nothing is simulated and nothing in the game is changed.
/// Only when the player has switched the reload hints on; otherwise nothing is written down either.
/// </summary>
internal static class ReloadWatch
{
    /// <summary>"Go back to the best win" repeats a try exactly in the game (tried alone and with a teammate), so a bad win that is
    /// given up is not lost: the higher limit at the second last boss holds.</summary>
    private const bool WayBack = true;

    private static object _fight;
    private static RunState _run;
    private static ReloadRoom _room;
    private static ReloadTry _now;
    private static bool _door;
    private static PlayerChoiceSynchronizer _choices;
    private static readonly ConditionalWeakTable<GameAction, object> Begun = new ConditionalWeakTable<GameAction, object>();
    private static readonly ConditionalWeakTable<GameAction, object> Starred = new ConditionalWeakTable<GameAction, object>();
    private static readonly List<List<string>> Potions = new List<List<string>>(); // by seat and slot: a potion has left its slot when its action begins

    // What the enemies have lost, health and block, in this round and in the best round of the fight.
    private static readonly Dictionary<Creature, int> Had = new Dictionary<Creature, int>(ReferenceEqualityComparer.Instance);
    private static int _dealt, _mostDealt, _dealtRound;

    private static void Watch()
    {
        if (_fight is not CombatState cs)
        {
            return;
        }
        if (cs.RoundNumber != _dealtRound)
        {
            _mostDealt = Math.Max(_mostDealt, _dealt);
            (_dealt, _dealtRound) = (0, cs.RoundNumber);
        }
        if (Had.Count > cs.Enemies.Count)
        {
            foreach (Creature gone in Had.Keys.Where(e => !cs.Enemies.Contains(e)).ToList()) // killed and taken away between two frames
            {
                _dealt += cs.CurrentSide == CombatSide.Player ? Had[gone] : 0;
                Had.Remove(gone);
            }
        }
        foreach (Creature e in cs.Enemies)
        {
            int now = Math.Max(0, e.CurrentHp) + (cs.CurrentSide == CombatSide.Player ? e.Block : 0); // the block that is gone when their turn begins was not hit away
            if (cs.CurrentSide == CombatSide.Player && Had.TryGetValue(e, out int before) && now < before)
            {
                _dealt += before - now;
            }
            Had[e] = now;
        }
    }

    private static bool _again, _moved, _canEnd, _middle;
    private static ReloadTry _led; // the win this try goes after, null: none
    private static int _round; // the newest round of this fight, for when it is over
    private static int _step, _of, _movedStars, _followed;

    /// <summary>The star stands on the recorded play, but by the record a teammate is first.</summary>
    internal static bool Wait { get; private set; }

    private static bool On => Settings.On("reload");

    /// <summary>The number of this try; 1: the first one.</summary>
    internal static int Try => _fight != null && _door && !_middle ? _room.Tries.Count + 1 : 1;

    /// <summary>The fight was lost before: a star on a potion must not be overlooked.</summary>
    internal static bool Strong => On && Try > 1 && _room.Tries.Exists(static t => t.Bad);

    private static bool Following => _of > 0;

    /// <summary>The cards of the open prompt are those of a try before, or were moved away from one.</summary>
    internal static bool LedSelect { get; private set; }

    /// <summary>Switched off. A fight that is on when it goes on counts as begun in the middle: nobody has seen what was played.</summary>
    internal static void Stop()
    {
        if (_choices != null)
        {
            _choices.PlayerChoiceReceived -= OnChoice;
            _choices = null;
        }
        _fight = null;
        _run = null;
        _again = Wait = LedSelect = false;
        _of = 0;
        _outside = default;
        _late = true;
    }

    private static bool _late;

    // ---- what happens ------------------------------------------------------------------------------------------------

    /// <summary>First thing in every frame: did a fight begin or end?</summary>
    internal static void Tick(RunManager rm, RunState run, Player me)
    {
        if (!On)
        {
            Stop();
            return;
        }
        object state = me != null && CombatManager.Instance?.IsInProgress == true ? me.Creature.CombatState : null;
        if (_fight != null && !ReferenceEquals(state, _fight))
        {
            Over(run);
        }
        PlayerChoiceSynchronizer choices = run == null ? null : rm.PlayerChoiceSynchronizer;
        if (!ReferenceEquals(choices, _choices))
        {
            if (_choices != null)
            {
                _choices.PlayerChoiceReceived -= OnChoice;
            }
            _choices = choices;
            if (choices != null)
            {
                choices.PlayerChoiceReceived += OnChoice;
            }
        }
        if (state == null)
        {
            _outside = run != null && me != null ? (run, Door(run)) : default;
            _late = false;
            return;
        }
        bool begins = _fight == null;
        if (_fight == null)
        {
            _fight = state;
            _run = run;
            _room = ReloadStore.Of(Advisor.RunId(run), run.TotalFloor, Advisor.FightId(run));
            _now = new ReloadTry();
            _door = _again = _moved = _canEnd = Wait = false;
            _middle = Round > 1 || _late;
            _led = null;
            _step = _of = _movedStars = _followed = 0;
            Had.Clear();
            _dealt = _mostDealt = _dealtRound = 0;
            if (_room.Tries.Count > 0 && _room.Tries[^1].Bad)
            {
                // "Passed over in this fight" was meant for the try that is over: after a loss the potions are offered again.
                RunMemory.Of(Advisor.RunId(run)).Potions.RemoveWhere(p => p.Floor == run.TotalFloor && p.Fight == _room.Fight);
            }
        }
        if (begins)
        {
            AtDoor();
        }
        Watch();
        _round = Round;
        // In every frame: the numbers of the team panel come up to 0.3 s after the first star of a round, and the red line takes the place of the word.
        bool near = _again && Round == _now.Until && (_fight as CombatState)?.CurrentSide == CombatSide.Player && Settings.Enabled && Settings.Show && !Board.Open
            && Team.Seats.Exists(static s => s.Calc != null) && ReloadRules.GivenUp(true, Dying()) && !(Settings.On("danger") && Team.Line().Contains("#ff6b6b", StringComparison.Ordinal));
        if (near != _now.Near)
        {
            _now.Near = near;
            if (_now.Plays.Count > 0) // a try without a play is no try
            {
                ReloadStore.Save(_room, _middle ? null : _now); // the window can be closed at any moment
            }
        }
        while (Potions.Count < run.Players.Count)
        {
            Potions.Add(new List<string>());
        }
        for (int i = 0; i < run.Players.Count; i++)
        {
            Potions[i].Clear();
            for (int k = 0; k < run.Players[i].PotionSlots.Count; k++)
            {
                Potions[i].Add(run.Players[i].GetPotionAtSlotIndex(k)?.Id.Entry ?? "?");
            }
        }
    }

    /// <summary>What everybody has at the first decision of the fight: the same floor of an older save, or another run with this seed, is not the same fight.</summary>
    private static void AtDoor()
    {
        if (_door || _fight == null)
        {
            return;
        }
        _door = true;
        if (_middle)
        {
            _now.Door = _now.Share = Share();
            return;
        }
        string door = ReferenceEquals(_outside.Run, _run) ? _outside.Door : Door(_run);
        if (_room.Door != door)
        {
            if (_room.Tries.Count > 0)
            {
                Log.Info($"[{Entry.Id}] reload: not the same door ({_room.Door} -> {door}), {_room.Tries.Count} tries forgotten.", 1);
            }
            _room.Tries.Clear();
            _room.Door = door;
        }
        _now.Door = _now.Share = Share();
        if (_room.Tries.Count > 0)
        {
            Log.Info($"[{Entry.Id}] reload: try {Try} of {_room.Fight} floor {_room.Floor}, before: {string.Join(", ", _room.Tries.Select(static t => $"{t.End}{(t.Near ? " near a win" : "")} {t.Plays.Count} plays {t.Share / 10}%"))}{(ReloadRules.Back(_room.Tries) != null ? " | goes back to the best win" : "")}.", 1);
        }
    }

    private static (RunState Run, string Door) _outside;

    private static string Door(RunState run) => string.Join("|", run.Players.Select(static p =>
        $"{p.Creature.CurrentHp}/{p.Creature.MaxHp} {p.Gold} {p.Deck.Cards.Count} {string.Join("+", p.PotionSlots.Select(static x => x?.Id.Entry ?? "-"))}"));

    private static int Share() => 1000 * _run.Players.Sum(static p => Math.Max(0, p.Creature.CurrentHp)) / Math.Max(1, _run.Players.Sum(static p => p.Creature.MaxHp));

    private static int SeatOf(ulong id)
    {
        for (int i = 0; i < _run.Players.Count; i++)
        {
            if (_run.Players[i].NetId == id)
            {
                return i;
            }
        }
        return -1;
    }

    private static int Round => (_fight as CombatState)?.RoundNumber ?? 0;

    /// <summary>"STRIKE_SILENT+"; an enchantment, an affliction or another cost than the printed one behind it, so that the right one of two unlike copies is starred: "STRIKE_SILENT~SHARP2~0".</summary>
    private static string Card(CardModel c) => c.Id.Entry + (c.IsUpgraded ? "+" : "")
        + (c.Enchantment is { } e ? $"~{e.Id.Entry}{e.Amount}" : "") + (c.Affliction is { } a ? $"~{a.Id.Entry}{a.Amount}" : "")
        + (!c.EnergyCost.CostsX && c.EnergyCost.GetWithModifiers(MegaCrit.Sts2.Core.Entities.Cards.CostModifiers.All) is var cost && cost != c.EnergyCost.Canonical ? "~" + cost : "");

    /// <summary>Only the name and "+", as it was written down before.</summary>
    private static string Plain(string word) => System.Text.RegularExpressions.Regex.Replace(word, "~[^,]*", "");

    /// <summary>The local player's action was clicked: was it what the star stood on?</summary>
    internal static void Clicked(GameAction a, string key)
    {
        if (_fight != null && key == Journal.StarKey)
        {
            Starred.AddOrUpdate(a, true);
        }
    }

    /// <summary>The game is about to carry out an action, of whichever player.</summary>
    internal static void Before(GameAction a)
    {
        if (_fight == null || a is not (PlayCardAction or UsePotionAction or EndPlayerTurnAction or UndoEndPlayerTurnAction))
        {
            return;
        }
        int seat = SeatOf(a.OwnerId);
        if (seat < 0 || !Begun.TryAdd(a, true))
        {
            return;
        }
        AtDoor();
        int round = Round;
        if (a is UndoEndPlayerTurnAction)
        {
            int last = _now.Plays.FindLastIndex(p => p.Seat == seat);
            if (last >= 0 && _now.Plays[last].What == "END" && _now.Plays[last].Round == round)
            {
                _now.Plays.RemoveAt(last);
            }
            return;
        }
        var play = new ReloadPlay { Seat = seat, Round = round, Star = Starred.TryGetValue(a, out _) };
        switch (a)
        {
            case PlayCardAction c:
                CardModel card = c._card ?? c.NetCombatCard.ToCardModelOrNull();
                play.What = "PLAY:" + (card != null ? Card(card) : c.CardModelId.Entry);
                play.Target = c.TargetId?.ToString() ?? "";
                break;
            case UsePotionAction u:
                play.What = "POTION:" + (seat < Potions.Count && (int)u.PotionIndex < Potions[seat].Count ? Potions[seat][(int)u.PotionIndex] : "?");
                play.Target = u.TargetId?.ToString() ?? "";
                break;
            default:
                play.What = "END";
                break;
        }
        ReloadTry t = _now;
        a.BeforeCancelled += _ => t.Plays.Remove(play); // its target is dead, or it can no longer be paid: nothing was carried out
        Add(play);
    }

    private static void Add(ReloadPlay p)
    {
        _now.Plays.Add(p);
        _now.Share = Share();
        ReloadStore.Save(_room, _middle ? null : _now);
    }

    /// <summary>Somebody has answered a prompt of a card or a potion.</summary>
    private static void OnChoice(Player who, uint id, NetPlayerChoiceResult r)
    {
        try // called from inside the game's own work
        {
            if (_fight == null || CombatManager.Instance?.IsInProgress != true || SeatOf(who.NetId) is not (>= 0 and var seat))
            {
                return;
            }
            List<string> cards = r.combatCards?.Select(static c => c.ToCardModelOrNull()).Where(static c => c != null).Select(Card).ToList()
                ?? r.canonicalCards?.Select(Card).ToList();
            if (cards == null && r.indexes != null && Prompts.Of(who)?.GivenCards is { } given)
            {
                cards = r.indexes.Where(i => i >= 0 && i < given.Count).Select(i => Card(given[i])).ToList(); // "one of three" and the grids report places
            }
            cards?.Sort(StringComparer.Ordinal); // the stars show no order, and the game sorts before it shuffles
            string what = cards != null ? string.Join(",", cards) : r.indexes != null ? string.Join(",", r.indexes) : r.playerId is { } p ? "P" + SeatOf(p) : "-";
            bool star = ReferenceEquals(who, Advisor.Me(_run)) && cards != null && Advisor.Kind == DecisionKind.CardSelect
                && Picks.Stars().Select(static c => c.Id.Entry).OrderBy(static x => x, StringComparer.Ordinal).SequenceEqual(cards.Select(static c => Plain(c).TrimEnd('+')).OrderBy(static x => x, StringComparer.Ordinal));
            Add(new ReloadPlay { Seat = seat, Round = Round, What = "SELECT:" + what, Star = star });
        }
        catch (Exception e)
        {
            Log.Warn($"[{Entry.Id}] reload: a choice was not written down: {e.Message}", 1);
        }
    }

    private static void Over(RunState run)
    {
        ReloadTry t = _now;
        ReloadRoom room = _room;
        bool dead = _run.Players.All(static p => p.Creature.CurrentHp <= 0) || (ReferenceEquals(run, _run) && run.IsGameOver && RunManager.Instance.WinTime <= 0);
        t.End = dead ? ReloadTry.Lost : ReferenceEquals(run, _run) && (_fight as CombatState)?.Enemies.Any(static e => e.IsAlive) != true ? ReloadTry.Won : ReloadTry.Left;
        _fight = null;
        _again = Wait = false;
        _of = 0;
        if (t.Plays.Count > 0)
        {
            Log.Info($"[{Entry.Id}] reload: try {room.Tries.Count + 1} of {room.Fight} {t.End}{(t.Near && !dead ? " near a win" : "")}, {t.Plays.Count} plays, team health {t.Door / 10}% > {t.Share / 10}%, stars moved {_movedStars}, along the best win {_followed}.", 1);
        }
        if (dead)
        {
            t.Near = false;
        }
        if (t.End != ReloadTry.Won && t.Plays.Count > 0 && !_middle && _led is { Near: true } win)
        {
            if (ReloadRules.Judge(win, t.Plays, _round, dead))
            {
                Forgotten(win, win.Aside >= 2 ? "its line was left in two tries in a row" : "playing it again did not win");
            }
            else if (win.Aside > 0)
            {
                Log.Info($"[{Entry.Id}] reload: the line of the best win was left, it is offered once more.", 1);
            }
        }
        if (t.End == ReloadTry.Won)
        {
            room.Tries.Clear(); // the game has saved: this fight does not come back
            room.Door = "";
        }
        else if (t.Plays.Count > 0 && !_middle)
        {
            room.Tries.Add(t);
        }
        ReloadStore.Save();
    }

    // ---- the star ----------------------------------------------------------------------------------------------------

    private static string What(Player me, LegalAction a) => a.Verb switch
    {
        Verb.PlayCard when a.Source.Card is CardModel c => "PLAY:" + Card(c),
        Verb.UsePotion => "POTION:" + (PassedPotions.Of(me, a)?.Id.Entry ?? "?"),
        Verb.EndTurn => "END",
        Verb.SelectCard when a.Source.Card is CardModel c => "SELECT:" + Card(c),
        _ => a.Verb.ToString(),
    };

    private static string Target(LegalAction a) => a.Target.Kind == RefKind.Creature && a.Target.Creature is Creature c ? c.CombatId?.ToString() ?? "" : "";

    /// <summary>An answer for a play in a fight, the best option first. True: this rule has placed the star, the others leave it alone.</summary>
    internal static bool Apply(RunState run, Player me, Decision d, List<Advisor.Ranked> ranking, Func<LegalAction, Advisor.Ranked> make, ref string more)
    {
        _again = Wait = false;
        _of = 0;
        if (_fight == null || me == null || !ReferenceEquals(run, _run))
        {
            return false;
        }
        AtDoor();
        _now.Share = Share();
        _canEnd = CanEnd(run, ranking[0]);
        if (!On || _middle) // the plays of the first rounds are not known: nothing to compare with the tries before
        {
            return false;
        }
        int seat = SeatOf(me.NetId), n = Try;
        var room = run.CurrentRoom as CombatRoom;
        bool boss = room?.RoomType == RoomType.Boss;
        bool secondLast = boss && run.CurrentActIndex == run.Acts.Count - 1 && run.Act.HasSecondBoss && Advisor.FightId(run) == run.Act.BossEncounter?.Id.Entry;
        _led ??= ReloadRules.Back(_room.Tries);
        if (ReloadRules.Back(_room.Tries) is { } line && ReloadRules.Failed(line, _now.Plays, Round, lost: false))
        {
            ReloadRules.Drop(line);
            Forgotten(line, $"played again it did not win in round {line.Until}");
        }
        ReloadTry best = ReloadRules.Best(_room.Tries);
        _again = _canEnd && ReloadRules.Again(secondLast, boss, n, _now.Door, _now.Share, WayBack, best);
        if (_again)
        {
            _now.Until = Round;
            more += n > 2 ? $" | a try before had {best.Share / 10}%" : "";
            more += Dying() ? " | somebody is about to die, so this is no win" : "";
            more += $" | reload better, the team did up to {_mostDealt} in a round, {_dealt} in this one";
        }
        if (n < 2)
        {
            return false;
        }
        if (ReloadRules.Back(_room.Tries) is { } win && ReloadRules.Next(win, _now.Plays, seat, out bool turn, out int step, out int of) is { } next)
        {
            string plain = Plain(next.What);
            int at = ranking.FindIndex(r => What(me, r.A) == next.What && Target(r.A) == next.Target);
            at = at >= 0 ? at : ranking.FindIndex(r => What(me, r.A) == next.What && next.Target.Length == 0);
            bool exact = at >= 0 || d.Actions.Exists(a => What(me, a) == next.What && Target(a) == next.Target);
            at = exact ? at : ranking.FindIndex(r => Plain(What(me, r.A)) == plain && (Target(r.A) == next.Target || next.Target.Length == 0)); // that very copy is not in the hand: the same card
            Advisor.Ranked star = null;
            if (at >= 0)
            {
                star = ranking[at];
                ranking.RemoveAt(at);
            }
            else if (d.Actions.FindIndex(a => (exact ? What(me, a) == next.What : Plain(What(me, a)) == plain) && Target(a) == next.Target) is var row and >= 0)
            {
                star = make(d.Actions[row]); // so unlikely that the answer did not carry it
            }
            if (star != null)
            {
                ranking.Insert(0, star);
                (_step, _of, Wait) = (step, of, !turn);
                _followed++;
                more += $" | best win {step}/{of}{(turn ? "" : " wait")}";
                return true;
            }
            if (!turn)
            {
                (_step, _of, Wait) = (step, of, true); // "nothing for you now": the small star on the end of the turn
                int end = ranking.FindIndex(static r => r.A.Verb == Verb.EndTurn);
                if (end > 0)
                {
                    Advisor.Ranked rest = ranking[end];
                    ranking.RemoveAt(end);
                    ranking.Insert(0, rest);
                }
                more += $" | best win {step}/{of} wait, {next.What} is not possible yet";
                return true;
            }
        }
        Dictionary<string, int> times = ReloadRules.Times(_room.Tries, _now.Plays, seat, Round);
        if (times.Count == 0)
        {
            return false;
        }
        List<Advisor.Ranked> open = ranking.Where(static r => r.A.Verb != Verb.DiscardPotion && !PassedPotions.Is(r)).ToList();
        int pick = ReloadRules.Pick(open.Select(r => (What(me, r.A), Math.Log(Math.Max(r.P, 1e-6)))).ToList(), times);
        if (pick <= 0 || pick >= open.Count)
        {
            more += " | reload stays";
            return false;
        }
        more += $" | reload moved from {What(me, open[0].A)},{open[0].P:0.00}";
        ranking.Remove(open[pick]);
        ranking.Insert(0, open[pick]);
        _moved = true;
        _movedStars++;
        return true;
    }

    /// <summary>The same for the cards of a prompt inside a fight: the wanted card changes places with the network's best one.</summary>
    internal static void Select(RunState run, Player me, Decision d, List<(int Row, float P)> top, int step, bool one)
    {
        LedSelect = false;
        if (!On || _middle || _fight == null || me == null || _room.Tries.Count == 0 || top.Count == 0) // not Try: the door is read at the first card, a prompt can come before it
        {
            return;
        }
        int want = -1, best = Enumerable.Range(0, top.Count).MaxBy(i => top[i].P);
        string Of(int i) => top[i].Row >= 0 && top[i].Row < d.Actions.Count ? What(me, d.Actions[top[i].Row]) : "";
        int seat = SeatOf(me.NetId);
        if (ReloadRules.Back(_room.Tries) is { } win && ReloadRules.Next(win, _now.Plays, seat, out _, out _, out _) is { } next)
        {
            if (next.What.StartsWith("SELECT:", StringComparison.Ordinal))
            {
                string[] cards = next.What[7..].Split(',', StringSplitOptions.RemoveEmptyEntries);
                want = Enumerable.Range(0, top.Count).Where(i => step < cards.Length ? Of(i) == "SELECT:" + cards[step] : Of(i) is nameof(Verb.Skip) or nameof(Verb.ConfirmSelection)).DefaultIfEmpty(-1).First();
                want = want >= 0 || step >= cards.Length ? want : Enumerable.Range(0, top.Count).Where(i => Plain(Of(i)) == "SELECT:" + Plain(cards[step])).DefaultIfEmpty(-1).First();
            }
        }
        else if (one && step == 0 && ReloadRules.Times(_room.Tries, _now.Plays, seat, Round) is { Count: > 0 } times)
        {
            List<int> order = Enumerable.Range(0, top.Count).OrderByDescending(i => top[i].P).ToList();
            want = order[ReloadRules.Pick(order.Select(i => (Of(i), Math.Log(Math.Max(top[i].P, 1e-6)))).ToList(), times)];
        }
        LedSelect = want >= 0 && (want != best || ReloadRules.Back(_room.Tries) != null);
        if (want >= 0 && want != best)
        {
            (top[want], top[best]) = ((top[want].Row, top[best].P), (top[best].Row, top[want].P));
            _movedStars++;
        }
    }

    private static void Forgotten(ReloadTry win, string why)
    {
        Log.Info($"[{Entry.Id}] reload: the best win given up ({win.Share / 10}%) is forgotten: {why}.", 1);
    }

    /// <summary>Is somebody sure to die in this round, whatever he still blocks? Who has ended his turn blocks no more: what he loses now, or without
    /// his numbers the enemies' attacks against his block.</summary>
    private static bool Dying() => Team.Seats.Exists(static s => s.Alive && (s.Ended ? (s.Calc != null ? s.Calc.LossNow : s.Incoming - s.Block) >= s.Hp : s.Calc is { LethalUnavoidable: true }));

    private static readonly Dictionary<Type, bool> GoesOnBy = new Dictionary<Type, bool>();

    /// <summary>The death of its owner does not end the fight: it gets up again, or others come out of it (the game's own answer, a power that
    /// overrides ShouldStopCombatFromEnding). The last boss form has lost that power.</summary>
    private static bool GoesOn(PowerModel p)
    {
        Type t = p.GetType();
        if (!GoesOnBy.TryGetValue(t, out bool on))
        {
            GoesOnBy[t] = on = p is ReattachPower or IllusionPower || t.GetMethod("ShouldStopCombatFromEnding", Type.EmptyTypes)?.DeclaringType is { } by && by != typeof(PowerModel) && by != typeof(AbstractModel);
        }
        return on;
    }

    /// <summary>
    /// Can this fight end in this round? A guess, on purpose a generous one: in a team it must be said at the start of the round, because a
    /// friend's hit, poison or an orb can end the fight before this player acts again. ("Less than 15 % left" is no measure: of a boss with 1331
    /// health that is 200, and the fight went on for eight rounds.) Alone only when the star attacks and the hand
    /// is enough: asked again before every play, so nothing is missed, and a try that is given up here really was a win (with "less than 15 % left"
    /// a repeated try went on for three rounds and lost half the health it had). Never with an enemy that gets up again.
    /// </summary>
    private static bool CanEnd(RunState run, Advisor.Ranked star)
    {
        if (_fight is not CombatState cs)
        {
            return false;
        }
        int left = 0;
        foreach (Creature e in cs.Enemies)
        {
            if (e.Powers.Any(GoesOn)) // also one that lies dead for a moment: a boss between two of its stages
            {
                return false;
            }
            if (e.IsAlive)
            {
                left += Math.Max(0, e.CurrentHp + e.Block - e.Powers.Where(static p => p is PoisonPower).Sum(static p => p.Amount));
            }
        }
        if (!cs.Enemies.Any(static e => e.IsAlive))
        {
            return false; // nobody is left and the fight goes on: something is still to come
        }
        if (run.Players.Count > 1 && ReloadRules.InReach(left, _mostDealt, _dealt))
        {
            return true;
        }
        if (run.Players.Count == 1 && !(star.A.Verb == Verb.UsePotion || (star.A.Verb == Verb.PlayCard && star.A.Source.Card is CardModel { Type: MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack })))
        {
            return false; // alone nobody else can end it, and the star is not about to
        }
        int reach = Team.Seats.Where(static s => s.Alive && !s.Ended && s.Calc != null).Sum(static s => s.Calc.Foes.Select(static f => f.Dmg).DefaultIfEmpty(0).Max());
        return reach >= left;
    }

    // ---- the one line ------------------------------------------------------------------------------------------------

    /// <summary>One short line, "" when there is nothing to say: then the line about this round's damage stands there.</summary>
    internal static string Line()
    {
        if (!On || _fight == null || !_door || Advisor.Kind is not (DecisionKind.Combat or DecisionKind.CardSelect))
        {
            return "";
        }
        if (_now.Near)
        {
            return $"[color=#ffb15a]{T("先别补最后一刀：血掉太多了，现在重来更划算")}[/color]";
        }
        if (Following && !(Advisor.Me(_run) is { } own && CombatManager.Instance.IsPlayerReadyToEndTurn(own))) // the own turn is over: no star to follow
        {
            return $"[color=#ffd95a]{(Wait ? T("照最好的那次打：第 {0}/{1} 步，等队友先出", _step, _of) : T("照最好的那次打：第 {0}/{1} 步，按 ★ 来", _step, _of))}[/color]";
        }
        if (Try > 1 && Round <= 1)
        {
            return $"[color=#ffd95a]{(_moved ? T("第 {0} 次打这间：★ 换了一条路", Try) : Strong ? T("第 {0} 次打这间：照 ★ 打，药水别省", Try) : T("第 {0} 次打这间：照 ★ 打", Try))}[/color]";
        }
        return "";
    }
}
