using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>Status of one movie or episode.</summary>
    public sealed class ItemState
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public long Size { get; set; }
        public long ModifiedTicks { get; set; }
        public string Hash { get; set; }
        /// <summary>One of <see cref="Results"/>, or null when ChapterDB was never asked.</summary>
        public string Result { get; set; }
        public DateTime? CheckedUtc { get; set; }
        /// <summary>The match settings the result belongs to.</summary>
        public string Query { get; set; }
        // Contributing is disabled. Digest of the last contribution, so unchanged chapters are sent once.
        // public string Submitted { get; set; }
        /// <summary>This file has had ChapterDB's chapters.</summary>
        public bool HadChapterDb { get; set; }
        public DateTime LastSeenUtc { get; set; }
        /// <summary>"Movie" or "TV".</summary>
        public string Type { get; set; }
        /// <summary>The libraries the item is in, so the list follows the settings without a new run.</summary>
        public List<string> Libraries { get; set; }
        /// <summary>One of <see cref="Skips"/>, or null when the item was processed.</summary>
        public string Skipped { get; set; }
        /// <summary>The item has all this plugin could add with the current settings.</summary>
        public bool NoLookupNeeded { get; set; }
        /// <summary>Why the last lookup ended as it did.</summary>
        public string Detail { get; set; }
        /// <summary>Why the last run did not look the item up, if it did not.</summary>
        public string Note { get; set; }
        /// <summary>What happened to the skip markers.</summary>
        public string MarkerNote { get; set; }
        /// <summary>When a gap in the skip markers may be filled, if there is one.</summary>
        public DateTime? MarkersFromUtc { get; set; }
    }

    /// <summary>Chapters before and after, for one item this plugin changed.</summary>
    public sealed class ItemChapters
    {
        /// <summary>The ordinary chapters from before the first change. Null when chapter names were never changed.</summary>
        public List<Entry> Original { get; set; }
        public List<Entry> Applied { get; set; }
        /// <summary>Skip markers this plugin added.</summary>
        public List<Entry> Markers { get; set; } = new List<Entry>();
        /// <summary>TheIntroDB markers that were replaced in "ChapterDB first" mode.</summary>
        public List<Entry> ReplacedMarkers { get; set; } = new List<Entry>();
        /// <summary>Trusted ranges from the last answer, so markers can follow later without another request.</summary>
        public List<Segment> Segments { get; set; } = new List<Segment>();
        public bool ExactFile { get; set; }
        /// <summary>The file these chapters were timed for.</summary>
        public long Size { get; set; }
        public long ModifiedTicks { get; set; }
        /// <summary>Set by "Remove skip markers"; cleared by the next answer from ChapterDB.</summary>
        public bool MarkersHeld { get; set; }
        public long ChapterSetId { get; set; }
        public int Revision { get; set; }

        public bool IsEmpty => Applied == null && Markers.Count == 0 && ReplacedMarkers.Count == 0 && Segments.Count == 0;
    }

    public sealed class StateFile
    {
        public int Version { get; set; } = 1;
        public DateTime? LastRunUtc { get; set; }
        public string LastRunSummary { get; set; }
        /// <summary>The last day with repeated lookups, and how many there were: of items ChapterDB had chapters for, and of others. See <see cref="Planner"/>.</summary>
        public DateTime? RepeatDay { get; set; }
        public int Repeats { get; set; }
        public int FreeRepeats { get; set; }
        public Dictionary<string, ItemState> Items { get; set; } = new Dictionary<string, ItemState>();
    }

    /// <summary>Everything the plugin remembers, as plain JSON files.</summary>
    public sealed class Store
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly string _folder;
        private readonly string _chapterFolder;

        public StateFile State { get; private set; }

        private string StatePath => Path.Combine(_folder, "state.json");

        private Store(string folder)
        {
            _folder = folder;
            _chapterFolder = Path.Combine(folder, "chapters");
        }

        public static Store Open(string folder)
        {
            var store = new Store(folder);
            Directory.CreateDirectory(store._chapterFolder);
            store.State = Read<StateFile>(store.StatePath) ?? new StateFile();
            if (store.State.Items == null) store.State.Items = new Dictionary<string, ItemState>();
            return store;
        }

        public void SaveState() => Write(StatePath, State);

        public ItemChapters LoadChapters(string id) => Read<ItemChapters>(ChapterPath(id));

        public void SaveChapters(string id, ItemChapters chapters)
        {
            if (chapters == null || chapters.IsEmpty)
            {
                File.Delete(ChapterPath(id));
                return;
            }

            Write(ChapterPath(id), chapters);
        }

        public List<string> ChapterIds() =>
            Directory.GetFiles(_chapterFolder, "*.json").Select(Path.GetFileNameWithoutExtension).ToList();

        /// <summary>Forgets items that have been gone from the library for a while.</summary>
        public int Prune(DateTime nowUtc, int days)
        {
            var gone = State.Items.Where(p => nowUtc - p.Value.LastSeenUtc > TimeSpan.FromDays(days)).Select(p => p.Key).ToList();
            foreach (var id in gone)
            {
                State.Items.Remove(id);
                File.Delete(ChapterPath(id));
            }

            return gone.Count;
        }

        /// <summary>
        /// Leaves an item of a skipped library out. What was learned or changed before is kept, for restoring and for when
        /// the library is no longer skipped; anything else is forgotten.
        /// </summary>
        public void SkipLibrary(string id, DateTime nowUtc)
        {
            if (!State.Items.TryGetValue(id, out var state)) return;
            if (state.Result == null && !File.Exists(ChapterPath(id)))
            {
                State.Items.Remove(id);
                return;
            }

            state.Skipped = Skips.Library;
            state.LastSeenUtc = nowUtc;
        }

        private string ChapterPath(string id) => Path.Combine(_chapterFolder, id + ".json");

        private static T Read<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                return JsonSerializer.Deserialize<T>(Files.Read(path), Json);
            }
            catch (JsonException)
            {
                // Keep the damaged file for inspection instead of overwriting it.
                var aside = path + ".damaged";
                File.Delete(aside);
                File.Move(path, aside);
                return null;
            }
        }

        private static void Write<T>(string path, T value) => Files.Write(path, JsonSerializer.Serialize(value, Json));
    }

    internal static class Files
    {
        /// <summary>Reads without blocking a run that replaces the file at the same moment, which matters on Windows.</summary>
        public static string Read(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }

        /// <summary>Writes next to the file and swaps it in, so a crash never leaves half a file.</summary>
        public static void Write(string path, string text)
        {
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, text);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                    return;
                }
                catch (IOException) when (attempt < 5)
                {
                    // Briefly held by a backup or virus scanner.
                    System.Threading.Thread.Sleep(100 * attempt);
                }
            }
        }
    }
}
