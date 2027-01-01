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
        /// <summary>Lookups that use units. Small libraries need no spreading.</summary>
        private const int MinPerDay = 10;
        /// <summary>Finding nothing is free 2,000 times a day. Some are left for new files.</summary>
        private const int MinFreePerDay = 1500;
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
                .ToLookup(i => Cooldown.Answered(i.Result));
            var today = state.RepeatDay == nowUtc.Date;
            Spread(plan, waiting[true], options.AppliedDays, MinPerDay, today ? state.Repeats : 0, nowUtc);
            Spread(plan, waiting[false], options.NotFoundDays, MinFreePerDay, today ? state.FreeRepeats : 0, nowUtc);
            return plan;
        }

        private static void Spread(Dictionary<ItemState, DateTime> plan, IEnumerable<ItemState> items, int days, int minPerDay, int usedToday, DateTime nowUtc)
        {
            var waiting = items.Select(i => (Item: i, Due: i.CheckedUtc.Value.AddDays(days))).OrderBy(w => w.Due).ToList();
            // Enough to get through all of them once per waiting period.
            var perDay = Math.Max(minPerDay, (int)Math.Ceiling((double)waiting.Count / days));
            var day = nowUtc.Date;
            var room = perDay - usedToday;
            foreach (var (item, due) in waiting)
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
        }

        /// <summary>Counts a repeated lookup towards its day.</summary>
        /// <param name="answered">Whether ChapterDB had chapters the time before, which decided its place in the plan.</param>
        public static void Count(StateFile state, bool answered, DateTime nowUtc)
        {
            if (state.RepeatDay != nowUtc.Date) state.Repeats = state.FreeRepeats = 0;
            state.RepeatDay = nowUtc.Date;
            if (answered) state.Repeats++;
            else state.FreeRepeats++;
        }
    }
}
