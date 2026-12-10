#!/usr/bin/env dotnet
#:property PublishAot=false

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class ReleaseReportRenderer
{
    private const string NoneReported = "None reported in these notes.";
    private const string Caveat = "FROM is excluded and can be an unpublished numeric boundary. Fixes are upstream reports, " +
        "not confirmed downstream defects. An empty category means none reported in these notes. " +
        "Backports count once per outcome in the feature view.";
    private static readonly (string Key, string Label)[] Categories = [
        ("detail", "Feature details"), ("fix", "Upstream bug fixes"), ("breaking", "Breaking changes"),
        ("behavior", "Other behavior and defaults"), ("qualification", "Known issues and qualifications"),
    ];
    private static readonly string[] EventHeaders = ["feature_name", "category", "description", "stable_tag",
        "published", "channel", "stable_release_notes", "supporting_release_notes", "upstream_changes"];
    private static readonly string[] FeatureHeaders = ["feature_name", "what_it_does"];
    private static readonly string[] ReleaseHeaders = ["tag", "published", "channel", "stable_release_notes"];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private sealed record Citation(string Label, string Url);
    private sealed record Outcome(string Feature, string Summary);
    private sealed record Row(string Name, string[] Metadata)
    {
        public readonly Dictionary<string, OrderedDictionary<Outcome, List<Citation>>> Cells = Categories.ToDictionary(
            category => category.Key, _ => new OrderedDictionary<Outcome, List<Citation>>(), StringComparer.Ordinal);
    }

    public static int Main(string[] args)
    {
        const string usage = "usage: render_release_report.cs [-h] notes review out";
        string[] names = ["notes", "review", "out"];
        var paths = new List<string>();
        var unknown = new List<string>();
        bool positionalOnly = false;
        foreach (var arg in args)
        {
            if (!positionalOnly && arg == "--")
                positionalOnly = true;
            else if (!positionalOnly && arg is "-h" or "--h" or "--he" or "--hel" or "--help")
            {
                Console.WriteLine(usage + "\n\nRender both release report views from a reviewed ledger. Offline; never files issues.\n" +
                    "\npositional arguments:\n  notes\n  review\n  out\n\noptions:\n  -h, --help  show this help message and exit");
                return 0;
            }
            else if (!positionalOnly && arg.Length > 1 && arg[0] == '-' && !Regex.IsMatch(arg, @"\A-(?:[0-9]+|[0-9]*\.[0-9]+)\z"))
                unknown.Add(arg);
            else
                paths.Add(arg);
        }
        if (paths.Count != names.Length || unknown.Count != 0)
        {
            string reason = paths.Count < names.Length
                ? "the following arguments are required: " + string.Join(", ", names.Skip(paths.Count))
                : "unrecognized arguments: " + string.Join(" ", unknown.Concat(paths.Skip(names.Length)));
            Console.Error.WriteLine(usage + "\nrender_release_report.cs: error: " + reason);
            return 2;
        }

        try
        {
            using var notes = ReadJson(paths[0]);
            using var review = ReadJson(paths[1]);
            Render(notes.RootElement, review.RootElement, paths[2]);
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
            FormatException or KeyNotFoundException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine("Cannot render release report: " + e.Message);
            return 1;
        }
    }

    private static JsonDocument ReadJson(string path) =>
        JsonDocument.Parse(StrictUtf8.GetString(File.ReadAllBytes(path)), new JsonDocumentOptions { MaxDepth = 1000 });

    private static string GetString(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new FormatException("expected a string");

    private static JsonElement Required(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) ? value : throw new FormatException($"'{key}'");

    private static string Field(JsonElement obj, string key) => GetString(Required(obj, key));

    private static Dictionary<string, JsonElement> Fields(JsonElement obj, string error)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            throw new FormatException(error);
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
            result[property.Name] = property.Value;
        return result;
    }

    private static bool WhiteSpace(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    private static string Text(string value)
    {
        // A single trailing line ending is allowed by splitlines(), then removed by strip().
        const string oneLine = @"\A[^\t\r\n\v\f\x1c-\x1e\x85\u2028\u2029]*(?:\r\n|[\r\n\v\f\x1c-\x1e\x85\u2028\u2029])?\z";
        int first = 0, end = value.Length;
        while (first < end && WhiteSpace(value[first])) first++;
        while (end > first && WhiteSpace(value[end - 1])) end--;
        if (first == end || !Regex.IsMatch(value, oneLine))
            throw new FormatException($"expected nonempty single-line text, got '{value}'");
        return value[first..end];
    }

    private static string SourceUrl(string value)
    {
        // Keep the original URL (including percent escapes and query order) for every export.
        // Validate the authority separately: parsing then re-serializing a Uri rewrites citations.
        Text(value);
        // URL splitting ignores leading C0 controls. The forbidden-character check still
        // examines the original string, as does the repository check for stable notes.
        int start = 0;
        while (start < value.Length && value[start] <= ' ') start++;
        var source = value.AsSpan(start);
        const string prefix = "https://";
        if (!source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !Ascii.IsValid(source[..prefix.Length]) ||
            value.Any(c => WhiteSpace(c) || c is '<' or '>' or '"' or '\\'))
            throw new FormatException($"expected a full HTTPS source URL: '{value}'");
        int authorityStart = start + prefix.Length;
        int end = value.IndexOfAny(['/', '?', '#'], authorityStart);
        var authority = value[authorityStart..(end < 0 ? value.Length : end)];
        if (authority.Length == 0)
            throw new FormatException($"expected a full HTTPS source URL: '{value}'");
        if (authority.Contains('[') || authority.Contains(']'))
        {
            var hostPort = authority[(authority.LastIndexOf('@') + 1)..];
            int close = hostPort.IndexOf(']');
            if (!hostPort.StartsWith('[') || close < 2 || (close + 1 < hostPort.Length && hostPort[close + 1] != ':'))
                throw new FormatException("Invalid IPv6 URL");
            string host = hostPort[1..close];
            if (!Regex.IsMatch(host, @"\Av[0-9a-fA-F]+\..+\z") &&
                (!IPAddress.TryParse(host, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6))
                throw new FormatException("Invalid IPv6 URL");
        }
        // A compatibility character in the authority must not normalize into a URL delimiter.
        if (!Ascii.IsValid(authority))
        {
            string hostText = authority.Replace("@", "").Replace(":", "");
            if (hostText.Normalize(NormalizationForm.FormKC).IndexOfAny(['/', '?', '#', '@', ':']) >= 0)
                throw new FormatException("invalid characters in URL authority");
        }
        return value;
    }

    private static string[] Sources(JsonElement entry, string key)
    {
        if (!entry.TryGetProperty(key, out var urls))
            return [];
        if (urls.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{key} must be a list of URLs");
        return urls.EnumerateArray().Select(value => SourceUrl(GetString(value))).ToArray();
    }

    // Feature names use Unicode default full case folding. Invariant Rune casing handles
    // simple pairs, but leaves out multi-character folds such as sharp S and ligatures.
    private static string FoldRune(Rune rune)
    {
        if (rune.Value == 0x0130) return "i\u0307";
        if (rune.Value == 0x0131) return "ı";
        Rune upper = Rune.ToUpperInvariant(rune);
        if (upper.Value is >= 0x13A0 and <= 0x13F5) return upper.ToString(); // Cherokee folds to uppercase.
        Rune lower = Rune.ToLowerInvariant(upper);
        return lower.Value switch
        {
            0x00DF => "ss",
            0x0149 or 0x01F0 or 0x0390 or 0x03B0 or 0x0587 or >= 0x1E96 and <= 0x1E9A or
            0x1F50 or 0x1F52 or 0x1F54 or 0x1F56 or 0x1FB6 or 0x1FC6 or 0x1FF6 or
            0x1FD2 or 0x1FD3 or 0x1FD6 or 0x1FD7 or 0x1FE2 or 0x1FE3 or 0x1FE4 or 0x1FE6 or 0x1FE7 or
            >= 0xFB00 and <= 0xFB06 or >= 0xFB13 and <= 0xFB17 => lower.ToString().Normalize(NormalizationForm.FormKD),
            >= 0x1F80 and <= 0x1F87 => (char)(lower.Value - 0x80) + "ι",
            >= 0x1F90 and <= 0x1F97 => (char)(lower.Value - 0x70) + "ι",
            >= 0x1FA0 and <= 0x1FA7 => (char)(lower.Value - 0x40) + "ι",
            0x1FB2 => "ὰι", 0x1FB3 => "αι", 0x1FB4 => "άι", 0x1FB7 => "α\u0342ι",
            0x1FC2 => "ὴι", 0x1FC3 => "ηι", 0x1FC4 => "ήι", 0x1FC7 => "η\u0342ι",
            0x1FF2 => "ὼι", 0x1FF3 => "ωι", 0x1FF4 => "ώι", 0x1FF7 => "ω\u0342ι",
            _ => lower.ToString(),
        };
    }

    private static List<Row> FeatureIndex(Dictionary<string, JsonElement> definitions)
    {
        // UTF-8 ordinal ordering compares Unicode scalar values, including supplementary characters.
        var byScalar = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));
        var sorted = definitions.Keys.Select(name => (Name: name,
            Key: Encoding.UTF8.GetBytes(string.Concat(name.EnumerateRunes().Select(FoldRune)))))
            .OrderBy(item => item.Key, byScalar);
        var features = new List<Row>();
        byte[]? previous = null;
        foreach (var (name, key) in sorted)
        {
            if (previous != null && previous.AsSpan().SequenceEqual(key))
                throw new FormatException("canonical feature names must be distinct, ignoring case");
            features.Add(new Row(name, [Text(name), Text(GetString(definitions[name]))]));
            previous = key;
        }
        return features;
    }

    private static void Render(JsonElement notes, JsonElement review, string output)
    {
        var inventory = notes.EnumerateArray().ToArray();
        var tags = inventory.Select(note => Field(note, "tag")).ToArray();
        var reviewed = Fields(Required(review, "releases"), "releases must map reviewed stable tags to lists of findings");
        var expected = tags.ToHashSet(StringComparer.Ordinal);
        if (tags.Length == 0 || expected.Count != tags.Length || !expected.SetEquals(reviewed.Keys))
        {
            static string TagList(IEnumerable<string> values) =>
                "[" + string.Join(", ", values.Order(StringComparer.Ordinal).Select(t => $"'{t}'")) + "]";
            throw new FormatException("review must match the full stable inventory; missing=" +
                TagList(expected.Except(reviewed.Keys, StringComparer.Ordinal)) + ", extra=" +
                TagList(reviewed.Keys.Except(expected, StringComparer.Ordinal)));
        }
        string from = Text(Field(review, "from"));
        string to = Field(review, "to");
        if (Regex.IsMatch(from, @"\Av?[0-9]+(?:\.[0-9]+)?\.[xX*]\z"))
            throw new FormatException("review.from must be a resolved tag or numeric boundary, not a series");
        if (to != tags[^1])
            throw new FormatException("review.to must be the resolved final tag of the notes inventory");

        string repo = Field(review, "repository");
        var features = FeatureIndex(Fields(Required(review, "features"), "features must map canonical names to definitions"));
        var byName = features.ToDictionary(row => row.Name, StringComparer.Ordinal);
        var releases = new List<Row>();
        var events = new List<string[]>();
        foreach (var note in inventory)
        {
            string tag = Field(note, "tag");
            string date = string.Concat(Field(note, "published_at").EnumerateRunes().Take(10));
            string stableUrl = SourceUrl(Field(note, "url"));
            if (!stableUrl.StartsWith($"https://github.com/{repo}/releases/tag/", StringComparison.Ordinal))
                throw new FormatException("release notes must come from the reviewed repository");
            if (Field(note, "channel") != "stable" || !note.TryGetProperty("body", out var body) ||
                body.ValueKind != JsonValueKind.String || GetString(body).All(WhiteSpace))
                throw new FormatException($"{tag}: expected full published stable notes");
            var release = new Row(tag, [tag, date, "stable", stableUrl]);
            releases.Add(release);
            if (reviewed[tag].ValueKind != JsonValueKind.Array)
                throw new FormatException($"{tag}: expected a list of reviewed findings (possibly empty)");
            foreach (var entry in reviewed[tag].EnumerateArray())
            {
                string name = Field(entry, "feature");
                string kind = Field(entry, "kind");
                string summary = Text(Field(entry, "text"));
                if (!byName.TryGetValue(name, out var feature) || !release.Cells.TryGetValue(kind, out var releaseCell))
                    throw new FormatException($"{tag}: unknown feature or category: '{name}', '{kind}'");
                var supporting = Sources(entry, "supporting");
                var changes = Sources(entry, "changes");
                List<Citation> citations = [new(tag, stableUrl)];
                citations.AddRange(supporting.Select(u => new Citation("supporting notes", u)));
                citations.AddRange(changes.Select(u => new Citation("upstream change", u)));
                if (!releaseCell.TryAdd(new Outcome(name, summary), citations))
                    throw new FormatException($"{tag}: duplicate {kind} for {name}; combine its sources");
                var featureCell = feature.Cells[kind];
                var outcome = new Outcome("", summary);
                if (!featureCell.TryGetValue(outcome, out var occurrences))
                    featureCell.Add(outcome, occurrences = []);
                occurrences.AddRange(citations);
                events.Add([name, Categories.First(c => c.Key == kind).Label, summary, tag, date, "stable", stableUrl,
                    string.Join(' ', supporting), string.Join(' ', changes)]);
            }
        }
        if (features.Any(feature => feature.Cells.Values.All(cell => cell.Count == 0)))
            throw new FormatException("feature index contains names with no versioned findings");

        string caption = FormattableString.Invariant($"{releases.Count} stable releases in ({from}, {to}]; {features.Count} named features.");
        // pathlib drops redundant separators and "." components in the printed report paths.
        string root = Path.GetPathRoot(output) ?? "";
        var segments = output[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        output = Path.Combine([root, .. segments.Where(part => part != ".")]);
        Directory.CreateDirectory(output.Length == 0 ? "." : output);
        bool hasLocal = File.Exists(Path.Combine(output, "local-comparison.md"));
        WriteView(output, true, releases, caption, hasLocal, repo);
        WriteView(output, false, features, caption, hasLocal, repo);
        WriteTsv(Path.Combine(output, "feature-names.tsv"), FeatureHeaders.Concat(Categories.Select(c => c.Label)),
            features.Select(f => f.Metadata.Concat(Categories.Select(c => f.Cells[c.Key].Count.ToString(CultureInfo.InvariantCulture)))));
        WriteTsv(Path.Combine(output, "events.tsv"), EventHeaders, events);
        Console.WriteLine(caption);
        Console.WriteLine($"Reports: {Path.Combine(output, "releases.html")} and {Path.Combine(output, "features.html")}");
    }

    private static void WriteTsv(string path, IEnumerable<string> headers, IEnumerable<IEnumerable<string>> rows)
    {
        static string Cell(string value)
        {
            if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
                value = "'" + value;
            if (value.IndexOfAny(['\t', '\n', '"']) >= 0)
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }
        using var writer = new StreamWriter(path) { NewLine = "\n" };
        writer.WriteLine(string.Join('\t', headers));
        foreach (var row in rows)
            writer.WriteLine(string.Join('\t', row.Select(Cell)));
    }

    private static string EscapeText(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Html(string s) => EscapeText(s).Replace("\"", "&quot;").Replace("'", "&#x27;");
    private static string Markdown(string s) => Regex.Replace(EscapeText(s), @"([\\`*_\[\]#|~])", @"\$1");

    private static string Content(KeyValuePair<Outcome, List<Citation>> entry, Func<string, string> quote,
        Func<string, string, string> link)
    {
        var outcome = entry.Key;
        string text = outcome.Feature.Length == 0 ? outcome.Summary : $"{outcome.Feature}: {outcome.Summary}";
        return quote(text) + " — " + string.Join(" · ", entry.Value.Select(c => link(c.Label, c.Url)));
    }

    private static void WriteView(string output, bool byTag, List<Row> rows, string caption, bool hasLocal, string repo)
    {
        string view = byTag ? "releases" : "features";
        string other = byTag ? "features" : "releases";
        string title = repo + (byTag ? " by stable release" : " by feature");
        var labels = Categories.Select(c => byTag && c.Key == "detail" ? "Features added or extended" : c.Label).ToArray();
        var headers = (byTag ? ReleaseHeaders : FeatureHeaders).Concat(labels);
        string TabularCell(Row row, string kind)
        {
            var entries = row.Cells[kind];
            return entries.Count == 0 ? NoneReported :
                string.Join(" • ", entries.Select(e => Content(e, s => s, (label, url) => $"{label}: {url}")));
        }
        WriteTsv(Path.Combine(output, view + ".tsv"), headers,
            rows.Select(row => row.Metadata.Concat(Categories.Select(c => TabularCell(row, c.Key)))));

        foreach (string ext in new[] { "html", "md" })
        {
            bool html = ext == "html";
            Func<string, string> quote = html ? Html : Markdown;
            string Link(string label, string url) => html ?
                $"<a href=\"{Html(url)}\">{quote(label)}</a>" : $"[{quote(label)}](<{url}>)";
            List<string> links = [Link($"By {other}", $"{other}.{ext}"), Link("This table (TSV)", view + ".tsv"),
                Link("Feature names", "feature-names.tsv"), Link("Versioned events", "events.tsv")];
            if (hasLocal)
                links.Add(Link("TeBeCoTerm comparison", "local-comparison.md"));
            string nav = string.Join(" · ", links);
            string index = string.Join(" · ", rows.Select((row, i) => Link(row.Name, $"#entry-{i + 1}")));
            List<string> parts = html ? [
                "<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">",
                $"<title>{quote(title)}</title><style>body{{font:1rem/1.5 system-ui;max-width:76rem;margin:auto;padding:1rem}} h2{{border-top:1px solid;padding-top:1rem}}</style>",
                $"<h1>{quote(title)}</h1>", $"<p>{quote(caption)}</p><p>{Caveat}</p><nav>{nav}</nav><p>{index}</p>",
            ] : [$"# {quote(title)}", quote(caption), Caveat, nav, index];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                string heading = byTag ? Link(row.Name, row.Metadata[3]) : quote(row.Name);
                string sub = quote(byTag ? $"{row.Metadata[1]} · {row.Metadata[2]}" : row.Metadata[1]);
                if (html)
                    parts.AddRange([$"<h2 id=\"entry-{i + 1}\">{heading}</h2>", $"<p>{sub}</p>"]);
                else
                    parts.AddRange([$"<a id=\"entry-{i + 1}\"></a>", $"## {heading}", sub]);
                for (int j = 0; j < Categories.Length; j++)
                {
                    parts.Add(html ? $"<h3>{labels[j]}</h3>" : $"### {labels[j]}");
                    var entries = row.Cells[Categories[j].Key];
                    var items = entries.Select(e => Content(e, quote, Link));
                    if (entries.Count == 0)
                        parts.Add(html ? $"<p>{NoneReported}</p>" : NoneReported);
                    else if (html)
                        parts.Add("<ul>" + string.Concat(items.Select(s => $"<li>{s}</li>")) + "</ul>");
                    else
                        parts.Add(string.Join('\n', items.Select(s => "- " + s)));
                }
            }
            string document = string.Join("\n\n", parts) + "\n";
            File.WriteAllText(Path.Combine(output, $"{view}.{ext}"), document.Replace("\n", Environment.NewLine));
        }
    }
}
