using System;
using System.Collections.Generic;
using System.Linq;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>A skip range as ChapterDB returned it.</summary>
    public sealed class Segment
    {
        public string Kind { get; set; }
        public long StartTicks { get; set; }
        public long EndTicks { get; set; }
    }

    public sealed class MarkerPlan
    {
        public List<Entry> Add { get; } = new List<Entry>();
        public List<Entry> Remove { get; } = new List<Entry>();
        public bool HasChanges => Add.Count + Remove.Count > 0;
    }

    /// <summary>
    /// Decides intro and credits markers. The two groups are decided separately, and a group always
    /// comes from one source: an intro never gets its start from one database and its end from another.
    /// </summary>
    public static class MarkerRules
    {
        private static readonly int[] IntroTypes = { Marker.IntroStart, Marker.IntroEnd };
        private static readonly int[] CreditsTypes = { Marker.CreditsStart, Marker.CreditsEnd };

        /// <param name="all">The item's full chapter list.</param>
        /// <param name="owned">Markers this plugin added earlier.</param>
        /// <param name="segments">Trusted ChapterDB ranges, or empty.</param>
        /// <param name="source">The configured preference.</param>
        /// <param name="waited">Whether the waiting period for filling gaps has passed.</param>
        /// <param name="exactFile">Whether ChapterDB knew this exact file.</param>
        public static MarkerPlan Plan(IReadOnlyList<Entry> all, IReadOnlyList<Entry> owned, IReadOnlyList<Segment> segments, SkipMarkerSource source, bool waited, bool exactFile)
        {
            var plan = new MarkerPlan();
            var intro = First(segments, "intro");
            var credits = First(segments, "credits");
            PlanGroup(plan, all, owned, IntroTypes, source, waited, exactFile, intro == null ? null : new[]
            {
                new Entry(intro.StartTicks, "Intro", Marker.IntroStart),
                new Entry(intro.EndTicks, "Intro End", Marker.IntroEnd)
            });
            PlanGroup(plan, all, owned, CreditsTypes, source, waited, exactFile, credits == null ? null : new[]
            {
                new Entry(credits.StartTicks, "Credits", Marker.CreditsStart)
            });
            return plan;
        }

        /// <summary>Whether a lookup could change this item's markers at all.</summary>
        public static bool CouldAdd(IReadOnlyList<Entry> all, SkipMarkerSource source, bool waited)
        {
            if (source == SkipMarkerSource.TheIntroDbOnly) return false;
            return new[] { IntroTypes, CreditsTypes }.Any(types =>
            {
                var existing = all.Where(e => types.Contains(e.Type)).ToList();
                return existing.Count == 0
                    ? waited || source == SkipMarkerSource.ChapterDbFirst
                    : source == SkipMarkerSource.ChapterDbFirst && existing.All(ChapterRules.IsTheIntroDb);
            });
        }

        public static bool IsKind(Entry e, string kind) => (kind == "intro" ? IntroTypes : CreditsTypes).Contains(e.Type);

        private static Segment First(IReadOnlyList<Segment> segments, string kind) =>
            segments?.Where(s => s.Kind == kind && s.StartTicks >= 0 && s.EndTicks > s.StartTicks).OrderBy(s => s.StartTicks).FirstOrDefault();

        private static void PlanGroup(MarkerPlan plan, IReadOnlyList<Entry> all, IReadOnlyList<Entry> owned, int[] types, SkipMarkerSource source, bool waited, bool exactFile, Entry[] wanted)
        {
            var existing = all.Where(e => types.Contains(e.Type)).ToList();
            var ours = existing.Where(e => owned != null && owned.Any(o => o.Same(e))).ToList();
            var others = existing.Except(ours).ToList();
            var replaceTheirs = source == SkipMarkerSource.ChapterDbFirst && exactFile && wanted != null &&
                others.Count > 0 && others.All(ChapterRules.IsTheIntroDb);

            if (source == SkipMarkerSource.TheIntroDbOnly || (others.Count > 0 && !replaceTheirs))
            {
                // Somebody else's markers win, or the option was turned off: step aside.
                plan.Remove.AddRange(ours);
                return;
            }

            if (wanted == null)
            {
                plan.Remove.AddRange(ours);
                return;
            }

            if (source == SkipMarkerSource.TheIntroDbFirst && !waited && ours.Count == 0) return;
            if (replaceTheirs) plan.Remove.AddRange(others);
            plan.Remove.AddRange(ours.Where(o => !wanted.Any(w => w.Same(o))));
            plan.Add.AddRange(wanted.Where(w => !ours.Any(o => o.Same(w))));
        }

        public static List<Entry> Apply(IEnumerable<Entry> all, MarkerPlan plan)
        {
            var result = all.ToList();
            foreach (var entry in plan.Remove)
            {
                var index = result.FindIndex(e => e.Same(entry));
                if (index >= 0) result.RemoveAt(index);
            }

            result.AddRange(plan.Add);
            return ChapterRules.Sort(result);
        }
    }
}
