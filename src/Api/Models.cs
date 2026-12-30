using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Emby.Plugin.ChapterDB.Api
{
    public sealed class TitleDto
    {
        [JsonPropertyName("media_type")] public string MediaType { get; set; }
        [JsonPropertyName("tmdb_id")] public int? TmdbId { get; set; }
        [JsonPropertyName("tvdb_id")] public int? TvdbId { get; set; }
        [JsonPropertyName("anilist_id")] public int? AnilistId { get; set; }
        [JsonPropertyName("imdb_id")] public string ImdbId { get; set; }
        [JsonPropertyName("season")] public int? Season { get; set; }
        [JsonPropertyName("episode")] public int? Episode { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("year")] public int? Year { get; set; }
        [JsonPropertyName("episode_tvdb_id")] public int? EpisodeTvdbId { get; set; }
        [JsonPropertyName("episode_tmdb_id")] public int? EpisodeTmdbId { get; set; }
        [JsonPropertyName("episode_imdb_id")] public string EpisodeImdbId { get; set; }
    }

    public sealed class MatchRequest
    {
        [JsonPropertyName("hash_algo")] public string HashAlgo => "oshash";
        [JsonPropertyName("file_hash")] public string FileHash { get; set; }
        [JsonPropertyName("file_size")] public long FileSize { get; set; }
        [JsonPropertyName("duration_ms")] public long DurationMs { get; set; }
        [JsonPropertyName("title")] public TitleDto Title { get; set; }
        [JsonPropertyName("include_pending")] public bool IncludePending { get; set; }
        [JsonPropertyName("allow_approximate")] public bool AllowApproximate { get; set; }
    }

    public sealed class MatchResponse
    {
        [JsonPropertyName("match")] public string Match { get; set; }
        [JsonPropertyName("target_compatibility")] public string TargetCompatibility { get; set; }
        [JsonPropertyName("confidence")] public string Confidence { get; set; }
        [JsonPropertyName("source_revision")] public int SourceRevision { get; set; }
        [JsonPropertyName("chapter_set")] public ChapterSetDto ChapterSet { get; set; }
        [JsonPropertyName("chapters")] public List<ChapterDto> Chapters { get; set; }
        [JsonPropertyName("chapters_preview")] public bool? ChaptersPreview { get; set; }
    }

    public sealed class ChapterSetDto
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("status")] public string Status { get; set; }
    }

    public sealed class ChapterDto
    {
        [JsonPropertyName("start_ms")] public long? StartMs { get; set; }
        [JsonPropertyName("end_ms")] public long? EndMs { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("kind")] public string Kind { get; set; }
    }

    // Contributing to ChapterDB is disabled. Kept for reference; needs their permission first.
    // public sealed class SubmitRequest
    // {
    //     [JsonPropertyName("title")] public TitleDto Title { get; set; }
    //     [JsonPropertyName("release")] public ReleaseDto Release { get; set; }
    //     [JsonPropertyName("chapters")] public List<SubmitChapterDto> Chapters { get; set; }
    // }
    //
    // public sealed class ReleaseDto
    // {
    //     [JsonPropertyName("hash_algo")] public string HashAlgo => "oshash";
    //     [JsonPropertyName("file_hash")] public string FileHash { get; set; }
    //     [JsonPropertyName("file_size")] public long FileSize { get; set; }
    //     [JsonPropertyName("duration_ms")] public long DurationMs { get; set; }
    //     [JsonPropertyName("source")] public string Source { get; set; }
    //     [JsonPropertyName("edition")] public string Edition { get; set; }
    // }
    //
    // public sealed class SubmitChapterDto
    // {
    //     [JsonPropertyName("start_ms")] public long StartMs { get; set; }
    //     [JsonPropertyName("name")] public string Name { get; set; }
    // }
}
