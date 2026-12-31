using System;
using System.Collections.Generic;
using System.Linq;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>
    /// Spreads repeated lookups. A first run asks for a whole library at once, which would then come due at once
    /// again and use up a month's allowance in a day. Nothing else is held back: new or replaced files, changed
    /// match settings and cleared items are looked up at the next run.
    /// </summary>
    public static class Planner
    {
        /// <summary>Small libraries need no spreading.</summary>
        private const int MinPerDay = 10;
        private const int Forever = 100000;

        /// <returns>When each waiting item is looked up again. Items that are not waiting are left out.</returns>
        public static Dictionary<ItemState, DateTime> Plan(StateFile state, PluginOptions options, DateTime nowUtc)
        {
            var query = options.MatchQuery();
            var plan = new Dictionary<ItemState, DateTime>();
            if (state.Items.Count == 0) return plan;

            // Files that have left the library keep their record for a while, but must not take up places.
            var lastSeen = state.Items.Values.Max(i => i.LastSeenUtc);
            var waiting = state.Items.Values
                .Where(i => i.Skipped == null && !i.NoLookupNeeded && lastSeen - i.LastSeenUtc <= TimeSpan.FromDays(2) && !Cooldown.IsDue(i, query, Forever, Forever, nowUtc) && i.Result != Results.Restored)
                .Select(i => (Item: i, Days: i.Result == Results.Applied ? options.AppliedDays : options.NotFoundDays))
                .Select(w => (w.Item, w.Days, Due: w.Item.CheckedUtc.Value.AddDays(w.Days)))
                .OrderBy(w => w.Due)
                .ToList();

            // Enough to get through all of them once per waiting period.
            var perDay = Math.Max(MinPerDay, (int)Math.Ceiling(waiting.Sum(w => 1.0 / w.Days)));
            var day = nowUtc.Date;
            var room = perDay - (state.RepeatDay == day ? state.Repeats : 0);
            foreach (var (item, _, due) in waiting)
            {
                if (due.Date > day)
                {
                    day = due.Date;
                    room = perDay;
                }

                if (room <= 0)
                {
                    day = day.AddDays(1);
                    room = perDay;
                }

                plan[item] = due > day ? due : day;
                room--;
            }

            return plan;
        }

        /// <summary>Counts a repeated lookup towards its day.</summary>
        public static void Count(StateFile state, DateTime nowUtc)
        {
            if (state.RepeatDay != nowUtc.Date) state.Repeats = 0;
            state.RepeatDay = nowUtc.Date;
            state.Repeats++;
        }
    }
}
