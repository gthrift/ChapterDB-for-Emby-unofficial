using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Emby.Plugin.ChapterDB.Core
{
    public class ItemRow
    {
        public string Type { get; set; }
        public string Title { get; set; }
        public string Status { get; set; }
        /// <summary>Why the item has this status.</summary>
        public string Details { get; set; }
        public string LastChecked { get; set; }
        public string NextCheck { get; set; }
    }

    public class StatusCount
    {
        public string Status { get; set; }
        public int Count { get; set; }
    }

    public class ItemPage
    {
        /// <summary>Everything scanned, whatever the filters.</summary>
        public int Scanned { get; set; }
        /// <summary>What the filters leave.</summary>
        public int Matching { get; set; }
        /// <summary>Where this page starts. Differs from what was asked when the list got shorter.</summary>
        public int StartIndex { get; set; }
        public List<StatusCount> Statuses { get; set; }
        public List<ItemRow> Items { get; set; }
    }

    /// <summary>Builds one page of the list of scanned items.</summary>
    public static class ItemList
    {
        public const int MaxPage = 500;

        /// <summary>Everything except items in skipped libraries.</summary>
        public static IEnumerable<ItemState> Listed(StateFile state, PluginOptions options)
        {
            var excluded = options.ExcludedIds();
            return state.Items.Values.Where(i => i.Skipped != Skips.Library && i.Libraries?.Any(excluded.Contains) != true);
        }

        public static List<ItemRow> Rows(StateFile state, PluginOptions options, DateTime nowUtc, TimeZoneInfo zone)
        {
            var query = options.MatchQuery();
            var plan = Planner.Plan(state, options, nowUtc);
            DateTime? Planned(ItemState i) => plan.TryGetValue(i, out var date) ? date : (DateTime?)null;
            var rows = Listed(state, options).Select(i => (Item: i, Row: new ItemRow
            {
                Type = StatusText.Type(i),
                Title = i.Name ?? "",
                Status = StatusText.Status(i),
                Details = Reasons.For(i, options.FetchChapters, !(Planned(i) > nowUtc) && Cooldown.IsDue(i, query, options.AppliedDays, options.NotFoundDays, nowUtc)),
                LastChecked = i.CheckedUtc == null ? "Never" : StatusText.Date(i.CheckedUtc, zone),
                NextCheck = StatusText.Next(i, options.FetchChapters, query, options.AppliedDays, options.NotFoundDays, nowUtc, zone, Planned(i))
            })).ToList();

            // Several versions of one movie can only be told apart by file name.
            foreach (var version in rows.GroupBy(r => (r.Row.Type, r.Row.Title)).Where(g => g.Count() > 1).SelectMany(g => g).ToList())
            {
                if (!string.IsNullOrEmpty(version.Item.Path)) version.Row.Title = Path.GetFileName(version.Item.Path);
            }

            return rows.Select(r => r.Row).ToList();
        }

        public static ItemPage Page(List<ItemRow> rows, string type, string status, string search, string sortBy, bool descending, int start, int limit)
        {
            var found = rows.Where(r =>
                (string.IsNullOrEmpty(type) || r.Type == type) &&
                (string.IsNullOrEmpty(status) || r.Status == status) &&
                (string.IsNullOrWhiteSpace(search) || Contains(r.Title, search) || Contains(r.Details, search))).ToList();

            var key = Key(sortBy);
            var byTitle = StringComparer.CurrentCultureIgnoreCase;
            var sorted = (descending ? found.OrderByDescending(key, byTitle) : found.OrderBy(key, byTitle)).ThenBy(r => r.Title, byTitle);

            limit = Math.Min(MaxPage, Math.Max(1, limit));
            start = Math.Max(0, start);
            if (start >= found.Count) start = found.Count == 0 ? 0 : (found.Count - 1) / limit * limit;
            return new ItemPage
            {
                Scanned = rows.Count,
                Matching = found.Count,
                StartIndex = start,
                Statuses = rows.GroupBy(r => r.Status).Select(g => new StatusCount { Status = g.Key, Count = g.Count() }).OrderByDescending(s => s.Count).ToList(),
                Items = sorted.Skip(start).Take(limit).ToList()
            };
        }

        private static bool Contains(string text, string search) => text.IndexOf(search.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;

        private static Func<ItemRow, string> Key(string sortBy)
        {
            switch (sortBy)
            {
                case "Type": return r => r.Type;
                case "Status": return r => r.Status;
                case "LastChecked": return r => r.LastChecked;
                case "NextCheck": return r => r.NextCheck;
                default: return r => r.Title;
            }
        }
    }
}
