using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace Emby.Plugin.ChapterDB.Tasks
{
    public abstract class ChapterDbTask : IScheduledTask
    {
        protected ChapterSync Sync { get; }

        protected ChapterDbTask(ILibraryManager library, IItemRepository repository, ILogManager logs) =>
            Sync = new ChapterSync(library, repository, logs);

        public abstract string Name { get; }
        public abstract string Key { get; }
        public abstract string Description { get; }
        public string Category => "ChapterDB";
        public abstract Task Execute(CancellationToken cancellationToken, IProgress<double> progress);

        /// <summary>None: these only run when someone presses play.</summary>
        public virtual IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => Array.Empty<TaskTriggerInfo>();
    }

    public sealed class FetchTask : ChapterDbTask
    {
        public FetchTask(ILibraryManager library, IItemRepository repository, ILogManager logs) : base(library, repository, logs) { }
        public override string Name => "Get chapters from ChapterDB";
        public override string Key => "ChapterDbFetch";
        public override string Description => "Fills in chapters for items whose waiting period is over, puts back chapters Emby reset, and shares yours if you turned that on.";
        public override Task Execute(CancellationToken cancellationToken, IProgress<double> progress) => Sync.RunAsync(progress, cancellationToken);
        public override IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => new[]
        {
            new TaskTriggerInfo { Type = TaskTriggerInfo.TriggerInterval, IntervalTicks = TimeSpan.FromHours(24).Ticks }
        };
    }

    public sealed class RestoreTask : ChapterDbTask
    {
        public RestoreTask(ILibraryManager library, IItemRepository repository, ILogManager logs) : base(library, repository, logs) { }
        public override string Name => "Restore all original chapters";
        public override string Key => "ChapterDbRestore";
        public override string Description => "Undoes every change made by the ChapterDB plugin. Restored items are left alone until you clear the not-found list.";
        public override Task Execute(CancellationToken cancellationToken, IProgress<double> progress) => Sync.RestoreOriginalsAsync(progress, cancellationToken);
    }

    public sealed class RemoveMarkersTask : ChapterDbTask
    {
        public RemoveMarkersTask(ILibraryManager library, IItemRepository repository, ILogManager logs) : base(library, repository, logs) { }
        public override string Name => "Remove ChapterDB skip markers";
        public override string Key => "ChapterDbRemoveMarkers";
        public override string Description => "Removes intro and credits markers that came from ChapterDB, so TheIntroDB can add its own. They stay away until the item is next looked up.";
        public override Task Execute(CancellationToken cancellationToken, IProgress<double> progress) => Sync.RemoveMarkersAsync(progress, cancellationToken);
    }

    public sealed class ClearNotFoundTask : ChapterDbTask
    {
        public ClearNotFoundTask(ILibraryManager library, IItemRepository repository, ILogManager logs) : base(library, repository, logs) { }
        public override string Name => "Clear not-found list";
        public override string Key => "ChapterDbClearNotFound";
        public override string Description => "Items without a usable match, and items you restored, are looked up again on the next run.";
        public override Task Execute(CancellationToken cancellationToken, IProgress<double> progress) => Sync.ClearNotFoundAsync(cancellationToken);
    }

    public sealed class AfterLibraryScan : ILibraryPostScanTask
    {
        private readonly ChapterSync _sync;

        public AfterLibraryScan(ILibraryManager library, IItemRepository repository, ILogManager logs) =>
            _sync = new ChapterSync(library, repository, logs);

        public Task Run(IProgress<double> progress, CancellationToken cancellationToken) => _sync.RunAsync(progress, cancellationToken);
    }
}
