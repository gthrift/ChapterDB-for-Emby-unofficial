using System;
using System.Collections.Generic;
using System.Linq;
using Emby.Plugin.ChapterDB.Core;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;

namespace Emby.Plugin.ChapterDB.Api
{
    [Route("/ChapterDB/Settings", "GET", Summary = "Gets the ChapterDB plugin's settings")]
    [Authenticated(Roles = "Admin")]
    public class GetSettings : IReturn<SettingsPage> { }

    [Route("/ChapterDB/Settings", "POST", Summary = "Saves the ChapterDB plugin's settings")]
    [Authenticated(Roles = "Admin")]
    public class SaveSettings : PluginOptions, IReturnVoid { }

    [Route("/ChapterDB/Items", "GET", Summary = "Lists the movies and episodes the ChapterDB plugin has scanned")]
    [Authenticated(Roles = "Admin")]
    public class GetItems : IReturn<ItemPage>
    {
        public string Type { get; set; }
        public string Status { get; set; }
        public string Search { get; set; }
        public string SortBy { get; set; }
        public bool Descending { get; set; }
        public int StartIndex { get; set; }
        public int Limit { get; set; } = 100;
    }

    public class SettingsPage
    {
        public PluginOptions Settings { get; set; }
        public List<Library> Libraries { get; set; }
        public string Status { get; set; }
    }

    public class Library
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>What the plugin's two pages talk to.</summary>
    public class PageService : IService
    {
        private readonly ILibraryManager _library;

        public PageService(ILibraryManager library) => _library = library;

        public object Get(GetSettings request)
        {
            var options = Plugin.Instance.Options;
            return new SettingsPage
            {
                Settings = options,
                Status = Status(options),
                Libraries = _library.GetVirtualFolders()
                    .Where(f => string.IsNullOrEmpty(f.CollectionType) || f.CollectionType == "movies" || f.CollectionType == "tvshows")
                    .Select(f => new Library { Id = f.ItemId, Name = f.Name }).ToList()
            };
        }

        public void Post(SaveSettings request) => Plugin.Instance.SaveOptions(request);

        public object Get(GetItems request)
        {
            var state = Store.Open(Plugin.Instance.StoreFolder).State;
            var rows = ItemList.Rows(state, Plugin.Instance.Options, DateTime.UtcNow, TimeZoneInfo.Local);
            return ItemList.Page(rows, request.Type, request.Status, request.Search, request.SortBy, request.Descending, request.StartIndex, request.Limit);
        }

        private static string Status(PluginOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.ApiKey)) return "Add an API key to start.";
            var state = Store.Open(Plugin.Instance.StoreFolder).State;
            if (state.LastRunUtc == null) return "Not run yet.";
            var listed = ItemList.Listed(state, options).ToList();
            int Count(string result) => listed.Count(i => i.Result == result);
            var missing = Count(Results.NotFound) + Count(Results.Unusable) + Count(Results.Conflict);
            return $"{Count(Results.Applied):N0} with ChapterDB data, {missing:N0} without a usable match. " +
                $"Last run {StatusText.Date(state.LastRunUtc, TimeZoneInfo.Local)}: {state.LastRunSummary}";
        }
    }
}
