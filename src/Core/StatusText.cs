using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>Why an item was not processed. Null on an item means it was.</summary>
    public static class Skips
    {
        /// <summary>Not listed.</summary>
        public const string Library = "Library skipped";
        public const string NoFile = "File not available";
        public const string Unsupported = "Not supported";
        public const string Error = "Error, see the server log";
    }

    /// <summary>Turns an item's record into what the status tab shows.</summary>
    public static class StatusText
    {
        private static readonly Regex EpisodeName = new Regex(@" S\d*E\d*$", RegexOptions.CultureInvariant);

        public static string Type(ItemState i) => i.Type ?? (i.Name != null && EpisodeName.IsMatch(i.Name) ? "TV" : "Movie");

        public static string Status(ItemState i)
        {
            if (i.Skipped != null) return i.Skipped;
            // An earlier answer no longer matters once the item has everything.
            if (i.NoLookupNeeded && i.Result != Results.Applied && i.Result != Results.Restored) return "Already has chapters";
            switch (i.Result)
            {
                case Results.Applied: return i.HadChapterDb ? "Chapters applied" : "Own names kept, skip markers found";
                case Results.NotFound: return "Not found";
                case Results.Unusable: return "Found, but not a usable match";
                case Results.Conflict: return "Conflicting title IDs";
                case Results.Restored: return "Originals restored";
            }

            return "Not looked up yet";
        }

        /// <summary>A date, or a few words when there is none.</summary>
        /// <param name="planned">From <see cref="Planner"/>, if the item is waiting.</param>
        public static string Next(ItemState i, bool fetching, string query, int appliedDays, int notFoundDays, DateTime nowUtc, TimeZoneInfo zone, DateTime? planned = null)
        {
            if (!fetching) return "Turned off";
            if (i.Skipped != null && i.Skipped != Skips.Error) return "Not planned";
            if (i.Result == Results.Restored) return "After clearing the not-found list";
            if (i.NoLookupNeeded) return i.MarkersFromUtc > nowUtc ? Date(i.MarkersFromUtc, zone) : "Not needed";
            if (planned > nowUtc) return Date(planned, zone);
            if (Cooldown.IsDue(i, query, appliedDays, notFoundDays, nowUtc)) return "Next run";
            return Date(i.CheckedUtc.Value.AddDays(i.Result == Results.Applied ? appliedDays : notFoundDays), zone);
        }

        /// <summary>Year first, so sorting the column as text sorts by time.</summary>
        public static string Date(DateTime? utc, TimeZoneInfo zone) => utc == null
            ? ""
            : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }
}
