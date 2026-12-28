using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using SpireHost.Driver;
using SpireHost.Driver.Combat;

namespace SpireCoach;

/// <summary>
/// What the player has refused in this run. When the advisor recommended one card for an upgrade (removal, transformation,
/// enchantment) and the player took another one, the same card is not starred again for that kind of choice: the star goes to
/// the best card the player has not refused yet, the refused one keeps its percentage. Only single picks from the deck: in a
/// fight the state is another one every time. A selection closed without a choice is no refusal. Card rewards are left out:
/// there the pick decides the run (22 % of them swapped: 83 % won -> 58 %), so the star stays on the model's choice. Kept in
/// <see cref="RunMemory"/>, so a run that is continued another day still knows them.
/// </summary>
internal static class Refused
{
    /// <summary>Of the current run, also from before a reload or a restart of the game.</summary>
    private static Dictionary<(string Kind, string Card), int> _floors = new Dictionary<(string, string), int>();
    private static SelectionPrompt _open;
    private static string _advised;
    private static HashSet<string> _equal = new HashSet<string>();
    private static int _floor;

    private static bool Covered(SelectionPrompt p) => p != null && p.ExpectMax == 1
        && p.Kind is CardSelectKind.DeckUpgrade or CardSelectKind.DeckRemoval or CardSelectKind.DeckTransform or CardSelectKind.DeckEnchant;

    /// <summary>A question about this prompt was answered: what applies to it now.</summary>
    internal static bool Applies(RunState run, SelectionPrompt p)
    {
        if (run == null || !Covered(p))
        {
            return false;
        }
        _floors = RunMemory.Of(Advisor.RunId(run)).Refused;
        // The run was loaded again and stands on the same floor or an earlier one: that choice has not been made.
        foreach (var k in _floors.Where(f => f.Value >= run.TotalFloor).Select(f => f.Key).ToList())
        {
            _floors.Remove(k);
        }
        return true;
    }

    internal static bool Is(SelectionPrompt p, CardModel c) => c != null && _floors.ContainsKey((p.Kind.ToString(), c.Id.ToString()));

    /// <summary>The starred card of a prompt that is open now; <paramref name="equal"/>: cards shown as just as good, taking one refuses nothing.</summary>
    internal static void Advised(RunState run, SelectionPrompt p, CardModel c, IEnumerable<string> equal)
    {
        _equal = new HashSet<string>(equal);
        _open = p;
        _advised = c.Id.ToString();
        _floor = run.TotalFloor;
    }

    /// <summary>Once per frame: has the prompt been answered, and with what?</summary>
    internal static void Tick()
    {
        if (_open?.Task is not { IsCompleted: true } task)
        {
            return;
        }
        SelectionPrompt p = _open;
        _open = null;
        if (!task.IsCompletedSuccessfully)
        {
            return;
        }
        List<string> taken = Taken(task);
        bool changed = false;
        foreach (string id in taken)
        {
            changed |= _floors.Remove((p.Kind.ToString(), id)); // taken after all
        }
        if (taken.Count > 0 && !taken.Contains(_advised) && !taken.Any(_equal.Contains))
        {
            _floors[(p.Kind.ToString(), _advised)] = _floor;
            changed = true;
            MegaCrit.Sts2.Core.Logging.Log.Info($"[{Entry.Id}] refused: {p.Kind} {_advised}, taken {string.Join(",", taken)} (floor {_floor}).", 1);
        }
        if (changed)
        {
            RunMemory.Save();
        }
    }

    /// <summary>The cards an answered selection prompt gave back.</summary>
    internal static List<string> Taken(Task task) => task switch
    {
        Task<CardModel> { Result: { } one } => new List<string> { one.Id.ToString() },
        Task<IEnumerable<CardModel>> { Result: { } many } => many.Where(static c => c != null).Select(static c => c.Id.ToString()).ToList(),
        _ => new List<string>(),
    };
}
