#!/usr/bin/env dotnet
#:property PublishAot=false
#:include GitHubReleases.cs

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class WtStableReleases
{
    private const string Releases = "https://github.com/" + GitHubReleases.WtRepo + "/releases";
    private const string TagPattern = @"v[0-9]+(?:\.[0-9]+){3}";
    private static readonly Regex StableTag = new(@"\A" + TagPattern + @"\z", RegexOptions.CultureInvariant);
    private static readonly Regex PinLine = new(@"^Tag:[ \t]+" + Regex.Escape(Releases) + "/tag/(" +
        TagPattern + @")[ \t]*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private const string Usage = "usage: wt_stable_releases.cs [-h] [VERSION]";

    internal static string PinnedTag(string notice)
    {
        var matches = PinLine.Matches(notice.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        if (matches.Count != 1)
            throw new InvalidDataException("expected one Windows Terminal release Tag: URL in Notices/Upstream.txt");
        return matches[0].Groups[1].Value;
    }

    private static Dictionary<string, string> StableDates(IEnumerable<JsonElement> releases)
    {
        var dates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var release in releases)
        {
            string tag = GitHubReleases.RequiredString(release, "tag_name");
            if (!StableTag.IsMatch(tag) || !GitHubReleases.IsPublishedStable(release))
                continue;
            string published = GitHubReleases.RequiredString(release, "published_at");
            dates[tag] = published[..Math.Min(published.Length, 10)];
        }
        return dates;
    }

    private static string ReleaseLine(string tag, string date) => $"- {tag} ({date})  {Releases}/tag/{tag}";

    internal static string Report(string pin, IEnumerable<JsonElement> releases)
    {
        var dates = StableDates(releases);
        if (!dates.ContainsKey(pin))
            throw new InvalidDataException($"pinned release {pin} was not found among published stable WT releases");

        var versionOrder = Comparer<string>.Create((left, right) => GitHubReleases.CompareVersions(left, right));
        var newer = dates.Keys.Where(tag => versionOrder.Compare(tag, pin) > 0).OrderDescending(versionOrder).ToList();
        var lines = new List<string> { $"TeBeCoTerm's Windows Terminal baseline: {pin}" };
        if (newer.Count == 0)
            lines.Add("No newer stable Windows Terminal releases.");
        else
        {
            lines.Add("Newer stable releases (newest version first):");
            lines.AddRange(newer.Select(tag => ReleaseLine(tag, dates[tag])));
        }
        return string.Join('\n', lines);
    }

    private static string ReadNotice()
    {
        var scriptDirectory = (string)AppContext.GetData("EntryPointFileDirectoryPath")!;
        var notice = Path.Combine(scriptDirectory, "..", "Notices", "Upstream.txt");
        return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(notice));
    }

    internal static int Main(string[] args) =>
        Run(args, ReadNotice, GitHubReleases.FetchReleases, Console.Out, Console.Error);

    internal static int Run(string[] args, Func<string> readNotice, Func<string, IEnumerable<JsonElement>> fetch,
        TextWriter output, TextWriter error)
    {
        string? selector = null;
        bool positionalOnly = false;
        var unrecognized = new List<string>();
        foreach (string arg in args)
        {
            if (!positionalOnly && arg == "--")
            {
                positionalOnly = true;
                continue;
            }
            if (!positionalOnly && arg is "-h" or "--h" or "--he" or "--hel" or "--help")
            {
                output.WriteLine(Usage);
                output.WriteLine("""

                    List stable WT releases newer than TeBeCoTerm's upstream pin, or look up a
                    stable release.

                    positional arguments:
                      VERSION     look up an exact stable tag or the latest in a series (e.g. 1,
                                  v1.x, 1.1, v1.1.*)

                    options:
                      -h, --help  show this help message and exit
                    """);
                return 0;
            }
            if ((!positionalOnly && ReleaseCommandLine.IsOption(arg)) || selector is not null)
                unrecognized.Add(arg);
            else
                selector = arg;
        }
        if (unrecognized.Count != 0)
        {
            error.WriteLine(Usage);
            error.WriteLine($"wt_stable_releases.cs: error: unrecognized arguments: {string.Join(' ', unrecognized)}");
            return 2;
        }

        try
        {
            if (selector is null)
            {
                string pin = PinnedTag(readNotice());
                output.WriteLine(Report(pin, fetch(GitHubReleases.WtRepo)));
            }
            else
            {
                var stable = StableDates(fetch(GitHubReleases.WtRepo));
                string tag = GitHubReleases.ResolveTag(selector, stable.Keys);
                output.WriteLine(ReleaseLine(tag, stable[tag]));
            }
            return 0;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status)
        {
            string hint = (int)status is 403 or 429 ? " If rate-limited, retry later or set GH_TOKEN." : "";
            error.WriteLine($"Cannot list stable WT releases: GitHub HTTP {(int)status}.{hint}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or FormatException or InvalidOperationException or KeyNotFoundException or JsonException
            or HttpRequestException)
        {
            error.WriteLine($"Cannot list stable WT releases: {ex.Message}");
        }
        return 1;
    }
}
