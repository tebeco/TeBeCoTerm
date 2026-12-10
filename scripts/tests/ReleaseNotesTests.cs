#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=ReleaseNotesTests
#:include ../release_notes.cs

using System.Net;
using System.Text;
using System.Text.Json;

internal static class ReleaseNotesTests
{
    private const string Wt = "microsoft/terminal", Other = "Example/tool-kit";
    private const string Published = "2026-07-01T04:00:00Z", Body = "## Changes\n* Full note";

    internal static int Main(string[] args)
    {
        Action[] tests = [StableInterval, SeriesEndpoints, MajorEndpoints, InvalidIntervals,
            PreviewEndpoints, SeriesFloor, ListWithoutBodies, MissingBodies, InterruptedFetch,
            PaginatedRepository, NamedTags, InvalidArguments, ExcludedFloor, EqualNumericTags,
            NoStableReleases, MalformedPage, NamedTagTies, Redirects, LaterPageError, TransportTimeout,
            StableNameBoundaries];
        int failures = 0;
        foreach (var test in tests)
        {
            try { test(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{test.Method.Name}: {ex}");
                failures++;
            }
        }
        Console.WriteLine($"Passed: {tests.Length - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }

    private static JsonElement Release(string tag, bool draft = false, bool prerelease = false,
        string name = "Windows Terminal", string? body = Body, string date = Published)
        => JsonSerializer.SerializeToElement(new { tag_name = tag, draft, prerelease, name, published_at = date, body });

    private static (int Code, string Out, string Error) Run(string[] args, Func<string, IEnumerable<JsonElement>> fetch)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = ReleaseNotes.Run(args, fetch, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected '{expected}', got '{actual}'");
    }

    private static void Contains(string expected, string actual)
    {
        if (!actual.Contains(expected, StringComparison.Ordinal))
            throw new Exception($"Expected '{expected}' in '{actual}'");
    }

    private static void Tags(IEnumerable<ReleaseRow> rows, params string[] expected)
    {
        var actual = rows.Select(r => r.Tag).ToArray();
        if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
            throw new Exception($"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
    }

    private static void BadInterval(ReleaseCatalog catalog, string start, string end, string message)
    {
        try { catalog.Interval(start, end); }
        catch (ArgumentException ex) { Contains(message, ex.Message); return; }
        throw new Exception($"Unexpected successful interval ({start}, {end}]");
    }

    private static void StableInterval()
    {
        const string start = "v1.9.8.0", end = "v1.10.3.0";
        JsonElement[] entries = [Release(end), Release("v1.10.2", prerelease: true, body: null),
            Release("v1.9.10.0"), Release(start, body: null), Release("v1.9.10.0"),
            Release("v1.11.0.0"), Release("v1.9.9.0", name: "Windows Terminal Preview"),
            Release("v1.9.7.0"), Release("v1.10.0.0", name: "Windows Terminal Canary", body: null),
            Release("v1.10.1.0", draft: true), Release("1904.29002", name: "Color Tool")];
        var catalog = new ReleaseCatalog(Wt, entries);
        var range = catalog.Interval(start[1..], end);
        Equal(start, range.Start);
        Tags(range.Rows, "v1.9.10.0", end);
        Equal(true, range.Rows.All(r => r.Channel == "stable"));
        Equal(Body, range.Rows[^1].Body);
        Equal($"https://github.com/{Wt}/releases/tag/{end}", range.Rows[^1].Url);
        Tags(catalog.Rows, "v1.9.7.0", start, "v1.9.10.0", end, "v1.11.0.0");
    }

    private static void SeriesEndpoints()
    {
        const string start = "v1.24.12.0", end = "v1.25.10";
        JsonElement[] entries = [Release(end), Release("v1.25.9.1"), Release("v1.250.0.0"),
            Release("v1.25.11.0", prerelease: true), Release("v1.24.13.0", name: "Preview"),
            Release(start, body: null), Release("v1.24.9.0"), Release("v1.25.12.0", draft: true)];
        foreach (var (lower, upper) in new[] { ("1.24", "1.25.*"), ("v1.24.*", "v1.25") })
        {
            var result = Run([Wt, lower, upper], _ => entries);
            Equal(0, result.Code);
            Contains($"({start}, {end}]", result.Error);
            using var json = JsonDocument.Parse(result.Out);
            Equal(2, json.RootElement.GetArrayLength());
            Equal("v1.25.9.1", json.RootElement[0].GetProperty("tag").GetString());
            Equal(end, json.RootElement[1].GetProperty("tag").GetString());
        }
    }

    private static void MajorEndpoints()
    {
        var catalog = new ReleaseCatalog(Wt, [Release("v1.1.5.0"), Release("v1.10.1.0"),
            Release("v2.0.1.0"), Release("v11.1.1.0"), Release("v1.10.2", prerelease: true),
            Release("v1.11.1.0", draft: true)]);
        foreach (var (lower, upper, first, last) in new[] { ("v1.1.x", "1", "v1.1.5.0", "v1.10.1.0"),
            ("1.*", "v2.x", "v1.10.1.0", "v2.0.1.0") })
        {
            var range = catalog.Interval(lower, upper);
            Equal(first, range.Start);
            Equal(last, range.End);
            Tags(range.Rows, last);
        }
    }

    private static void InvalidIntervals()
    {
        var catalog = new ReleaseCatalog(Wt, [Release("v1.25.9.0"), Release("v1.26.1.0"),
            Release("v1.26.2.0", draft: true)]);
        foreach (var (lower, upper) in new[] { ("1.2", "1.26"), ("1.25.9", "1.26"), ("1.*.x", "1.26"),
            ("3.x", "1.26"), ("1.25", "1.26*"), ("1.25", "1.26.*.0"), ("latest", "1.26"),
            ("1.25", "v1.26.2.0"), ("1.25", "v1.26.3.0"), ("v1.25.1.0", "1.26") })
            BadInterval(catalog, lower, upper, "no matching published stable release");
        foreach (var (lower, upper) in new[] { ("1.25", "1.25.*"), ("1.26.*", "1.25"),
            ("v1.26.1.0", "v1.25.9.0"), ("v1.25.9.0", "v1.25.9.0") })
            BadInterval(catalog, lower, upper, "must precede TO");
    }

    private static void PreviewEndpoints()
    {
        const string preview = "v1.26.9.0", stable = "v1.25.3.0";
        JsonElement[] entries = [Release(stable), Release(preview, prerelease: true),
            Release("v1.27.1.0", name: "WT Beta"), Release("v2.0.1.0")];
        foreach (var (lower, upper) in new[] { ("1.0.0", preview), (preview, "v2"), (stable, "1.26.x"), (stable, "1.27") })
        {
            var result = Run([Wt, "--list", lower, upper], _ => entries);
            Equal(1, result.Code);
            Equal("", result.Out);
            Contains("no matching published stable release", result.Error);
            Contains(lower == preview ? lower : upper, result.Error);
        }
    }

    private static void SeriesFloor()
    {
        string[] expected = ["v1.0.1401.0", "v1.0.1811.0", "v1.9.9.0", "v1.25.2733.0", "v1.25.3131.0"];
        var entries = expected.Reverse().Select(t => Release(t)).Concat([Release("v0.11.1333.0"),
            Release("v1.26.1.0"), Release("v1.250.1.0"), Release("v1.25.4000.0", draft: true),
            Release("v1.17.1023", prerelease: true)]);
        var catalog = new ReleaseCatalog(Wt, entries);
        foreach (var (lower, upper) in new[] { ("v1.0.0", expected[^1]), ("1.0.0", "1.25.x"), ("v1.0.0", "v1.25.x") })
        {
            var range = catalog.Interval(lower, upper);
            Equal("v1.0.0", range.Start);
            Tags(range.Rows, expected);
        }
    }

    private static void ListWithoutBodies()
    {
        var result = Run([Wt, "--list", "1.0.0", "1.25.x"], _ => [Release("v1.25.3131.0", body: null),
            Release("v1.0.1401.0"), Release("v1.25.4000.0", prerelease: true, body: null)]);
        Equal(0, result.Code);
        Equal($"v1.0.1401.0\t2026-07-01\tstable\thttps://github.com/{Wt}/releases/tag/v1.0.1401.0\n" +
            $"v1.25.3131.0\t2026-07-01\tstable\thttps://github.com/{Wt}/releases/tag/v1.25.3131.0\n",
            result.Out.ReplaceLineEndings("\n"));
    }

    private static void MissingBodies()
    {
        foreach (string? body in new string?[] { null, " \n", "\u001c\u001f" })
        {
            var result = Run([Wt, "v1.2.3.4", "v1.2.5.0"], _ => [Release("v1.2.3.4"),
                Release("v1.2.4.0"), Release("v1.2.5.0", body: body)]);
            Equal(1, result.Code);
            Equal("", result.Out);
            Contains($"missing release notes for https://github.com/{Wt}/releases/tag/v1.2.5.0", result.Error);
        }
    }

    private static void InterruptedFetch()
    {
        static IEnumerable<JsonElement> Interrupted(string repo)
        {
            yield return Release("v1.2.3.4");
            yield return Release("v1.2.4.0");
            throw new IOException("offline");
        }
        var result = Run([Wt, "v1.2.3.4", "v1.2.4.0"], Interrupted);
        Equal(1, result.Code);
        Equal("", result.Out);
        Contains("offline", result.Error);
    }

    private sealed class FixtureHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken token) => respond(request);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(respond(request));
    }

    private static void PaginatedRepository()
    {
        int page = 0;
        const string note = "## Changes\n* Café, <markup> and \"quotes\"";
        using var client = new HttpClient(new FixtureHandler(request =>
        {
            page++;
            Equal(HttpMethod.Get, request.Method);
            Equal($"https://api.github.com/repos/{Other}/releases?per_page=100&page={page}", request.RequestUri!.AbsoluteUri);
            Equal("TeBeCoTerm-release-plan", request.Headers.UserAgent.ToString());
            Equal("application/vnd.github+json", request.Headers.Accept.ToString());
            Equal("Bearer fixture-token", request.Headers.Authorization?.ToString());
            JsonElement[] releases = page switch
            {
                1 => [Release("1.10.0", body: note), Release("1.11.0-beta.1")],
                2 => [Release("1.9.0", body: note), Release("v1.8.0"), Release("1.12.0", draft: true)],
                _ => throw new Exception("Unexpected page")
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(releases), Encoding.UTF8, "application/json")
            };
            if (page == 1)
                response.Headers.Add("Link", "<next>; rel=\"next\"");
            return response;
        }));
        var result = Run([Other, "v1.8.0", "1.x"], repo => GitHubReleases.FetchReleases(repo, client, "fixture-token"));
        Equal(0, result.Code);
        Equal(2, page);
        Contains($"{Other} range (FROM, TO]: (v1.8.0, 1.10.0]", result.Error);
        using var json = JsonDocument.Parse(result.Out);
        Equal(2, json.RootElement.GetArrayLength());
        int i = 0;
        foreach (string tag in new[] { "1.9.0", "1.10.0" })
        {
            var row = json.RootElement[i++];
            Equal(tag, row.GetProperty("tag").GetString());
            Equal($"https://github.com/{Other}/releases/tag/{tag}", row.GetProperty("url").GetString());
            Equal(note, row.GetProperty("body").GetString());
            Equal(Published, row.GetProperty("published_at").GetString());
            Equal("stable", row.GetProperty("channel").GetString());
            Equal(5, row.EnumerateObject().Count());
        }
    }

    private static void NamedTags()
    {
        JsonElement[] entries = [Release("release/summer"), Release("release/winter", date: "2026-01-01T04:00:00Z"),
            Release("1.0.0", date: "2026-04-01T04:00:00Z"), Release("nightly", prerelease: true)];
        var catalog = new ReleaseCatalog(Other, entries);
        Tags(catalog.Interval("release/winter", "release/summer").Rows, "1.0.0", "release/summer");
        BadInterval(catalog, "release/winter", "1.x", "use an exact tag");
        int calls = 0;
        var result = Run([Other, "--list"], repo => { Equal(Other, repo); calls++; return entries; });
        Equal(1, calls);
        Equal(0, result.Code);
        Equal("", result.Error);
        Equal($"release/winter\t2026-01-01\tstable\thttps://github.com/{Other}/releases/tag/release%2Fwinter\n" +
            $"1.0.0\t2026-04-01\tstable\thttps://github.com/{Other}/releases/tag/1.0.0\n" +
            $"release/summer\t2026-07-01\tstable\thttps://github.com/{Other}/releases/tag/release%2Fsummer\n",
            result.Out.ReplaceLineEndings("\n"));
    }

    private static void InvalidArguments()
    {
        string[][] invalid = [[], ["--list"], ["https://github.com/acme/tool", "--list"], ["acme/..", "--list"],
            ["acme", "--list"], ["1.0.0", "1.x"], ["a/b/c", "--list"], [Other, "1.1.1", "--list"],
            [Other, "--create-backlog"], [Other, "--li"], [Other]];
        foreach (var args in invalid)
        {
            var result = Run(args, _ => throw new Exception("Invalid arguments must fail before fetching"));
            Equal(2, result.Code);
            Equal("", result.Out);
            Contains("usage:", result.Error);
        }
    }

    private static void ExcludedFloor()
    {
        var catalog = new ReleaseCatalog(Other, [Release("v1.0.0", prerelease: true), Release("1.0.1")]);
        foreach (string lower in new[] { "v1.0.0", "1.0.0" })
            BadInterval(catalog, lower, "1.0.1", "no matching published stable release");
    }

    private static void EqualNumericTags()
    {
        var catalog = new ReleaseCatalog(Other, [Release("1.2.0"), Release("v1.2.0"), Release("1.2.0.0")]);
        Tags(catalog.Rows, "1.2.0", "v1.2.0", "1.2.0.0");
        var range = catalog.Interval("1.0.0", "1.2.0");
        Equal("1.0.0", range.Start);
        Equal("1.2.0", range.End);
        Tags(range.Rows, "v1.2.0", "1.2.0.0", "1.2.0");
        BadInterval(catalog, "1.2.0", "v1.2.0", "must precede TO");
    }

    private static void NoStableReleases()
    {
        var result = Run([Wt, "--list"], _ => [Release("1904.29002"), Release("v1.2.0", draft: true)]);
        Equal(1, result.Code);
        Equal("", result.Out);
        Contains("no published stable releases", result.Error);
    }

    private static void MalformedPage()
    {
        using var client = new HttpClient(new FixtureHandler(request =>
        {
            Equal(null, request.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }));
        var result = Run([Wt, "--list"], repo => GitHubReleases.FetchReleases(repo, client, null));
        Equal(1, result.Code);
        Equal("", result.Out);
        Contains("expected a list of releases", result.Error);
    }

    private static void NamedTagTies()
    {
        // The last two tags have the opposite UTF-16 order to their code point order.
        string[] expected = ["release/A", "release/a", "release/\ue000", "release/😀"];
        var catalog = new ReleaseCatalog(Other, expected.Reverse().Select(t => Release(t)));
        Tags(catalog.Rows, expected);
        Tags(catalog.Interval(expected[1], expected[3]).Rows, expected[2], expected[3]);
        Equal($"https://github.com/{Other}/releases/tag/release%2F%F0%9F%98%80", catalog.Rows[^1].Url);
    }

    private static void Redirects()
    {
        foreach (bool sameOrigin in new[] { true, false })
        {
            int calls = 0;
            using var client = new HttpClient(new FixtureHandler(request =>
            {
                calls++;
                if (calls == 1)
                {
                    Equal("Bearer fixture-token", request.Headers.Authorization?.ToString());
                    var redirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                    redirect.Headers.Location = new Uri(sameOrigin
                        ? "https://api.github.com/repositories/123/releases"
                        : "https://example.invalid/releases");
                    return redirect;
                }
                Equal("https://api.github.com/repositories/123/releases", request.RequestUri!.AbsoluteUri);
                Equal(null, request.Headers.Authorization);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new[] { Release("1.0") }))
                };
            }));
            var result = Run([Other, "--list"], repo => GitHubReleases.FetchReleases(repo, client, "fixture-token"));
            if (sameOrigin)
            {
                Equal(2, calls);
                Equal(0, result.Code);
                Contains("1.0\t2026-07-01\tstable", result.Out);
            }
            else
            {
                Equal(1, calls);
                Equal(1, result.Code);
                Equal("", result.Out);
                Contains("301", result.Error);
            }
        }
    }

    private static void LaterPageError()
    {
        int calls = 0;
        using var client = new HttpClient(new FixtureHandler(_ =>
        {
            calls++;
            if (calls == 2)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new[] { Release("1.0.1"), Release("1.0.2") }))
            };
            response.Headers.Add("Link", "<next>; rel=\"next\"");
            return response;
        }));
        var result = Run([Other, "1.0.1", "1.0.2"], repo => GitHubReleases.FetchReleases(repo, client, null));
        Equal(2, calls);
        Equal(1, result.Code);
        Equal("", result.Out);
        Contains("503", result.Error);
    }

    private static void TransportTimeout()
    {
        using var client = new HttpClient(new FixtureHandler(_ => throw new TaskCanceledException()));
        var result = Run([Other, "--list"], repo => GitHubReleases.FetchReleases(repo, client, null));
        Equal(1, result.Code);
        Equal("", result.Out);
        Contains("timed out", result.Error);
    }

    private static void StableNameBoundaries()
    {
        foreach (var channel in new[] { "beta1", "release-candidate4", "pre releaſe", "tool_RC2" })
        {
            Equal(false, GitHubReleases.IsPublishedStable(Release("1.2.3", name: channel)));
            Equal(false, GitHubReleases.IsPublishedStable(Release(channel)));
        }
        foreach (var name in new[] { "Alphaville", "alphabet", "arc2", "Kbeta" })
            Equal(true, GitHubReleases.IsPublishedStable(Release("1.2.3", name: name)));
    }
}
