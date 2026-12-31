using System.Collections.Generic;
using System.Linq;
using System;

namespace Emby.Plugin.ChapterDB
{
    public enum MatchLevel
    {
        ExactOnly,
        Confident,
        Possible
    }

    public enum SkipMarkerSource
    {
        TheIntroDbOnly,
        TheIntroDbFirst,
        ChapterDbFirst
    }

    /// <summary>The settings, as stored in ChapterDB.json. They are explained on the settings page.</summary>
    public class PluginOptions
    {
        public const string DefaultUrl = "https://chapterdb.net";
        private const int MaxDays = 3650;

        public string ApiKey { get; set; } = "";
        public bool FetchChapters { get; set; } = true;
        public bool DryRun { get; set; }
        public int AppliedDays { get; set; } = 90;
        public int NotFoundDays { get; set; } = 60;
        public MatchLevel MatchLevel { get; set; } = MatchLevel.Confident;
        public bool IncludePending { get; set; } = true;
        public bool UpgradeGenericNames { get; set; } = true;
        /// <summary>Library ids, separated by commas.</summary>
        public string ExcludedLibraries { get; set; } = "";

        public HashSet<string> ExcludedIds() => new HashSet<string>(
            (ExcludedLibraries ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);
        public SkipMarkerSource TvMarkers { get; set; } = SkipMarkerSource.TheIntroDbOnly;
        public SkipMarkerSource MovieMarkers { get; set; } = SkipMarkerSource.TheIntroDbFirst;
        public int GapDays { get; set; } = 14;
        // Contributing to ChapterDB is disabled. Kept for reference; needs their permission first.
        // public bool Contribute { get; set; }
        public string ApiUrl { get; set; } = DefaultUrl;

        /// <summary>The settings an answer depends on. When they change, earlier answers no longer count.</summary>
        public string MatchQuery() => string.Join("|", ApiUrl.Trim().TrimEnd('/'), MatchLevel, IncludePending, UpgradeGenericNames);

        /// <summary>A copy with every value within its limits.</summary>
        /// <exception cref="ArgumentException">The address is not a web address.</exception>
        public PluginOptions Checked()
        {
            var url = string.IsNullOrWhiteSpace(ApiUrl) ? DefaultUrl : ApiUrl.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new ArgumentException("The ChapterDB address must start with https:// or http://");

            return new PluginOptions
            {
                ApiKey = (ApiKey ?? "").Trim(),
                FetchChapters = FetchChapters,
                DryRun = DryRun,
                AppliedDays = Days(AppliedDays, 1),
                NotFoundDays = Days(NotFoundDays, 1),
                MatchLevel = MatchLevel,
                IncludePending = IncludePending,
                UpgradeGenericNames = UpgradeGenericNames,
                ExcludedLibraries = ExcludedLibraries ?? "",
                TvMarkers = TvMarkers,
                MovieMarkers = MovieMarkers,
                GapDays = Days(GapDays, 0),
                // Contribute = Contribute,
                ApiUrl = url
            };
        }

        private static int Days(int value, int least) => Math.Min(MaxDays, Math.Max(least, value));
    }
}
