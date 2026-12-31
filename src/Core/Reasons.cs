using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Emby.Plugin.ChapterDB.Api;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>Says in plain sentences why an item was or was not changed.</summary>
    public static class Reasons
    {
        public const string RealNames = "The chapters already have real names, which are never replaced.";
        public const string GenericKept = "Generic names are kept because 'Replace generic names' is off.";
        public const string NoFile = "Emby lists this item, but there is no file at its path right now.";
        public const string Interrupted = "Emby changed the chapters during the run. The plugin tries again on the next run.";
        public const string Conflict = "ChapterDB says the IDs of this item belong to different titles. Check them in Emby with Identify or Edit metadata.";
        public const string NoMarkers = "ChapterDB has no usable skip markers.";
        private const string NamedUncertain = "Your own chapter names are kept. ChapterDB was only asked for skip markers, and its match is too uncertain for those.";
        private static readonly Regex OneMissInLongList = new Regex(@": 1 of this file's ([2-9]\d|\d{3,}) chapters have no counterpart", RegexOptions.CultureInvariant);
        private const string NotIncluded = "'Accepted matches' in the settings does not include it.";
        private const string Restored = "You restored the original chapters. Run 'Clear not-found list' to allow lookups again.";

        public static string Held(string why) => "A lookup is due, but the last run could not ask ChapterDB: " + why.TrimEnd('.') + ".";

        /// <summary>Everything worth telling about an item, or an empty string.</summary>
        public static string For(ItemState i, bool fetching, bool due)
        {
            if (i.Skipped != null) return i.Note ?? "";
            if (i.Result == Results.Restored) return Restored;
            if (!fetching && i.Result == null) return "'Get chapters from ChapterDB' is off.";

            var parts = new List<string>();
            if (i.NoLookupNeeded) parts.Add(i.Note ?? RealNames);
            else
            {
                if (i.Result != null) parts.Add(i.Detail ?? Fallback(i.Result));
                if (due && fetching && i.Note != null) parts.Add(i.Note);
            }

            // "Not found" already says it all.
            if (i.Result != Results.NotFound || i.NoLookupNeeded || i.MarkerNote != NoMarkers) parts.Add(i.MarkerNote);
            return string.Join(" ", parts.Where(p => !string.IsNullOrEmpty(p)));
        }

        /// <summary>
        /// Whether a file with generic names was refused under older rules that current ones may accept: before 0.1.6 chapter
        /// times were not compared, and before 0.1.7 a single miss in a long list was too much. Worth asking for once more;
        /// neither reason is given in these cases any longer, so it does not repeat.
        /// </summary>
        public static bool RefusedByOldRules(ItemState i) => i.Result == Results.Unusable && i.Detail != null &&
            (i.Detail.EndsWith(NotIncluded, StringComparison.Ordinal) || OneMissInLongList.IsMatch(i.Detail));

        /// <summary>For files with real names: replaces the misleading reason from before 0.1.7, without a lookup.</summary>
        public static void CorrectNamed(ItemState i)
        {
            if (i.Result == Results.Unusable && i.Detail != null && i.Detail.Contains("'possible' match") && i.Detail.EndsWith(NotIncluded, StringComparison.Ordinal)) i.Detail = NamedUncertain;
        }

        /// <summary>For records from before reasons were kept.</summary>
        private static string Fallback(string result)
        {
            switch (result)
            {
                case Results.NotFound: return "ChapterDB had no chapters for this file or title.";
                case Results.Conflict: return Conflict;
                case Results.Unusable: return "The reason is recorded at the next lookup.";
                default: return null;
            }
        }

        /// <param name="hasIds">Whether the item could also be found by title.</param>
        public static string NotFound(bool hasIds, bool severalEpisodes, PluginOptions options)
        {
            string text;
            if (severalEpisodes) text = "ChapterDB does not know this exact file. It cannot be found by title, because it holds several episodes or has no episode number.";
            else if (!hasIds) text = "ChapterDB does not know this exact file. It cannot be found by title, because Emby has no TMDB, TVDB, IMDb or AniList ID for it.";
            else if (options.MatchLevel == MatchLevel.ExactOnly) text = "ChapterDB does not know this exact file. Other releases were not considered, because 'Accepted matches' is set to exact only.";
            else text = "ChapterDB has no chapters for this file, nor for a release of this title with a similar length.";
            return options.IncludePending ? text : text + " Chapters that are not verified yet were not considered.";
        }

        /// <param name="chapters">What was applied, or null.</param>
        public static string Answer(MatchResponse match, MatchTrust trust, bool accepted, ChapterKind kind, IReadOnlyList<Entry> original, IReadOnlyList<Entry> chapters, int segments, long runtimeTicks)
        {
            var problem = Matching.WhyNoChapters(match, runtimeTicks) ??
                ChapterRules.WhyNot(kind, original, Matching.Chapters(match, runtimeTicks), trust <= MatchTrust.Confirmed);
            if (!accepted)
            {
                if (kind == ChapterKind.Named && trust >= MatchTrust.Possible) return NamedUncertain;
                var text = $"ChapterDB only has {Name(trust)} match" +
                    (match.Match == "pal" ? ", a release that runs at a different speed (PAL)" : trust == MatchTrust.Possible ? ", another release with a similar length" : "") + ". ";
                if (trust == MatchTrust.None) return text + "The plugin never uses those.";
                if (kind == ChapterKind.Named) return text + NotIncluded;
                if (problem == null)
                {
                    return text + "'Accepted matches' does not include it, and this file has " +
                        (kind == ChapterKind.Generic ? "too few chapters" : "no chapters of its own") + " to confirm it with.";
                }

                return text + ("'Accepted matches' does not include it, and including it would not help: " + problem);
            }

            if (chapters != null)
            {
                var misses = SameTimes(kind, original, chapters) ? ChapterRules.Misses(original, Matching.Chapters(match, runtimeTicks)) : 0;
                var kept = misses == 0 ? "" : " One chapter without a counterpart on ChapterDB keeps its name.";
                if (trust == MatchTrust.Possible && ChapterRules.ProvesSameCut(kind, original, Matching.Chapters(match, runtimeTicks)))
                {
                    return $"Names from ChapterDB were added at the file's own chapter times ({Name(trust)} match, confirmed because {(misses == 0 ? "all" : original.Count - misses + " of")} {original.Count} chapter times line up).{kept}";
                }

                return SameTimes(kind, original, chapters)
                    ? $"Names from ChapterDB were added at the file's own chapter times ({Name(trust)} match).{kept}"
                    : $"{chapters.Count} chapters from ChapterDB are used ({Name(trust)} match).";
            }

            if (kind != ChapterKind.Named) return problem;
            return "Your own chapter names are kept" + (segments > 0 ? "; ChapterDB is only used for skip markers." : ".");
        }

        /// <summary>What happened to the intro and credits markers. Null when ChapterDB is not used for them.</summary>
        /// <param name="all">The item's chapter list after this run.</param>
        /// <param name="from">The date from which gaps may be filled.</param>
        public static string Markers(IReadOnlyList<Entry> all, IReadOnlyList<Entry> owned, IReadOnlyList<Segment> segments, SkipMarkerSource source, bool waited, bool lookedUp, bool held, string from)
        {
            if (source == SkipMarkerSource.TheIntroDbOnly) return null;
            const string NoneUsable = "not available from ChapterDB";
            var parts = new[] { "intro", "credits" }.Select<string, (string Kind, string Fate)>(kind =>
            {
                var existing = all.Where(e => MarkerRules.IsKind(e, kind)).ToList();
                if (existing.Any(e => owned.Any(o => o.Same(e)))) return (kind, "from ChapterDB");
                if (existing.Count > 0) return (kind, existing.All(ChapterRules.IsTheIntroDb) ? "kept from TheIntroDB" : "already there and kept");
                if (held) return (kind, "removed by you");
                var offered = segments.Any(s => s.Kind == kind);
                if (source == SkipMarkerSource.TheIntroDbFirst && !waited && (offered || !lookedUp)) return (kind, "left to TheIntroDB until " + from);
                return (kind, lookedUp && !offered ? NoneUsable : null);
            }).Where(p => p.Fate != null).GroupBy(p => p.Fate, p => p.Kind).Select(g => string.Join(" and ", g) + " " + g.Key).ToList();
            if (parts.Count == 1 && parts[0] == "intro and credits " + NoneUsable) return NoMarkers;
            return parts.Count == 0 ? null : "Skip markers: " + string.Join(", ", parts) + ".";
        }

        private static bool SameTimes(ChapterKind kind, IReadOnlyList<Entry> original, IReadOnlyList<Entry> chapters) =>
            kind == ChapterKind.Generic && original.Select(e => e.Ticks).SequenceEqual(chapters.Select(e => e.Ticks));

        private static string Name(MatchTrust trust)
        {
            switch (trust)
            {
                case MatchTrust.Exact: return "an exact";
                case MatchTrust.Confirmed: return "a confirmed";
                case MatchTrust.Confident: return "a high-confidence";
                case MatchTrust.Possible: return "a 'possible'";
                default: return "an unrated";
            }
        }
    }
}
