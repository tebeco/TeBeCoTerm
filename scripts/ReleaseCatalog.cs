#:include GitHubReleases.cs

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed record ReleaseRow(string Tag, string Channel, string PublishedAt, string Url, string? Body);

internal sealed class ReleaseCatalog
{
    private static readonly Regex WtTag = new(@"\Av[0-9]+(?:\.[0-9]+){2,3}\z", RegexOptions.CultureInvariant);
    private static readonly Regex SeriesFloor = new(@"\Av?[0-9]+\.[0-9]+\.0\z", RegexOptions.CultureInvariant);
    private readonly Dictionary<string, ReleaseRow> tags = new(StringComparer.Ordinal);
    private readonly HashSet<string> excluded = new(StringComparer.Ordinal);
    private readonly string repo;
    private readonly bool isWindowsTerminal;
    private readonly bool numeric;

    internal IReadOnlyList<ReleaseRow> Rows { get; }

    internal ReleaseCatalog(string repo, IEnumerable<JsonElement> releases)
    {
        this.repo = repo;
        isWindowsTerminal = string.Equals(repo, GitHubReleases.WtRepo, StringComparison.OrdinalIgnoreCase);
        foreach (var release in releases)
        {
            string tag = GitHubReleases.RequiredString(release, "tag_name");
            if (isWindowsTerminal && !WtTag.IsMatch(tag))
                continue;
            if (!GitHubReleases.IsPublishedStable(release))
            {
                excluded.Add(tag);
                continue;
            }

            var body = release.TryGetProperty("body", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            tags[tag] = new(tag, "stable", GitHubReleases.RequiredString(release, "published_at"),
                $"https://github.com/{repo}/releases/tag/{Uri.EscapeDataString(tag)}", body);
        }

        numeric = tags.Keys.All(GitHubReleases.IsNumericTag);
        // Keep short versions before equivalent versions with an explicit revision.
        Rows = numeric
            ? tags.Values.OrderBy(r => r.Tag, Comparer<string>.Create((a, b) => GitHubReleases.CompareVersions(a, b)))
                .ThenBy(r => r.Tag, StringComparer.Ordinal).ToArray()
            : tags.Values.OrderBy(r => r.Tag, Comparer<string>.Create(CompareTags)).ToArray();
    }

    internal int CompareTags(string left, string right)
    {
        if (numeric)
            return GitHubReleases.CompareVersions(left, right, pad: true);

        int byDate = string.CompareOrdinal(tags[left].PublishedAt, tags[right].PublishedAt);
        return byDate != 0 ? byDate : CompareTagCodePoints(left, right);
    }

    // Python orders tag text by Unicode code point, including supplementary characters.
    private static int CompareTagCodePoints(string left, string right)
    {
        var a = left.EnumerateRunes();
        var b = right.EnumerateRunes();
        while (a.MoveNext())
        {
            if (!b.MoveNext())
                return 1;
            int comparison = a.Current.Value.CompareTo(b.Current.Value);
            if (comparison != 0)
                return comparison;
        }
        return b.MoveNext() ? -1 : 0;
    }

    private string Resolve(string selector, bool lower)
    {
        if (tags.ContainsKey(selector))
            return selector;
        string missing = $"no matching published stable release for {GitHubReleases.Repr(selector)}";
        if (excluded.Contains(selector))
            throw new ArgumentException(missing);
        if (!numeric)
            throw new ArgumentException($"{missing}; use an exact tag for {repo}");
        if (lower && SeriesFloor.IsMatch(selector))
        {
            string alternate = selector.StartsWith('v') ? selector[1..] : "v" + selector;
            if (tags.ContainsKey(alternate))
                return alternate;
            if (excluded.Contains(alternate))
                throw new ArgumentException(missing);
            return isWindowsTerminal ? "v" + selector.TrimStart('v') : selector;
        }
        return GitHubReleases.ResolveTag(selector, tags.Keys);
    }

    internal (string Start, string End, IReadOnlyList<ReleaseRow> Rows) Interval(string start, string end)
    {
        start = Resolve(start, lower: true);
        end = Resolve(end, lower: false);
        if (CompareTags(start, end) >= 0)
            throw new ArgumentException($"FROM ({start}) must precede TO ({end})");

        // Equivalent numeric spellings remain in the interval, with the selected TO last.
        var rows = Rows.Where(r => !string.Equals(r.Tag, end, StringComparison.Ordinal)
            && CompareTags(r.Tag, start) > 0 && CompareTags(r.Tag, end) <= 0).ToList();
        rows.Add(tags[end]);
        return (start, end, rows);
    }
}
