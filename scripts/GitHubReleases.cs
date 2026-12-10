
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class ReleaseCommandLine
{
    private static readonly Regex NegativeNumber = new(@"\A-(?:\d+|\d*\.\d+)\z", RegexOptions.CultureInvariant);

    // argparse accepts a lone dash, negative numbers and arguments containing spaces as positional values.
    internal static bool IsOption(string arg) => arg.Length > 1 && arg[0] == '-'
        && !arg.Contains(' ') && !NegativeNumber.IsMatch(arg);
}

internal static class GitHubReleases
{
    internal const string WtRepo = "microsoft/terminal";
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
    });

    private static readonly Regex RepositoryPattern = new(@"\A[A-Za-z0-9][A-Za-z0-9_-]*/[A-Za-z0-9_.-]+\z");
    private static readonly Regex NumericTag = new(@"\Av?[0-9]+(?:\.[0-9]+){0,3}\z");
    private static readonly Regex SeriesPattern = new(@"\Av?([0-9]+(?:\.[0-9]+)?)(?:\.[*xX])?\z");
    private static readonly Regex Nonstable = new(
        @"(?<![a-z])(?:pre[- ]?release|preview|canary|alpha|beta|release[- ]candidate|rc)\d*(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string Repository(string value)
    {
        if (!RepositoryPattern.IsMatch(value) || value.EndsWith("/.", StringComparison.Ordinal)
            || value.EndsWith("/..", StringComparison.Ordinal))
            throw new ArgumentException("expected a GitHub ORG/NAME such as microsoft/terminal");
        return value;
    }

    internal static IEnumerable<JsonElement> FetchReleases(string repo)
    {
        var token = Environment.GetEnvironmentVariable("GH_TOKEN");
        if (string.IsNullOrEmpty(token))
            token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        return FetchReleases(repo, Client, token);
    }

    internal static IEnumerable<JsonElement> FetchReleases(string repo, HttpClient client, string? token)
    {
        Repository(repo);
        for (long page = 1; ; page++)
        {
            var uri = new Uri($"https://api.github.com/repos/{repo}/releases?per_page=100&page={page.ToString(CultureInfo.InvariantCulture)}");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = GetPage(client, uri, token, timeout.Token);
            using var content = response.Content.ReadAsStream();
            using var document = JsonDocument.Parse(content);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new ArgumentException("unexpected GitHub response: expected a list of releases");
            foreach (var release in document.RootElement.EnumerateArray())
                yield return release.Clone();

            // Only the next relation matters. Construct the next request at the original API endpoint.
            if (!response.Headers.TryGetValues("Link", out var links)
                || !links.Any(link => link.Contains("rel=\"next\"", StringComparison.Ordinal)))
                yield break;
        }
    }

    private static HttpResponseMessage GetPage(HttpClient client, Uri uri, string? token, CancellationToken cancellation)
    {
        for (int redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("TeBeCoTerm-release-plan");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            if (redirects == 0 && !string.IsNullOrEmpty(token))
            {
                if (token.Any(char.IsControl))
                    throw new ArgumentException("invalid GitHub authorization token");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            HttpResponseMessage response;
            try
            {
                // Buffer the body under the same deadline as the headers.
                response = client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellation)
                    .GetAwaiter().GetResult();
            }
            catch (OperationCanceledException error)
            {
                throw new IOException("timed out", error);
            }
            if (response.IsSuccessStatusCode)
                return response;

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
                    && redirects < 10 && response.Headers.Location is { } location
                    && Uri.TryCreate(uri, location, out var next)
                    && next.Scheme == Uri.UriSchemeHttps && next.IsDefaultPort && next.UserInfo.Length == 0
                    && string.Equals(next.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
                {
                    uri = next;
                    continue;
                }
                throw new HttpRequestException($"HTTP Error {(int)response.StatusCode}: {response.ReasonPhrase}",
                    null, response.StatusCode);
            }
        }
    }

    internal static string RequiredString(JsonElement release, string key) =>
        RequiredProperty(release, key).GetString() ?? throw new ArgumentException($"expected a string for {key}");

    private static JsonElement RequiredProperty(JsonElement release, string key) =>
        release.TryGetProperty(key, out var value) ? value : throw new KeyNotFoundException(Repr(key));

    private static bool IsTruthy(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.False => false,
        JsonValueKind.String => value.GetString()!.Length != 0,
        JsonValueKind.Number => value.GetDouble() != 0,
        JsonValueKind.Array => value.GetArrayLength() != 0,
        JsonValueKind.Object => value.EnumerateObject().Any(),
        _ => true,
    };

    internal static bool IsPublishedStable(JsonElement release) =>
        !IsTruthy(RequiredProperty(release, "draft")) && !IsTruthy(RequiredProperty(release, "prerelease"))
        && !(release.TryGetProperty("name", out var name) && IsTruthy(name) && MentionsNonstable(name.GetString()!))
        && !MentionsNonstable(RequiredString(release, "tag_name"));

    // Python re.I includes these four Unicode letters in the case-insensitive ASCII alphabet.
    private static bool MentionsNonstable(string text) => Nonstable.IsMatch(
        text.Replace('İ', 'i').Replace('ı', 'i').Replace('ſ', 's').Replace('K', 'k'));

    internal static bool IsNumericTag(string tag) => NumericTag.IsMatch(tag);

    private static BigInteger[] VersionParts(string tag) =>
        (tag.StartsWith('v') ? tag[1..] : tag).Split('.')
            .Select(part => BigInteger.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();

    internal static int CompareVersions(string left, string right, bool pad = false)
    {
        var a = VersionParts(left);
        var b = VersionParts(right);
        var length = pad ? Math.Max(a.Length, b.Length) : Math.Min(a.Length, b.Length);
        for (int i = 0; i < length; i++)
        {
            var comparison = a.ElementAtOrDefault(i).CompareTo(b.ElementAtOrDefault(i));
            if (comparison != 0)
                return comparison;
        }
        return pad ? 0 : a.Length.CompareTo(b.Length);
    }

    internal static BigInteger[]? SeriesKey(string selector)
    {
        var match = SeriesPattern.Match(selector);
        return match.Success ? VersionParts(match.Groups[1].Value) : null;
    }

    internal static bool InSeries(string tag, BigInteger[] series) =>
        VersionParts(tag).AsSpan().StartsWith(series);

    internal static string ResolveTag(string selector, IEnumerable<string> tags)
    {
        var available = tags.ToHashSet(StringComparer.Ordinal);
        if (available.Contains(selector))
            return selector;
        if (SeriesKey(selector) is { } series)
        {
            var latest = available.Where(tag => InSeries(tag, series))
                .OrderDescending(Comparer<string>.Create((a, b) => CompareVersions(a, b)))
                .ThenByDescending(tag => tag, StringComparer.Ordinal).FirstOrDefault();
            if (latest != null)
                return latest;
        }
        else if (IsNumericTag(selector))
        {
            var alternate = selector.StartsWith('v') ? selector[1..] : "v" + selector;
            if (available.Contains(alternate))
                return alternate;
        }
        throw new ArgumentException($"no matching published stable release for {Repr(selector)}");
    }

    internal static string Repr(string value)
    {
        var quote = value.Contains('\'') && !value.Contains('"') ? '"' : '\'';
        var result = new StringBuilder().Append(quote);
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value == quote || rune.Value == '\\')
                result.Append('\\').Append(rune.ToString());
            else if (rune.Value is '\n' or '\r' or '\t')
                result.Append(rune.Value switch { '\n' => "\\n", '\r' => "\\r", _ => "\\t" });
            else if (rune.Value != ' ' && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse
                or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                result.Append(rune.Value switch { <= 0xff => $"\\x{rune.Value:x2}", <= 0xffff => $"\\u{rune.Value:x4}", _ => $"\\U{rune.Value:x8}" });
            else
                result.Append(rune.ToString());
        }
        return result.Append(quote).ToString();
    }
}
