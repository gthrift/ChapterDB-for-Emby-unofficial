using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Emby.Plugin.ChapterDB.Api
{
    /// <summary>The run cannot usefully go on for this kind of request: a bad key or a spent allowance.</summary>
    public sealed class StopException : Exception
    {
        public bool Submitting { get; }
        public StopException(string message, bool submitting) : base(message) { Submitting = submitting; }
    }

    /// <summary>ChapterDB is unreachable or answered with an unexpected status. Never counts as "not found".</summary>
    public sealed class ServiceException : Exception
    {
        public ServiceException(string message, Exception inner = null) : base(message, inner) { }
    }

    public sealed class MatchConflictException : Exception { }

    public sealed class ChapterDbClient
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private static readonly string[] LongScopes = { "day", "month", "file-miss" };

        private static readonly string UserAgent = "emby-plugin-chapterdb/" + typeof(ChapterDbClient).Assembly.GetName().Version.ToString(3);

        private readonly HttpClient _http;
        private readonly Uri _base;
        private readonly string _key;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        public ChapterDbClient(HttpClient http, string baseUrl, string apiKey, Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            _http = http;
            _base = new Uri(baseUrl.Trim().TrimEnd('/') + "/");
            _key = apiKey.Trim();
            _delay = delay ?? Task.Delay;
        }

        /// <returns>The match, or null when ChapterDB has no chapters for this file.</returns>
        public async Task<MatchResponse> MatchAsync(MatchRequest request, CancellationToken ct)
        {
            var (status, body) = await SendAsync("v1/match", request, false, ct).ConfigureAwait(false);
            if (status == HttpStatusCode.NotFound)
            {
                // A wrong address also answers 404, but not with ChapterDB's JSON error.
                if (HasDetail(body)) return null;
                throw new ServiceException("Unexpected 404 from the ChapterDB address. Check the URL in the plugin settings.");
            }

            if (status == HttpStatusCode.Conflict) throw new MatchConflictException();
            EnsureSuccess(status);
            var match = Parse<MatchResponse>(body);
            if (match?.ChapterSet == null) throw new ServiceException("ChapterDB returned an empty answer");
            if (match.ChaptersPreview == true)
                throw new StopException("ChapterDB returned only a preview. Check the API key.", false);
            return match;
        }

        // Contributing to ChapterDB is disabled. Kept for reference; needs their permission first.
        // /// <returns>ChapterDB's outcome, for example "created" or "redundant".</returns>
        // public async Task<string> SubmitAsync(SubmitRequest request, CancellationToken ct)
        // {
        //     var (status, body) = await SendAsync("v1/chapter-sets", request, true, ct).ConfigureAwait(false);
        //     if (status == (HttpStatusCode)422) return "rejected";
        //     if (status == HttpStatusCode.Conflict) return "conflict";
        //     EnsureSuccess(status);
        //     using (var document = JsonDocument.Parse(body))
        //     {
        //         return document.RootElement.TryGetProperty("outcome", out var outcome) ? outcome.GetString() ?? "created" : "created";
        //     }
        // }

        private async Task<(HttpStatusCode Status, string Body)> SendAsync<T>(string path, T payload, bool submitting, CancellationToken ct)
        {
            var json = JsonSerializer.Serialize(payload, Json);
            for (var attempt = 1; ; attempt++)
            {
                TimeSpan wait;
                try
                {
                    using (var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, path)))
                    {
                        message.Headers.TryAddWithoutValidation("X-API-Key", _key);
                        message.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                        message.Content = new StringContent(json, Encoding.UTF8, "application/json");
                        using (var response = await _http.SendAsync(message, ct).ConfigureAwait(false))
                        {
                            var status = response.StatusCode;
                            if (status == HttpStatusCode.Unauthorized || status == HttpStatusCode.Forbidden)
                            {
                                throw new StopException("ChapterDB refused the API key for " + (submitting ? "contributing (needs the 'submit' permission)" : "reading") + ".", submitting);
                            }

                            if (status == (HttpStatusCode)429)
                            {
                                wait = RetryAfter(response, DateTimeOffset.UtcNow);
                                var spent = response.Headers.TryGetValues("X-RateLimit-Scope", out IEnumerable<string> scopes) && scopes.Any(s => LongScopes.Contains(s));
                                if (spent || attempt >= 5 || wait > TimeSpan.FromMinutes(1))
                                {
                                    throw new StopException("ChapterDB's limit is reached; the rest continues on a later run.", submitting);
                                }
                            }
                            else if ((int)status >= 500 && attempt < 3)
                            {
                                wait = TimeSpan.FromSeconds(2 * attempt);
                            }
                            else
                            {
                                return (status, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                            }
                        }
                    }
                }
                catch (HttpRequestException ex)
                {
                    if (attempt >= 3) throw new ServiceException("Could not reach ChapterDB: " + ex.Message, ex);
                    wait = TimeSpan.FromSeconds(2 * attempt);
                }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    if (attempt >= 3) throw new ServiceException("ChapterDB did not answer in time", ex);
                    wait = TimeSpan.FromSeconds(2 * attempt);
                }

                await _delay(wait, ct).ConfigureAwait(false);
            }
        }

        private static TimeSpan RetryAfter(HttpResponseMessage response, DateTimeOffset now)
        {
            var header = response.Headers.RetryAfter;
            var wait = header?.Delta ?? (header?.Date - now) ?? TimeSpan.FromSeconds(5);
            return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
        }

        private static void EnsureSuccess(HttpStatusCode status)
        {
            if ((int)status < 200 || (int)status > 299) throw new ServiceException("ChapterDB answered HTTP " + (int)status);
        }

        private static bool HasDetail(string body)
        {
            try
            {
                using (var document = JsonDocument.Parse(body))
                {
                    return document.RootElement.ValueKind == JsonValueKind.Object &&
                        document.RootElement.TryGetProperty("detail", out var detail) &&
                        detail.ValueKind == JsonValueKind.String && detail.GetString() != "Not Found";
                }
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static T Parse<T>(string body)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(body, Json);
            }
            catch (JsonException ex)
            {
                throw new ServiceException("ChapterDB returned an answer that could not be read", ex);
            }
        }
    }
}
