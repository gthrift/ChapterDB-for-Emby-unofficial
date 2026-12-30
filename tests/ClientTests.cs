using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Emby.Plugin.ChapterDB.Api;
using Xunit;

public class ClientTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public readonly Queue<Func<HttpResponseMessage>> Answers = new();
        public readonly List<string> Bodies = new();
        public HttpRequestMessage Last;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            Bodies.Add(await request.Content.ReadAsStringAsync(ct));
            return Answers.Dequeue()();
        }
    }

    private readonly Fake _fake = new();
    private readonly List<TimeSpan> _waits = new();

    private ChapterDbClient Client() => new(new HttpClient(_fake), "https://example.test/", " key ", (t, _) => { _waits.Add(t); return Task.CompletedTask; });

    private void Answer(int status, string body = "{}", string retryAfter = null, string scope = null) => _fake.Answers.Enqueue(() =>
    {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) };
        if (retryAfter != null) response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        if (scope != null) response.Headers.TryAddWithoutValidation("X-RateLimit-Scope", scope);
        return response;
    });

    private Task<MatchResponse> Match() => Client().MatchAsync(new MatchRequest { FileHash = "0123456789abcdef", FileSize = 5, DurationMs = 7 }, default);

    [Fact]
    public async Task Sends_the_documented_request()
    {
        Answer(200, "{\"confidence\":\"exact\",\"chapter_set\":{\"id\":9,\"status\":\"verified\"},\"chapters\":[]}");
        Assert.Equal(9, (await Match()).ChapterSet.Id);
        Assert.Equal("https://example.test/v1/match", _fake.Last.RequestUri.ToString());
        Assert.Equal("key", Assert.Single(_fake.Last.Headers.GetValues("X-API-Key")));
        Assert.Equal("{\"hash_algo\":\"oshash\",\"file_hash\":\"0123456789abcdef\",\"file_size\":5,\"duration_ms\":7,\"include_pending\":false,\"allow_approximate\":false}", _fake.Bodies[0]);
    }

    [Fact]
    public async Task Only_ChapterDbs_own_404_means_not_found()
    {
        Answer(404, "{\"detail\":\"No chapters for this file\"}");
        Assert.Null(await Match());
        Answer(404, "{\"detail\":\"Not Found\"}");
        await Assert.ThrowsAsync<ServiceException>(Match);
        Answer(404, "<html>");
        await Assert.ThrowsAsync<ServiceException>(Match);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task A_bad_key_stops(int status)
    {
        Answer(status);
        await Assert.ThrowsAsync<StopException>(Match);
    }

    [Fact]
    public async Task A_short_limit_is_waited_out()
    {
        Answer(429, retryAfter: "3", scope: "minute");
        Answer(404, "{\"detail\":\"No chapters for this file\"}");
        Assert.Null(await Match());
        Assert.Equal(TimeSpan.FromSeconds(3), Assert.Single(_waits));
    }

    [Theory]
    [InlineData("3", "day")]
    [InlineData("3", "file-miss")]
    [InlineData("3600", null)]
    public async Task A_spent_allowance_stops(string retryAfter, string scope)
    {
        Answer(429, retryAfter: retryAfter, scope: scope);
        await Assert.ThrowsAsync<StopException>(Match);
        Assert.Empty(_waits);
    }

    [Fact]
    public async Task Outages_are_errors_not_misses()
    {
        for (var i = 0; i < 3; i++) Answer(503);
        await Assert.ThrowsAsync<ServiceException>(Match);
        for (var i = 0; i < 3; i++) _fake.Answers.Enqueue(() => throw new HttpRequestException("down"));
        await Assert.ThrowsAsync<ServiceException>(Match);
        Answer(200, "not json");
        await Assert.ThrowsAsync<ServiceException>(Match);
    }

    [Fact]
    public async Task Conflicts_and_previews_are_recognised()
    {
        Answer(409);
        await Assert.ThrowsAsync<MatchConflictException>(Match);
        Answer(200, "{\"chapter_set\":{\"id\":9},\"chapters\":[],\"chapters_preview\":true}");
        await Assert.ThrowsAsync<StopException>(Match);
    }

    // Contributing is disabled.
    // [Fact]
    // public async Task Submit_reports_the_outcome()
    // {
    //     Answer(200, "{\"outcome\":\"redundant\"}");
    //     Assert.Equal("redundant", await Client().SubmitAsync(new SubmitRequest(), default));
    //     Answer(422);
    //     Assert.Equal("rejected", await Client().SubmitAsync(new SubmitRequest(), default));
    // }
}
