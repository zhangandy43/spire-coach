namespace SpireCoach;

/// <summary>
/// When a star on a potion counts as passed over (used by <see cref="PassedPotions"/>): the player did something else although the star was on it for two seconds of this turn, in one piece or
/// in several, or for a moment (<see cref="Glance"/>) in two different turns. A single moment is not enough: nobody has decided against a star he has hardly seen.
/// </summary>
internal sealed class PotionLooks
{
    /// <summary>A star that has just appeared cannot have been passed over: the player's hand was already moving. Milliseconds, as below.</summary>
    internal const long Glance = 400;
    internal const long Look = 2000;

    internal readonly HashSet<string> Passed = new HashSet<string>();
    private readonly Dictionary<string, (int Turn, long Ms)> _seen = new Dictionary<string, (int, long)>(); // the time in the newest turn it was seen in
    private readonly Dictionary<string, int> _left = new Dictionary<string, int>();                          // the newest turn in which the player did something else
    private string _on;                            // the star of the last frame was on this kind; null: on none
    private long _at;                              // the time of that frame

    /// <summary>Another fight, or none: nothing of the one before counts, nor does its last star (a fight can end or be left while the star is on a potion).</summary>
    internal void Clear()
    {
        Passed.Clear();
        _seen.Clear();
        _left.Clear();
        _on = null;
    }

    /// <summary>Once per frame: the kind the star is on (null: on something else, or there is no star). <paramref name="now"/>: milliseconds.</summary>
    internal void Frame(string kind, int turn, long now)
    {
        if (kind == _on)
        {
            Seen(kind, turn, now - _at);
        }
        (_on, _at) = (kind, now);
    }

    /// <summary>The player begins to do something. Returns the kind the star was on; the star of the next question counts from its own appearance.</summary>
    internal string Acts(int turn, long now)
    {
        string on = _on;
        Seen(on, turn, now - _at); // since the last frame
        _on = null;
        return on;
    }

    /// <summary>The star was on this kind for so long.</summary>
    private void Seen(string kind, int turn, long ms)
    {
        if (kind != null)
        {
            _seen[kind] = (turn, ms + (_seen.TryGetValue(kind, out var s) && s.Turn == turn ? s.Ms : 0));
        }
    }

    /// <summary>The player has done something else while the star was on this kind. True: from now on it counts as passed over in this fight.</summary>
    internal bool Left(string kind, int turn)
    {
        long ms = _seen.TryGetValue(kind, out var s) && s.Turn == turn ? s.Ms : 0;
        if (ms < Glance)
        {
            return false;
        }
        bool before = Passed.Contains(kind) || (_left.TryGetValue(kind, out int last) && last != turn); // passed over already (also before a reload): it had come back
        _left[kind] = turn;
        if (ms < Look && !before)
        {
            return false;
        }
        return Passed.Add(kind);
    }
}
