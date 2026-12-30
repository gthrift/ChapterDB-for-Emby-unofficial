using System.Linq;
using Emby.Plugin.ChapterDB.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;

namespace Emby.Plugin.ChapterDB
{
    internal static class Titles
    {
        /// <summary>The IDs ChapterDB can find a title by, or null when the item has none.</summary>
        public static TitleDto For(BaseItem item)
        {
            if (!(item is Episode episode)) return Build("movie", item, item.Name, item.ProductionYear);

            // Two episodes in one file match neither of them.
            if (episode.IndexNumber == null || (episode.IndexNumberEnd ?? episode.IndexNumber) != episode.IndexNumber) return null;
            var title = episode.Series == null ? null : Build("episode", episode.Series, null, null);
            if (title == null) return null;
            title.Season = episode.ParentIndexNumber;
            title.Episode = episode.IndexNumber;
            title.EpisodeTvdbId = Number(episode, "Tvdb");
            title.EpisodeTmdbId = Number(episode, "Tmdb");
            title.EpisodeImdbId = Imdb(episode);
            return title;
        }

        private static TitleDto Build(string type, BaseItem ids, string name, int? year)
        {
            var title = new TitleDto
            {
                MediaType = type,
                TmdbId = Number(ids, "Tmdb"),
                TvdbId = Number(ids, "Tvdb"),
                AnilistId = Number(ids, "AniList"),
                ImdbId = Imdb(ids),
                Name = name != null && name.Length > 500 ? name.Substring(0, 500) : name,
                Year = year >= 1870 && year <= 2100 ? year : null
            };
            return title.TmdbId == null && title.TvdbId == null && title.AnilistId == null && title.ImdbId == null ? null : title;
        }

        private static string Value(BaseItem item, string provider) =>
            item.ProviderIds?.FirstOrDefault(p => string.Equals(p.Key, provider, System.StringComparison.OrdinalIgnoreCase)).Value?.Trim();

        private static int? Number(BaseItem item, string provider) =>
            int.TryParse(Value(item, provider), out var id) && id > 0 ? id : (int?)null;

        private static string Imdb(BaseItem item)
        {
            var id = Value(item, "Imdb");
            return id != null && System.Text.RegularExpressions.Regex.IsMatch(id, @"^tt[0-9]{5,10}$") ? id : null;
        }
    }
}
