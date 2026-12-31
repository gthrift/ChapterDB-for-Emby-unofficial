using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>Which of ChapterDB's chapters belongs to which chapter of the file, by time.</summary>
    public sealed class Alignment
    {
        public static readonly long Tolerance = TimeSpan.FromSeconds(2).Ticks;

        // A corrected fit has more freedom, so it has to be closer, longer and without a miss.
        private static readonly long CorrectedTolerance = TimeSpan.FromSeconds(0.5).Ticks;
        private static readonly long MaxShift = TimeSpan.FromMinutes(1).Ticks;
        private const int CorrectedMinimum = 5;

        /// <summary>PAL video runs at 25 frames a second instead of 23.976.</summary>
        private const double Pal = 25 * 1001 / 24000.0;

        /// <summary>For each of the file's chapters the index of its counterpart, or -1.</summary>
        public IReadOnlyList<int> Pairs { get; private set; }
        public int Misses => Pairs.Count(p => p < 0);
        /// <summary>What ChapterDB's times were corrected for, or null when they fit as they are.</summary>
        public string Correction { get; private set; }

        /// <returns>Null when the lists do not line up.</returns>
        public static Alignment Find(IReadOnlyList<Entry> own, IReadOnlyList<Entry> fromDb)
        {
            var direct = Pair(own, fromDb.Select(e => (double)e.Ticks).ToList(), Tolerance);
            // With enough others that fit, one chapter in ten without a counterpart casts no doubt on them.
            if (direct.Count(p => p < 0) <= own.Count / 10) return new Alignment { Pairs = direct };

            var later = own.Where(e => e.Ticks > Tolerance).ToList();
            if (later.Count < CorrectedMinimum) return null;
            return new[] { 1, Pal, 1 / Pal }.Select(speed => Corrected(own, fromDb, later, speed)).FirstOrDefault(a => a != null);
        }

        private static Alignment Corrected(IReadOnlyList<Entry> own, IReadOnlyList<Entry> fromDb, List<Entry> later, double speed)
        {
            var anchor = later[later.Count / 2];
            foreach (var candidate in fromDb.Select(e => anchor.Ticks - e.Ticks * speed).Where(s => Math.Abs(s) <= MaxShift).OrderBy(Math.Abs))
            {
                // The start stays at the start, whatever comes before the movie.
                List<double> Times(double shift) => fromDb.Select(e => e.Ticks <= Tolerance ? e.Ticks : e.Ticks * speed + shift).ToList();
                // One chapter alone gives a rough shift; the average of all is what they are held to.
                var rough = Pair(own, Times(candidate), 2 * CorrectedTolerance);
                if (rough.Contains(-1)) continue;
                var average = own.Select((e, i) => (e, Db: fromDb[rough[i]])).Where(p => p.e.Ticks > Tolerance && p.Db.Ticks > Tolerance).Select(p => p.e.Ticks - p.Db.Ticks * speed).DefaultIfEmpty(candidate).Average();
                var pairs = Pair(own, Times(average), CorrectedTolerance);
                if (pairs.Contains(-1)) continue;
                return new Alignment { Pairs = pairs, Correction = Describe(speed, average) };
            }

            return null;
        }

        private static string Describe(double speed, double shift)
        {
            var parts = new List<string>();
            if (speed != 1) parts.Add("a different playback speed (PAL)");
            if (Math.Abs(shift) >= TimeSpan.FromSeconds(speed == 1 ? 0 : 0.5).Ticks) parts.Add("a shift of " + Length((long)Math.Abs(shift)));
            return string.Join(" and ", parts);
        }

        /// <summary>Why <see cref="Find"/> gives nothing.</summary>
        public static string WhyNot(IReadOnlyList<Entry> own, IReadOnlyList<Entry> fromDb)
        {
            var nearest = own.Select(e => fromDb.Min(d => Math.Abs(d.Ticks - e.Ticks))).ToList();
            var far = nearest.Where(n => n > Tolerance).OrderBy(n => n).ToList();
            if (far.Count == 0) return "The chapter times do not line up: some of this file's chapters share one counterpart on ChapterDB.";

            var exact = own.Where((e, i) => e.Ticks > Tolerance && nearest[i] <= TimeSpan.FromSeconds(0.1).Ticks).Count();
            if (exact >= 4 && far.Count * 5 >= own.Count)
            {
                return $"ChapterDB's list is for the same cut but marks different scenes: {exact + 1} of this file's {own.Count} chapters match it exactly, {far.Count} are nowhere near.";
            }

            var range = far.Count == 1 || Length(far[0]) == Length(far[far.Count - 1]) ? Length(far[0]) : Length(far[0]) + " to " + Length(far[far.Count - 1]);
            return $"The chapter times do not line up: {far.Count} of this file's {own.Count} chapters {(far.Count == 1 ? "has" : "have")} no ChapterDB chapter close enough. The nearest is {range} away.";
        }

        private static string Length(long ticks)
        {
            var time = TimeSpan.FromTicks(ticks);
            return time.TotalSeconds < 60
                ? time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " seconds"
                : time.TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture) + " minutes";
        }

        private static List<int> Pair(IReadOnlyList<Entry> own, IReadOnlyList<double> times, long tolerance)
        {
            var used = new HashSet<int>();
            var result = new List<int>();
            foreach (var chapter in own)
            {
                var best = -1;
                for (var i = 0; i < times.Count; i++)
                {
                    var distance = Math.Abs(times[i] - chapter.Ticks);
                    if (distance <= tolerance && !used.Contains(i) && (best < 0 || distance < Math.Abs(times[best] - chapter.Ticks))) best = i;
                }

                if (best >= 0) used.Add(best);
                result.Add(best);
            }

            return result;
        }
    }
}
