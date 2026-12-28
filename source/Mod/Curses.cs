using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using SpireHost.Driver;
using static SpireCoach.Texts;

namespace SpireCoach;

/// <summary>
/// The curse an option of an event, a relic of a chest or of the shop brings with it, in words. Source: the card tooltips the game itself puts on
/// the option or the relic. Checked for this version of the game: all 16 events and 6 relics that name a curse in a tooltip give exactly that one, and
/// everything that gives a named curse has the tooltip. Two relics and one event option give random curses without a tooltip: listed here.
/// </summary>
internal static class Curses
{
    /// <summary>Where more than one is given: the event's own variable that holds the number.</summary>
    private static readonly string[] EventCounts = { "BatheCurses", "BeatUpCurseCount", "DrinkGuiltyCount" };

    internal static string Of(LegalAction a)
    {
        try
        {
            RelicModel relic = a.Source.Kind switch
            {
                RefKind.EventOption => a.Source.EventOption?.Relic,
                RefKind.TreasureRelic => a.Source.Relic,
                RefKind.ShopEntry => (a.Source.ShopEntry as MegaCrit.Sts2.Core.Entities.Merchant.MerchantRelicEntry)?.Model,
                _ => null,
            };
            var option = a.Source.Kind == RefKind.EventOption ? a.Source.EventOption : null;
            return relic == null && option == null ? "" : Of(option, relic);
        }
        catch (Exception e)
        {
            if (!_told)
            {
                _told = true;
                MegaCrit.Sts2.Core.Logging.Log.Warn($"[{Entry.Id}] curses of an option could not be read: {e.Message}", 1);
            }
            return "";
        }
    }

    private static string Of(MegaCrit.Sts2.Core.Events.EventOption option, RelicModel relic)
    {
        int random = option?.TextKey == "MUSEUM_OF_TORTURE.pages.DISPLAY.options.TAKE" ? 1
            : relic?.Id.Entry is "NEOWS_BONES" or "DISTINGUISHED_CAPE" ? Number(relic.DynamicVars, "Curses") : 0;
        var named = (option?.HoverTips ?? Enumerable.Empty<IHoverTip>()).Concat(relic?.HoverTips ?? Enumerable.Empty<IHoverTip>()).OfType<CardHoverTip>()
            .Select(static t => t.Card).Where(static c => c is { Type: CardType.Curse }).GroupBy(static c => c.Id.Entry).Select(static g => g.First()).ToList();
        int each = option != null && named.Count == 1 && Event() is { } ev ? EventCounts.Max(k => Number(ev.DynamicVars, k)) : 1;
        var parts = named.Select(c => Advisor.Esc(c.Title) + (each > 1 ? " ×" + each : "") + (c.Keywords.Contains(CardKeyword.Eternal) ? T("（不能删）") : "")).ToList();
        if (random > 0)
        {
            parts.Add(T("随机 {0} 张", random));
        }
        return parts.Count == 0 ? "" : T("得到诅咒：") + string.Join(T("、"), parts);
    }

    private static bool _told;

    private static EventModel Event()
    {
        var rm = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
        var me = Advisor.Me(rm?.State);
        return me == null ? null : rm.EventSynchronizer?.GetEventForPlayer(me);
    }

    private static int Number(DynamicVarSet vars, string key) => vars != null && vars.TryGetValue(key, out DynamicVar v) ? v.IntValue : 1;
}
