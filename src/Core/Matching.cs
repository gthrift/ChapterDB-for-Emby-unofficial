using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Plugin.ChapterDB.Api;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>From most to least reliable.</summary>
    public enum MatchTrust { Exact, Confirmed, Confident, Possible, None }

    public static class Matching
    {
        public static MatchTrust Trust(MatchResponse match)
        {
            if (match == null) return MatchTrust.None;
            switch (match.Confidence)
            {
                case "exact": return MatchTrust.Exact;
                case "confirmed_compatible": return MatchTrust.Confirmed;
                case "high_confidence": return MatchTrust.Confident;
                case "possible": return MatchTrust.Possible;
            }

            // Older answers carry no confidence.
            if (match.Match == "exact" && match.TargetCompatibility == "exact") return MatchTrust.Exact;
            if (match.TargetCompatibility == "confirmed") return MatchTrust.Confirmed;
            return match.TargetCompatibility == "candidate" ? MatchTrust.Possible : MatchTrust.None;
        }

        public static bool IsAccepted(MatchTrust trust, MatchLevel level)
        {
            switch (level)
            {
                case MatchLevel.ExactOnly: return trust == MatchTrust.Exact;
                case MatchLevel.Possible: return trust <= MatchTrust.Possible;
                default: return trust <= MatchTrust.Confident;
            }
        }

        /// <summary>
        /// As above, but by default a possible match also counts when the file's own chapter times confirm it.
        /// </summary>
        public static bool IsAccepted(MatchResponse match, MatchLevel level, ChapterKind kind, IReadOnlyList<Entry> original, long runtimeTicks)
        {
            var trust = Trust(match);
            return IsAccepted(trust, level) ||
                (level == MatchLevel.Confident && trust == MatchTrust.Possible && ChapterRules.ProvesSameCut(kind, original, Chapters(match, runtimeTicks)));
        }

        /// <summary>Ordinary chapters in file order, or null when the times make no sense for this file.</summary>
        public static List<Entry> Chapters(MatchResponse match, long runtimeTicks)
        {
            var result = new List<Entry>();
            foreach (var chapter in (match.Chapters ?? new List<ChapterDto>()).Where(c => c?.Kind == "chapter"))
            {
                if (!InRange(chapter.StartMs, runtimeTicks)) return null;
                var ticks = chapter.StartMs.Value * TimeSpan.TicksPerMillisecond;
                if (result.Count > 0 && ticks <= result[result.Count - 1].Ticks) return null;
                result.Add(new Entry(ticks, chapter.Name));
            }

            return result.Count < 2 ? null : result;
        }

        /// <summary>Why <see cref="Chapters"/> gives nothing, or null when it gives chapters.</summary>
        public static string WhyNoChapters(MatchResponse match, long runtimeTicks)
        {
            var chapters = (match.Chapters ?? new List<ChapterDto>()).Where(c => c?.Kind == "chapter").ToList();
            if (chapters.Count == 0) return "ChapterDB's entry holds no chapters.";
            if (chapters.Count == 1) return "ChapterDB's entry holds only one chapter.";
            if (!chapters.All(c => InRange(c.StartMs, runtimeTicks))) return "ChapterDB's chapters run past the end of this file.";
            return Chapters(match, runtimeTicks) == null ? "ChapterDB's chapter times are out of order." : null;
        }

        /// <summary>
        /// Intro and credits ranges. ChapterDB asks clients to act automatically only on verified data,
        /// and a wrong skip is worse than a missing one, so weaker matches give none.
        /// </summary>
        public static List<Segment> Segments(MatchResponse match, long runtimeTicks, MatchTrust trust)
        {
            if (trust > MatchTrust.Confident || match.ChapterSet?.Status != "verified") return new List<Segment>();
            return (match.Chapters ?? new List<ChapterDto>())
                .Where(c => (c?.Kind == "intro" || c?.Kind == "credits") && c.EndMs > c.StartMs && InRange(c.StartMs, runtimeTicks))
                .Select(c => new Segment
                {
                    Kind = c.Kind,
                    StartTicks = c.StartMs.Value * TimeSpan.TicksPerMillisecond,
                    EndTicks = (long)Math.Min(c.EndMs.Value * (double)TimeSpan.TicksPerMillisecond, runtimeTicks)
                }).ToList();
        }

        private static bool InRange(long? ms, long runtimeTicks) => ms >= 0 && ms < runtimeTicks / TimeSpan.TicksPerMillisecond;
    }
}
