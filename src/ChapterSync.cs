using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Emby.Plugin.ChapterDB.Api;
using Emby.Plugin.ChapterDB.Core;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;

namespace Emby.Plugin.ChapterDB
{
    public sealed class ChapterSync
    {
        private const int ForgetDays = 30;
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        private readonly ILibraryManager _library;
        private readonly IItemRepository _repository;
        private readonly ILogger _log;

        public ChapterSync(ILibraryManager library, IItemRepository repository, ILogManager logs)
        {
            _library = library;
            _repository = repository;
            _log = logs.GetLogger("ChapterDB");
        }

        private sealed class Run
        {
            public Store Store;
            public PluginOptions Options;
            public ChapterDbClient Client;
            public string Query;
            public bool Lookups;
            /// <summary>Why lookups ended early, if they did.</summary>
            public string Stopped;
            // Contributing to ChapterDB is disabled. Kept for reference; needs their permission first.
            // public bool Sharing;
            public DateTime Now;
            /// <summary>When waiting items are looked up again.</summary>
            public Dictionary<ItemState, DateTime> Plan;
            public readonly SortedDictionary<string, int> Counts = new SortedDictionary<string, int>();
            public void Count(string key) => Counts[key] = (Counts.TryGetValue(key, out var n) ? n : 0) + 1;
        }

        public async Task RunAsync(IProgress<double> progress, CancellationToken ct)
        {
            var options = Plugin.Instance.Options;
            if (string.IsNullOrWhiteSpace(options.ApiKey))
            {
                _log.Info("No API key yet. Add one in the plugin settings.");
                return;
            }

            if (!options.FetchChapters) return;
            if (!await Gate.WaitAsync(0, ct).ConfigureAwait(false))
            {
                _log.Info("A run is already in progress");
                return;
            }

            try
            {
                await RunLockedAsync(options, progress, ct).ConfigureAwait(false);
            }
            finally
            {
                Gate.Release();
            }
        }

        private async Task RunLockedAsync(PluginOptions options, IProgress<double> progress, CancellationToken ct)
        {
            var run = new Run
            {
                Store = Store.Open(Plugin.Instance.StoreFolder),
                Options = options,
                Client = new ChapterDbClient(Http, options.ApiUrl, options.ApiKey),
                Query = options.MatchQuery(),
                Lookups = options.FetchChapters,
                // Sharing = options.Contribute && !options.DryRun,
                Now = DateTime.UtcNow
            };
            run.Plan = Planner.Plan(run.Store.State, options, run.Now);
            var excluded = options.ExcludedIds();
            var items = Items();
            var lastSave = DateTime.UtcNow;
            string stopped = null;
            try
            {
                for (var i = 0; i < items.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    progress.Report(100.0 * i / items.Length);
                    var item = items[i];
                    var id = Id(item);
                    var libraries = _library.GetCollectionFolders(item);
                    if (excluded.Count > 0 && libraries.Any(f => excluded.Contains(f.InternalId.ToString()) || excluded.Contains(f.Id.ToString("N"))))
                    {
                        run.Store.SkipLibrary(id, run.Now);
                        continue;
                    }

                    var state = Record(run, item, id);
                    state.Libraries = libraries.Select(f => f.InternalId.ToString()).ToList();
                    try
                    {
                        state.Note = null;
                        state.Skipped = WhyNot(item);
                        if (state.Skipped != null) state.Note = SkipReason(item, state.Skipped);
                        if (state.Skipped != null) continue;
                        await ProcessAsync(run, item, id, ct).ConfigureAwait(false);
                    }
                    catch (StopException ex)
                    {
                        // Local work, such as restoring wiped chapters, still goes on.
                        _log.Warn(ex.Message);
                        stopped = ex.Message;
                        // if (ex.Submitting) { run.Sharing = false; continue; }
                        run.Lookups = false;
                        run.Stopped = ex.Message;
                        state.Note = Reasons.Held(ex.Message);
                    }
                    catch (ServiceException ex)
                    {
                        _log.Error(ex.Message);
                        stopped = run.Stopped = ex.Message;
                        state.Note = Reasons.Held(ex.Message);
                        run.Lookups = false;
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException))
                    {
                        run.Count("failed");
                        state.Skipped = Skips.Error;
                        state.Note = ex.Message;
                        _log.ErrorException("Could not process {0}", ex, Label(item));
                    }

                    if (!options.DryRun && DateTime.UtcNow - lastSave > TimeSpan.FromMinutes(1))
                    {
                        run.Store.SaveState();
                        lastSave = DateTime.UtcNow;
                    }
                }

                // An empty library usually means unavailable storage or a rebuild, not deleted media.
                if (items.Length > 0 && !options.DryRun) run.Store.Prune(run.Now, ForgetDays);
            }
            finally
            {
                var summary = run.Counts.Count == 0 ? "nothing to do" : string.Join(", ", run.Counts.Select(c => c.Value + " " + c.Key));
                if (options.DryRun) summary = "dry run: " + summary;
                if (stopped != null) summary += ". " + stopped;
                // A dry run leaves no trace in the item records.
                var target = options.DryRun ? Store.Open(Plugin.Instance.StoreFolder) : run.Store;
                target.State.LastRunUtc = run.Now;
                target.State.LastRunSummary = summary;
                target.SaveState();
                _log.Info("Finished: {0}", summary);
            }

            progress.Report(100);
        }

        private async Task ProcessAsync(Run run, BaseItem item, string id, CancellationToken ct)
        {
            var options = run.Options;
            var all = Read(item);
            var ordinary = ChapterRules.Ordinary(all);
            var kind = ChapterRules.Classify(ordinary);
            var saved = run.Store.LoadChapters(id);
            var state = Fingerprint(run, item, id);
            var fileChanged = saved != null && (saved.Size != state.Size || saved.ModifiedTicks != state.ModifiedTicks);
            if (fileChanged) saved.Segments.Clear();
            var isTv = item is Episode;
            var source = isTv ? options.TvMarkers : options.MovieMarkers;
            var waited = run.Now - item.DateCreated.UtcDateTime >= TimeSpan.FromDays(options.GapDays);

            var managed = saved?.Applied != null && ChapterRules.SameList(ordinary, saved.Applied);
            if (saved?.Applied != null && !managed)
            {
                var wiped = kind == ChapterKind.None || kind == ChapterKind.AutoGenerated || ChapterRules.SameList(ordinary, saved.Original);
                if (fileChanged || !wiped)
                {
                    // A new file or somebody's edit: what is there now is the starting point.
                    saved.Applied = null;
                    saved.Original = null;
                    if (!fileChanged && kind == ChapterKind.Named) run.Count("edited, left alone");
                    if (state.Result == Results.Applied) state.Result = null;
                    if (!options.DryRun) run.Store.SaveChapters(id, saved);
                }
                else if (options.FetchChapters && state.Result != Results.Restored)
                {
                    if (Save(run, item, all, ChapterRules.ReplaceOrdinary(all, saved.Applied), "put back after Emby reset them"))
                    {
                        run.Count("put back");
                        all = Read(item);
                        ordinary = ChapterRules.Ordinary(all);
                        kind = ChapterRules.Classify(ordinary);
                        managed = true;
                    }
                }
            }

            if (options.FetchChapters)
            {
                var numbered = kind == ChapterKind.Generic || kind == ChapterKind.EvenlyCut;
                var wantsNames = managed || kind == ChapterKind.None || kind == ChapterKind.AutoGenerated || (numbered && options.UpgradeGenericNames);
                var wantsMarkers = MarkerRules.CouldAdd(all, source, waited) || saved?.Markers.Count > 0;
                if (kind == ChapterKind.Named) Reasons.CorrectNamed(state);
                state.NoLookupNeeded = !wantsNames && !wantsMarkers;
                state.MarkersFromUtc = state.NoLookupNeeded && MarkerRules.CouldAdd(all, source, true) ? item.DateCreated.UtcDateTime.AddDays(options.GapDays) : (DateTime?)null;
                if (state.NoLookupNeeded)
                {
                    run.Count("already fine");
                    state.Note = kind == ChapterKind.Named ? Reasons.RealNames : Reasons.GenericKept;
                }
                else if (!(numbered && Reasons.RefusedByOldRules(state)) && (!Cooldown.IsDue(state, run.Query, options.AppliedDays, options.NotFoundDays, run.Now) || (state.Result != null && run.Plan.TryGetValue(state, out var planned) && planned > run.Now)))
                {
                    run.Count("waiting");
                }
                else if (run.Lookups)
                {
                    var answered = Cooldown.Answered(state.Result);
                    saved = await LookUpAsync(run, item, id, state, saved ?? new ItemChapters(), all, ordinary, managed, kind, ct).ConfigureAwait(false);
                    if (state.CheckedUtc == run.Now && run.Plan.ContainsKey(state)) Planner.Count(run.Store.State, answered, run.Now);
                }
                else if (run.Stopped != null)
                {
                    state.Note = Reasons.Held(run.Stopped);
                }

                if (state.Result != Results.Restored)
                {
                    if (saved != null) all = UpdateMarkers(run, item, id, saved, source, waited);
                    var lookedUp = state.Result == Results.Applied || state.Result == Results.NotFound || state.Result == Results.Unusable;
                    state.MarkerNote = Reasons.Markers(all, saved?.Markers ?? new List<Entry>(), saved?.Segments ?? new List<Segment>(), source, waited, lookedUp,
                        saved?.MarkersHeld == true, item.DateCreated.UtcDateTime.AddDays(options.GapDays).ToLocalTime().ToString("yyyy-MM-dd"));
                }
            }

            // if (run.Sharing && kind == ChapterKind.Named && !state.HadChapterDb && ordinary.Count >= 2)
            // {
            //     await ShareAsync(run, item, state, ordinary, ct).ConfigureAwait(false);
            // }
        }

        private async Task<ItemChapters> LookUpAsync(Run run, BaseItem item, string id, ItemState state, ItemChapters saved, List<Entry> all, List<Entry> ordinary, bool managed, ChapterKind kind, CancellationToken ct)
        {
            if (state.Hash == null) state.Hash = OsHash.Compute(item.Path);
            var runtime = item.RunTimeTicks.Value;
            var title = Titles.For(item);
            MatchResponse match;
            try
            {
                match = await run.Client.MatchAsync(new MatchRequest
                {
                    FileHash = state.Hash,
                    FileSize = state.Size,
                    DurationMs = runtime / TimeSpan.TicksPerMillisecond,
                    Title = title,
                    IncludePending = run.Options.IncludePending,
                    AllowApproximate = run.Options.MatchLevel != MatchLevel.ExactOnly
                }, ct).ConfigureAwait(false);
            }
            catch (MatchConflictException)
            {
                run.Count("with conflicting IDs");
                _log.Warn("ChapterDB says the IDs of {0} belong to different titles", Label(item));
                if (!run.Options.DryRun) Remember(state, run, Results.Conflict, Reasons.Conflict);
                return saved;
            }

            var original = managed ? saved.Original ?? new List<Entry>() : ordinary;
            var originalKind = ChapterRules.Classify(original);
            var trust = Matching.Trust(match);
            List<Entry> chapters = null;
            saved.Segments = new List<Segment>();
            saved.MarkersHeld = false;
            var accepted = match != null && Matching.IsAccepted(match, run.Options.MatchLevel, originalKind, original, runtime);
            if (accepted)
            {
                chapters = ChapterRules.Combine(originalKind, original, Matching.Chapters(match, runtime));
                // When the names only fit after a correction, the skip markers are off by as much.
                var corrected = originalKind == ChapterKind.Generic && chapters != null && Alignment.Find(original, Matching.Chapters(match, runtime)).Correction != null;
                saved.Segments = corrected ? new List<Segment>() : Matching.Segments(match, runtime, trust);
                saved.ExactFile = trust == MatchTrust.Exact;
                saved.ChapterSetId = match.ChapterSet.Id;
                saved.Revision = match.SourceRevision;
                if (chapters != null) state.HadChapterDb = true;
            }

            saved.Size = state.Size;
            saved.ModifiedTicks = state.ModifiedTicks;
            var detail = match == null
                ? Reasons.NotFound(title != null, title == null && item is Episode e && (e.IndexNumber == null || (e.IndexNumberEnd ?? e.IndexNumber) != e.IndexNumber), run.Options)
                : Reasons.Answer(match, trust, accepted, originalKind, original, chapters, saved.Segments.Count, runtime);
            if (chapters == null) _log.Info("{0}{1}: chapter names not changed. {2}", run.Options.DryRun ? "Dry run, " : "", Label(item), detail);

            if (chapters == null && managed)
            {
                // ChapterDB withdrew or changed what it gave us: go back to the file's own chapters.
                if (Save(run, item, all, ChapterRules.ReplaceOrdinary(all, original), "restored, ChapterDB no longer offers them"))
                {
                    run.Count("withdrawn");
                    saved.Applied = null;
                    saved.Original = null;
                }
                else
                {
                    state.Note = Reasons.Interrupted;
                    return saved;
                }
            }
            else if (chapters != null && !ChapterRules.SameList(chapters, ordinary))
            {
                // Recorded first: after a crash in between, the originals are still known.
                var before = (saved.Original, saved.Applied);
                saved.Original = original;
                saved.Applied = chapters;
                if (!run.Options.DryRun) run.Store.SaveChapters(id, saved);
                if (Save(run, item, all, ChapterRules.ReplaceOrdinary(all, chapters), $"{chapters.Count} chapters applied ({trust.ToString().ToLowerInvariant()} match)"))
                {
                    run.Count(managed ? "updated" : "filled");
                }
                else
                {
                    (saved.Original, saved.Applied) = before;
                    if (!run.Options.DryRun) run.Store.SaveChapters(id, saved);
                    state.Note = Reasons.Interrupted;
                    return saved;
                }
            }

            if (run.Options.DryRun)
            {
                if (chapters == null) run.Count(match == null ? "not found" : "without a usable match");
                return saved;
            }

            var useful = chapters != null || (originalKind == ChapterKind.Named && saved.Segments.Count > 0);
            Remember(state, run, useful ? Results.Applied : match == null ? Results.NotFound : Results.Unusable, detail);
            if (!useful) run.Count(match == null ? "not found" : "without a usable match");
            run.Store.SaveChapters(id, saved);
            return saved;
        }

        private static void Remember(ItemState state, Run run, string result, string detail)
        {
            state.Detail = detail;
            state.Result = result;
            state.CheckedUtc = run.Now;
            state.Query = run.Query;
        }

        /// <returns>The item's chapter list as it is afterwards.</returns>
        private List<Entry> UpdateMarkers(Run run, BaseItem item, string id, ItemChapters saved, SkipMarkerSource source, bool waited)
        {
            var all = Read(item);
            if (saved.MarkersHeld) return all;
            var plan = MarkerRules.Plan(all, saved.Markers, saved.Segments, source, waited, saved.ExactFile);
            var present = saved.Markers.Where(m => all.Any(m.Same)).ToList();
            if (!plan.HasChanges) return all;

            var next = MarkerRules.Apply(all, plan);
            if (!Save(run, item, all, next, $"skip markers: {plan.Add.Count} added, {plan.Remove.Count} removed")) return all;
            run.Count("with changed skip markers");
            saved.ReplacedMarkers.AddRange(plan.Remove.Where(ChapterRules.IsTheIntroDb));
            saved.Markers = present.Where(m => !plan.Remove.Any(m.Same)).Concat(plan.Add).ToList();
            run.Store.SaveChapters(id, saved);
            return next;
        }

        // Contributing to ChapterDB is disabled. Kept for reference; needs their permission first.
        // private async Task ShareAsync(Run run, BaseItem item, ItemState state, List<Entry> chapters, CancellationToken ct)
        // {
        //     var title = Titles.For(item);
        //     if (title == null) return;
        //     var duration = item.RunTimeTicks.Value / TimeSpan.TicksPerMillisecond;
        //     if (state.Hash == null) state.Hash = OsHash.Compute(item.Path);
        //     var (label, edition) = ReleaseLabel.Derive(item.Path);
        //     var request = new SubmitRequest
        //     {
        //         Title = title,
        //         Release = new ReleaseDto { FileHash = state.Hash, FileSize = state.Size, DurationMs = duration, Source = label, Edition = edition },
        //         Chapters = chapters.Select(c => new SubmitChapterDto
        //         {
        //             StartMs = c.Ticks / TimeSpan.TicksPerMillisecond,
        //             Name = string.IsNullOrWhiteSpace(c.Name) ? null : c.Name.Trim().Length > 200 ? c.Name.Trim().Substring(0, 200) : c.Name.Trim()
        //         }).Where(c => c.StartMs < duration).GroupBy(c => c.StartMs).Select(g => g.First()).OrderBy(c => c.StartMs).ToList()
        //     };
        //     if (request.Chapters.Count < 2) return;
        //     var digest = Digest(System.Text.Json.JsonSerializer.Serialize(request));
        //     if (state.Submitted == digest) return;
        //     var outcome = await run.Client.SubmitAsync(request, ct).ConfigureAwait(false);
        //     state.Submitted = digest;
        //     run.Count("shared (" + outcome + ")");
        //     _log.Info("{0}: shared with ChapterDB ({1})", Label(item), outcome);
        // }

        /// <summary>
        /// Writes a full chapter list, unless it is a dry run or somebody else changed the item since it was read.
        /// </summary>
        private bool Save(Run run, BaseItem item, List<Entry> before, List<Entry> after, string what)
        {
            if (run != null && run.Options.DryRun)
            {
                _log.Info("Dry run, {0}: {1}: {2}", Label(item), what, string.Join(" | ", after.Select(e => TimeSpan.FromTicks(e.Ticks).ToString(@"h\:mm\:ss") + " " + e.Name)));
                run.Count("would change");
                return false;
            }

            var current = _repository.GetChapters(item) ?? new List<ChapterInfo>();
            if (!ChapterRules.SameList(ChapterRules.Sort(current.Select(ToEntry)), before))
            {
                _log.Info("{0}: chapters changed meanwhile, trying again on the next run", Label(item));
                return false;
            }

            var reusable = current.ToList();
            var list = after.Select(e =>
            {
                // Entries that stay keep their object, and a chapter at the same time keeps its thumbnail.
                var same = reusable.FirstOrDefault(c => ToEntry(c).Same(e));
                if (same != null)
                {
                    reusable.Remove(same);
                    return same;
                }

                var chapter = new ChapterInfo { StartPositionTicks = e.Ticks, Name = e.Name, MarkerType = (MarkerType)e.Type };
                var twin = current.FirstOrDefault(c => c.StartPositionTicks == e.Ticks && (int)c.MarkerType == e.Type);
                if (twin != null)
                {
                    chapter.ImageTag = twin.ImageTag;
                    chapter.ImagePath = twin.ImagePath;
                    chapter.ImageDateModified = twin.ImageDateModified;
                }

                return chapter;
            }).ToList();
            for (var i = 0; i < list.Count; i++) list[i].ChapterIndex = i;
            _repository.SaveChapters(item.InternalId, true, list);
            _log.Info("{0}: {1}", Label(item), what);
            return true;
        }

        // ---- Actions behind the scheduled tasks ----

        public Task RestoreOriginalsAsync(IProgress<double> progress, CancellationToken ct) => ForChangedItemsAsync(progress, ct, "restored", (store, item, id, saved) =>
        {
            var all = Read(item);
            var next = all;
            if (saved.Applied != null && ChapterRules.SameList(ChapterRules.Ordinary(all), saved.Applied))
            {
                next = ChapterRules.ReplaceOrdinary(all, saved.Original ?? new List<Entry>());
            }

            next = WithoutOurMarkers(next, saved);
            var changed = !ChapterRules.SameList(all, next);
            if (changed && !Save(null, item, all, next, "original chapters restored")) return false;
            store.SaveChapters(id, null);
            if (store.State.Items.TryGetValue(id, out var state)) state.Result = Results.Restored;
            return changed;
        });

        public Task RemoveMarkersAsync(IProgress<double> progress, CancellationToken ct) => ForChangedItemsAsync(progress, ct, "cleared of ChapterDB skip markers", (store, item, id, saved) =>
        {
            var all = Read(item);
            var next = WithoutOurMarkers(all, saved);
            var changed = !ChapterRules.SameList(all, next);
            if (changed && !Save(null, item, all, next, "ChapterDB skip markers removed")) return false;
            saved.Markers.Clear();
            saved.ReplacedMarkers.Clear();
            saved.MarkersHeld = true;
            store.SaveChapters(id, saved);
            return changed;
        });

        public async Task ClearNotFoundAsync(CancellationToken ct)
        {
            await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var store = Store.Open(Plugin.Instance.StoreFolder);
                var cleared = 0;
                foreach (var state in store.State.Items.Values.Where(s => s.Result != null && s.Result != Results.Applied))
                {
                    state.Result = null;
                    cleared++;
                }

                store.SaveState();
                _log.Info("{0} items will be looked up again on the next run", cleared);
            }
            finally
            {
                Gate.Release();
            }
        }

        private static List<Entry> WithoutOurMarkers(List<Entry> all, ItemChapters saved)
        {
            var next = all.Where(e => !saved.Markers.Any(m => m.Same(e))).ToList();
            foreach (var replaced in saved.ReplacedMarkers)
            {
                if (!next.Any(e => e.Type == replaced.Type)) next.Add(replaced);
            }

            return ChapterRules.Sort(next);
        }

        private async Task ForChangedItemsAsync(IProgress<double> progress, CancellationToken ct, string verb, Func<Store, BaseItem, string, ItemChapters, bool> action)
        {
            await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var store = Store.Open(Plugin.Instance.StoreFolder);
                var ids = store.ChapterIds();
                var done = 0;
                for (var i = 0; i < ids.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    progress.Report(100.0 * i / ids.Count);
                    var saved = store.LoadChapters(ids[i]);
                    if (saved == null || !Guid.TryParse(ids[i], out var guid)) continue;
                    var item = _library.GetItemById(guid);
                    if (item != null && action(store, item, ids[i], saved)) done++;
                }

                store.SaveState();
                _log.Info("{0} items {1}", done, verb);
            }
            finally
            {
                Gate.Release();
            }
        }

        // ---- Emby access ----

        private BaseItem[] Items() => _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { "Movie", "Episode" },
            Recursive = true,
            IsVirtualItem = false,
            GroupByPresentationUniqueKey = false
        });

        private static string WhyNot(BaseItem item)
        {
            if (string.IsNullOrEmpty(item.Path) || item.IsShortcut || !item.IsFileProtocol || Directory.Exists(item.Path)) return Skips.Unsupported;
            if (!File.Exists(item.Path)) return Skips.NoFile;
            return item.RunTimeTicks > 0 && item.RunTimeTicks <= TimeSpan.TicksPerDay ? null : Skips.Unsupported;
        }

        private static string SkipReason(BaseItem item, string skip)
        {
            if (skip == Skips.NoFile) return Reasons.NoFile;
            if (string.IsNullOrEmpty(item.Path)) return "Emby has no file path for this item.";
            if (item.IsShortcut) return "This is a shortcut (.strm), not a video file.";
            if (!item.IsFileProtocol) return "This is an internet stream, not a video file.";
            if (Directory.Exists(item.Path)) return "This is a disc folder (Blu-ray or DVD). Only single video files are supported.";
            return item.RunTimeTicks > 0 ? "The length Emby reports is over 24 hours." : "Emby does not know the length of this file yet.";
        }

        private static ItemState Record(Run run, BaseItem item, string id)
        {
            if (!run.Store.State.Items.TryGetValue(id, out var state)) run.Store.State.Items[id] = state = new ItemState();
            state.Path = item.Path;
            state.Name = Label(item);
            state.Type = item is Episode ? "TV" : "Movie";
            state.LastSeenUtc = run.Now;
            return state;
        }

        private static ItemState Fingerprint(Run run, BaseItem item, string id)
        {
            var file = new FileInfo(item.Path);
            var state = run.Store.State.Items[id];
            var changed = state.Hash != null && (state.Size != file.Length || state.ModifiedTicks != file.LastWriteTimeUtc.Ticks);
            if (changed)
            {
                state.Hash = null;
                state.Result = null;
                state.HadChapterDb = false;
            }

            state.Size = file.Length;
            state.ModifiedTicks = file.LastWriteTimeUtc.Ticks;
            return state;
        }

        private List<Entry> Read(BaseItem item) =>
            ChapterRules.Sort((_repository.GetChapters(item) ?? new List<ChapterInfo>()).Select(ToEntry));

        private static Entry ToEntry(ChapterInfo c) => new Entry(c.StartPositionTicks, c.Name, (int)c.MarkerType);

        private static string Id(BaseItem item) => item.Id.ToString("N");

        private static string Label(BaseItem item) => item is Episode e
            ? e.IndexNumber == null ? $"{e.SeriesName} - {e.Name}" : $"{e.SeriesName} S{e.ParentIndexNumber:00}E{e.IndexNumber:00}"
            : item.Name + (item.ProductionYear.HasValue ? $" ({item.ProductionYear})" : "");

        // private static string Digest(string text)
        // {
        //     using (var sha = SHA256.Create())
        //     {
        //         return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
        //     }
        // }
    }
}
