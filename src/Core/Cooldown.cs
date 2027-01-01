using System;

namespace Emby.Plugin.ChapterDB.Core
{
    public static class Results
    {
        public const string Applied = "applied";
        public const string NotFound = "not found";
        public const string Unusable = "found but not usable";
        public const string Conflict = "conflicting IDs";
        public const string Restored = "restored by you";
    }

    public static class Cooldown
    {
        /// <summary>Whether ChapterDB had chapters, which is what a lookup costs a unit for. Finding nothing is free.</summary>
        public static bool Answered(string result) => result == Results.Applied || result == Results.Unusable;

        public static int Days(string result, int answeredDays, int notFoundDays) => Answered(result) ? answeredDays : notFoundDays;

        /// <summary>
        /// Whether an item should be looked up. Unusable answers from versions that did not record a reason
        /// are asked for once more, so the reason is known without waiting.
        /// </summary>
        public static bool IsDue(ItemState i, string query, int appliedDays, int notFoundDays, DateTime nowUtc) =>
            (i.Result == Results.Unusable && i.Detail == null) ||
            IsDue(i.Result, i.CheckedUtc, i.Query, query, appliedDays, notFoundDays, nowUtc);

        /// <summary>
        /// Whether ChapterDB should be asked. Waiting is measured from the last answer with the current
        /// settings, so shortening a period takes effect immediately.
        /// </summary>
        public static bool IsDue(string result, DateTime? checkedUtc, string lastQuery, string query, int appliedDays, int notFoundDays, DateTime nowUtc)
        {
            if (result == Results.Restored) return false;
            if (string.IsNullOrEmpty(result) || checkedUtc == null || lastQuery != query) return true;
            var elapsed = nowUtc - checkedUtc.Value;
            // A clock that was wrong once must not block an item for years.
            if (elapsed < TimeSpan.FromHours(-1)) return true;
            return elapsed >= TimeSpan.FromDays(Days(result, appliedDays, notFoundDays));
        }
    }
}
