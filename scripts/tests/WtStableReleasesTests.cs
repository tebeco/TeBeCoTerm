#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=WtStableReleasesTests
#:include ../wt_stable_releases.cs

using System.Net;
using System.Text.Json;

internal static class WtStableReleasesTests
{
    private const string TagUrl = "https://github.com/microsoft/terminal/releases/tag/";
    private const string Pin = "v1.9.9.0";
    private const string Notice = "SwiftTerm v1.99.5\nTag: " + TagUrl + Pin + "\n";

    private static JsonElement Release(string tag, string name = "Windows Terminal", bool draft = false,
        bool prerelease = false, string published = "2026-07-01T04:00:00Z") =>
        JsonSerializer.SerializeToElement(new { tag_name = tag, name, draft, prerelease, published_at = published });

    private static (int Code, string Out, string Error) Invoke(string[] args, IEnumerable<JsonElement> releases,
        string? notice = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code = WtStableReleases.Run(args, () => notice ?? throw new Exception("Unexpected notice read"), repo =>
        {
            Equal("microsoft/terminal", repo);
            return releases;
        }, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected <{expected}>, got <{actual}>");
    }

    private static void Contains(string expected, string actual)
    {
        if (!actual.Contains(expected, StringComparison.Ordinal))
            throw new Exception($"Expected to find <{expected}> in <{actual}>");
    }

    private static void BaselineUsesOneUpstreamTag()
    {
        Equal(Pin, WtStableReleases.PinnedTag(Notice.Replace("\n", "\r\n", StringComparison.Ordinal)));
        foreach (var invalid in new[] { "SwiftTerm v1.99.5", Notice + Notice, "Tag: " + TagUrl + "v1.2.3",
                     "Tag: " + TagUrl + Pin + "-rc1", " Tag: " + TagUrl + Pin })
        {
            var result = Invoke([], [], invalid);
            Equal(1, result.Code);
            Equal("", result.Out);
            Contains("expected one Windows Terminal release Tag: URL", result.Error);
        }
    }

    private static void ReportFiltersSortsAndDeduplicates()
    {
        var result = Invoke([], [
            Release(Pin), Release("v1.9.8.0"), Release("v1.9.10.0"),
            Release("v1.10.1.0"), Release("v1.10.1.0", published: "2026-07-02T05:30:00Z"),
            Release("v1.11.0.1", draft: true), Release("v1.12.0.0", prerelease: true),
            Release("v1.13.0.0", "Windows Terminal Preview"), Release("v1.14.0.0", "Windows Terminal Canary"),
            Release("v2.0.0.0-rc1"), Release("2.0.0.0"), Release("v2.0.0"), Release("v2.0.0.0.1")
        ], Notice);
        Equal(0, result.Code);
        Equal("", result.Error);
        Equal($"TeBeCoTerm's Windows Terminal baseline: {Pin}\n" +
            "Newer stable releases (newest version first):\n" +
            $"- v1.10.1.0 (2026-07-02)  {TagUrl}v1.10.1.0\n" +
            $"- v1.9.10.0 (2026-07-01)  {TagUrl}v1.9.10.0" + Environment.NewLine, result.Out);
    }

    private static void SeriesAndExactLookupsUsePublishedStableTags()
    {
        JsonElement[] entries = [
            Release("v10.1.1.0"), Release("v1.250.99.0"), Release("v1.9.50.0"), Release("v1.1.9.0"),
            Release("v1.1.12.0"), Release("v1.25.9.0"), Release("v1.25.10.12"), Release("v1.25.10.9"),
            Release("v1.25.99.0", draft: true), Release("v1.25.30.0", prerelease: true),
            Release("v1.25.40.0", "Windows Terminal Preview")
        ];
        foreach (var (expected, selectors) in new (string, string[])[]
        {
            ("v1.250.99.0", ["1", "1.*", "1.x", "v1", "v1.*", "v1.x"]),
            ("v1.1.12.0", ["1.1", "1.1.*", "1.1.x", "v1.1", "v1.1.*", "v1.1.x"]),
            ("v1.25.10.12", ["1.25", "v1.25", "1.25.*", "v1.25.X"]),
            ("v1.25.9.0", ["1.25.9.0", "v1.25.9.0"])
        })
        {
            foreach (var selector in selectors)
            {
                var result = Invoke([selector], entries);
                Equal(0, result.Code);
                Equal("", result.Error);
                Equal($"- {expected} (2026-07-01)  {TagUrl}{expected}" + Environment.NewLine, result.Out);
            }
        }
    }

    private static void MissingSelectorMatchIsAnError()
    {
        var result = Invoke(["1.25.*"], [Release("v1.25.99.0", prerelease: true)]);
        Equal(1, result.Code);
        Equal("", result.Out);
        Contains("1.25.*", result.Error);
    }

    private static void NoUpdatesRequiresAPublishedPin()
    {
        var unchanged = Invoke([], [Release(Pin)], Notice);
        Equal(0, unchanged.Code);
        Equal("", unchanged.Error);
        Equal($"TeBeCoTerm's Windows Terminal baseline: {Pin}\nNo newer stable Windows Terminal releases." +
            Environment.NewLine, unchanged.Out);

        var missing = Invoke([], [], Notice);
        Equal(1, missing.Code);
        Equal("", missing.Out);
        Contains($"pinned release {Pin} was not found", missing.Error);
    }

    private static IEnumerable<JsonElement> FailingFetch(Exception exception)
    {
        yield return Release(Pin);
        throw exception;
    }

    private static void FetchFailuresSuppressPartialReports()
    {
        var offline = Invoke([], FailingFetch(new IOException("offline")), Notice);
        Equal(1, offline.Code);
        Equal("", offline.Out);
        Equal("Cannot list stable WT releases: offline" + Environment.NewLine, offline.Error);

        foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.NotFound })
        {
            var result = Invoke(["1"], FailingFetch(new HttpRequestException("failed", null, status)));
            Equal(1, result.Code);
            Equal("", result.Out);
            var hint = status == HttpStatusCode.NotFound ? "" : " If rate-limited, retry later or set GH_TOKEN.";
            Equal($"Cannot list stable WT releases: GitHub HTTP {(int)status}.{hint}" + Environment.NewLine, result.Error);
        }
    }

    private static void HelpAndExtraArgumentsNeedNoSource()
    {
        foreach (var option in new[] { "-h", "--h", "--he", "--hel", "--help" })
        {
            var help = Invoke([option], []);
            Equal(0, help.Code);
            Equal("", help.Error);
            Contains("VERSION", help.Out);
        }
        var invalid = Invoke(["1", "2"], []);
        Equal(2, invalid.Code);
        Equal("", invalid.Out);
        Contains("unrecognized arguments: 2", invalid.Error);
        var unknown = Invoke(["--other", "1", "extra"], []);
        Equal(2, unknown.Code);
        Equal("", unknown.Out);
        Contains("unrecognized arguments: --other extra", unknown.Error);
    }

    private static void PositionalSelectorsCanStartWithDash()
    {
        foreach (var args in new string[][] { ["-1"], ["-.5"], ["-"], ["--", "--help"] })
        {
            var missing = Invoke(args, []);
            Equal(1, missing.Code);
            Equal("", missing.Out);
            Contains($"no matching published stable release for '{args[^1]}'", missing.Error);
        }
    }

    internal static int Main(string[] args)
    {
        Action[] cases = [BaselineUsesOneUpstreamTag, ReportFiltersSortsAndDeduplicates,
            SeriesAndExactLookupsUsePublishedStableTags, MissingSelectorMatchIsAnError, NoUpdatesRequiresAPublishedPin,
            FetchFailuresSuppressPartialReports, HelpAndExtraArgumentsNeedNoSource, PositionalSelectorsCanStartWithDash];
        int failed = 0;
        foreach (var test in cases)
        {
            try { test(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{test.Method.Name}: {ex.Message}");
                failed++;
            }
        }
        Console.WriteLine($"Passed: {cases.Length - failed}, Failed: {failed}, Skipped: 0");
        return failed == 0 ? 0 : 1;
    }
}
