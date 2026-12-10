#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=ReleaseReportTests
#:include ../render_release_report.cs

using System.Text.Json.Nodes;
using Microsoft.VisualBasic.FileIO;

internal static class ReleaseReportTests
{
    private const string Release = "https://github.com/microsoft/terminal/releases/tag/";
    private const string Preview = Release + "v1.3.0.0";
    private const string Change = "https://github.com/microsoft/terminal/pull/42";
    private const string Fix = "Keep the <old> title.";
    private static readonly string[] Tags = ["v1.2.9.0", "v1.2.10.0", "v1.3.1.0"];

    public static int Main(string[] args)
    {
        Action<Fixture>[] tests = [
            ReleaseAndFeatureViewsGroupBackportsOnlyInPivot,
            RejectsIncompleteOrForeignInventory,
            RejectsInvalidReviewData,
            RejectsInvalidSourceUrls,
            OrdersAndComparesNamesUsingUnicodeCaseFolding,
            RejectsDuplicateFindingsAndUnusedFeatures,
            RendersReviewedReleasesWithoutFindings,
            MatchesNotesToReviewedRepository,
            EscapesTextAndSourcesInEachFormat,
            ReportsCliAndFileErrors,
        ];
        int failures = 0;
        foreach (var test in tests)
        {
            try
            {
                using var fixture = new Fixture();
                test(fixture);
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {error}");
            }
        }
        Console.WriteLine($"Passed: {tests.Length - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("release-report-");
        public string NotesFile => Path.Combine(root.FullName, "notes.json");
        public string ReviewFile => Path.Combine(root.FullName, "review.json");
        public string Output => Path.Combine(root.FullName, "out");
        public JsonArray Notes { get; } = new(Tags.Select(tag => (JsonNode)new JsonObject
        {
            ["tag"] = tag, ["channel"] = "stable", ["published_at"] = "2026-03-01T10:00:00Z",
            ["url"] = Release + tag, ["body"] = "Full notes.",
        }).ToArray());
        public JsonNode Review { get; } = JsonNode.Parse("""
            {
              "repository": "microsoft/terminal", "from": "v1.1.0", "to": "v1.3.1.0",
              "features": {"Title": "Set a title.", "Clipboard": "Copy and paste."},
              "releases": {
                "v1.2.9.0": [
                  {"feature":"Title", "kind":"fix", "text":"Keep the <old> title.",
                   "changes":["https://github.com/microsoft/terminal/pull/42"]}
                ],
                "v1.2.10.0": [],
                "v1.3.1.0": [
                  {"feature":"Title", "kind":"fix", "text":"Keep the <old> title.",
                   "supporting":["https://github.com/microsoft/terminal/releases/tag/v1.3.0.0"]},
                  {"feature":"Clipboard", "kind":"breaking", "text":"Formerly accepted writes are rejected."},
                  {"feature":"Clipboard", "kind":"qualification", "text":"A paste fix is unconfirmed."}
                ]
              }
            }
            """)!;
        public JsonObject Releases => Review["releases"]!.AsObject();
        public JsonNode FirstFinding => Releases[Tags[0]]![0]!;

        public (int Code, string Stdout, string Stderr) Render()
        {
            File.WriteAllText(NotesFile, Notes.ToJsonString());
            File.WriteAllText(ReviewFile, Review.ToJsonString());
            return Invoke(NotesFile, ReviewFile, Output);
        }

        public string Read(string name) => File.ReadAllText(Path.Combine(Output, name));

        public List<Dictionary<string, string>> Rows(string name)
        {
            using var parser = new TextFieldParser(Path.Combine(Output, name + ".tsv"));
            parser.SetDelimiters("\t");
            parser.TrimWhiteSpace = false;
            var headers = parser.ReadFields()!;
            var rows = new List<Dictionary<string, string>>();
            while (!parser.EndOfData)
            {
                var fields = parser.ReadFields()!;
                Equal(headers.Length, fields.Length);
                rows.Add(headers.Zip(fields).ToDictionary(pair => pair.First, pair => pair.Second));
            }
            return rows;
        }

        public void Dispose() => root.Delete(recursive: true);
    }

    private static (int Code, string Stdout, string Stderr) Invoke(params string[] args)
    {
        var savedOut = Console.Out;
        var savedError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            int code = ReleaseReportRenderer.Main(args);
            return (code, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(savedOut);
            Console.SetError(savedError);
        }
    }

    private static void Equal<T>(T expected, T actual, string detail = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected <{expected}>, got <{actual}>. {detail}");
    }

    private static void Contains(string text, string expected, bool present = true)
    {
        Equal(present, text.Contains(expected, StringComparison.Ordinal), $"Searching for <{expected}> in <{text}>");
    }

    private static void ReleaseAndFeatureViewsGroupBackportsOnlyInPivot(Fixture f)
    {
        Directory.CreateDirectory(f.Output);
        File.WriteAllText(Path.Combine(f.Output, "local-comparison.md"), "Source review only.");
        var run = f.Render();
        Equal(0, run.Code, run.Stderr);
        Contains(run.Stdout, "3 stable releases in (v1.1.0, v1.3.1.0]; 2 named features.");
        var releases = f.Rows("releases");
        Equal(string.Join(" ", Tags), string.Join(" ", releases.Select(r => r["tag"])));
        Equal("None reported in these notes.", releases[1]["Upstream bug fixes"]);
        Contains(releases[0]["Upstream bug fixes"], Preview, present: false);
        Contains(releases[2]["Upstream bug fixes"], Preview);
        Contains(releases[0]["Upstream bug fixes"], Change);

        var names = f.Rows("feature-names");
        Equal("Clipboard Title", string.Join(" ", names.Select(r => r["feature_name"])));
        Equal("1", names[1]["Upstream bug fixes"]);
        Equal("0", names[1]["Feature details"]);
        Equal("1", names[0]["Breaking changes"]);
        Equal("1", names[0]["Known issues and qualifications"]);
        Equal("0", names[0]["Upstream bug fixes"]);
        var fixes = f.Rows("features")[1]["Upstream bug fixes"];
        Equal(1, fixes.Split(Fix, StringSplitOptions.None).Length - 1);
        Contains(fixes, Release + Tags[0]);
        Contains(fixes, Release + Tags[2]);
        var events = f.Rows("events");
        Equal($"{Tags[0]} {Tags[2]} {Tags[2]} {Tags[2]}", string.Join(" ", events.Select(r => r["stable_tag"])));
        Equal(Change, events[0]["upstream_changes"]);
        Equal(Preview, events[1]["supporting_release_notes"]);
        foreach (var view in new[] { "features", "releases" })
        {
            var html = f.Read(view + ".html");
            Contains(html, "Keep the &lt;old&gt; title.");
            Contains(html, "href=\"local-comparison.md\"");
            Contains(f.Read(view + ".md"), Change);
        }
    }

    private static void RejectsIncompleteOrForeignInventory(Fixture f)
    {
        f.Releases.Remove(Tags[1]);
        var missing = f.Render();
        Equal(1, missing.Code);
        Contains(missing.Stderr, "full stable inventory");
        f.Releases["v1.3.0.0"] = new JsonArray();
        var foreign = f.Render();
        Equal(1, foreign.Code);
        Contains(foreign.Stderr, "full stable inventory");
        Equal(false, Directory.Exists(f.Output));
    }

    private static void RejectsInvalidReviewData(Fixture f)
    {
        void CheckInvalid(JsonNode row, string key, JsonNode value)
        {
            var original = row[key];
            row[key] = value;
            var run = f.Render();
            Equal(1, run.Code, $"{key} = {value}");
            Contains(run.Stderr, "Cannot render release report");
            Equal(false, Directory.Exists(f.Output));
            row[key] = original;
        }
        CheckInvalid(f.Notes[0]!, "body", "");
        CheckInvalid(f.FirstFinding, "feature", "TYPO");
        CheckInvalid(f.FirstFinding, "kind", "maybe fixed");
        CheckInvalid(f.FirstFinding, "changes", new JsonArray("#42"));
        CheckInvalid(f.Review, "from", "1.x");
        CheckInvalid(f.Review, "to", "1.x");
    }

    private static void RejectsInvalidSourceUrls(Fixture f)
    {
        string[] invalidUrls = [
            "http://example.test/path", "javascript:fixture", "https://example.test/a b",
            " " + Change, Change + " ", "https://example.test/a\"b", @"https://example.test/a\b",
            "/relative/path", "https:///missing-host",
        ];
        foreach (var source in invalidUrls)
        {
            f.FirstFinding["supporting"] = new JsonArray(source);
            var run = f.Render();
            Equal(1, run.Code, source);
            Contains(run.Stderr, "HTTPS");
            Equal(false, Directory.Exists(f.Output));
        }
    }

    private static void OrdersAndComparesNamesUsingUnicodeCaseFolding(Fixture f)
    {
        void AddFeature(string name)
        {
            f.Review["features"]![name] = $"Description of {name}";
            f.Releases[Tags[1]]!.AsArray().Add(new JsonObject
            {
                ["feature"] = name, ["kind"] = "detail", ["text"] = "Reviewed finding.",
            });
        }
        AddFeature("Strassenzug");
        AddFeature("Straße");
        var sorted = f.Render();
        Equal(0, sorted.Code, sorted.Stderr);
        Equal("Clipboard Straße Strassenzug Title",
            string.Join(" ", f.Rows("feature-names").Select(row => row["feature_name"])));

        AddFeature("STRASSE");
        var collision = f.Render();
        Equal(1, collision.Code);
        Contains(collision.Stderr, "distinct");
    }

    private static void RejectsDuplicateFindingsAndUnusedFeatures(Fixture f)
    {
        var findings = f.Releases[Tags[0]]!.AsArray();
        findings.Add(f.FirstFinding.DeepClone());
        var duplicate = f.Render();
        Equal(1, duplicate.Code);
        Contains(duplicate.Stderr, "duplicate");
        Equal(false, Directory.Exists(f.Output));

        findings.RemoveAt(1);
        f.Review["features"]!["Unused"] = "A defined feature without a finding.";
        var unused = f.Render();
        Equal(1, unused.Code);
        Contains(unused.Stderr, "no versioned findings");
        Equal(false, Directory.Exists(f.Output));
    }

    private static void RendersReviewedReleasesWithoutFindings(Fixture f)
    {
        f.Review["features"] = new JsonObject();
        foreach (var tag in Tags)
            f.Releases[tag] = new JsonArray();
        var run = f.Render();
        Equal(0, run.Code, run.Stderr);
        Contains(run.Stdout, "3 stable releases in (v1.1.0, v1.3.1.0]; 0 named features.");
        var releases = f.Rows("releases");
        Equal(string.Join(" ", Tags), string.Join(" ", releases.Select(row => row["tag"])));
        foreach (var row in releases)
            Equal("None reported in these notes.", row["Features added or extended"]);
        foreach (var table in new[] { "features", "feature-names", "events" })
        {
            Contains(f.Read(table + ".tsv"), "feature_name\t");
            Equal(0, f.Rows(table).Count);
        }
    }

    private static void MatchesNotesToReviewedRepository(Fixture f)
    {
        const string repository = "example/editor";
        foreach (var note in f.Notes)
            note!["url"] = $"https://github.com/{repository}/releases/tag/{note["tag"]}";
        Equal(1, f.Render().Code);
        Equal(false, Directory.Exists(f.Output));
        f.Review["repository"] = repository;
        f.Review["from"] = "spring-release";
        var run = f.Render();
        Equal(0, run.Code, run.Stderr);
        foreach (var view in new[] { "features", "releases" })
        {
            foreach (var ext in new[] { "html", "md" })
            {
                var contents = f.Read($"{view}.{ext}");
                Contains(contents, $"{repository} by ");
                Contains(contents, "Windows Terminal by ", present: false);
                Contains(contents, "local-comparison.md", present: false);
            }
        }
    }

    private static void EscapesTextAndSourcesInEachFormat(Fixture f)
    {
        const string summary = "=A \"quoted\" [title] & <draft> *bold*";
        f.FirstFinding["text"] = summary;
        f.FirstFinding["kind"] = "detail";
        f.FirstFinding["changes"] = new JsonArray(Change + "?a=1&b=2");
        f.Releases[Tags[2]]![0]!["kind"] = "behavior";
        var run = f.Render();
        Equal(0, run.Code, run.Stderr);
        foreach (var view in new[] { "features", "releases" })
        {
            string html = f.Read(view + ".html");
            Contains(html, "=A &quot;quoted&quot; [title] &amp; &lt;draft&gt; *bold*");
            Contains(html, $"href=\"{Change}?a=1&amp;b=2\"");
            Contains(f.Read(view + ".md"), """=A "quoted" \[title\] &amp; &lt;draft&gt; \*bold\*""");
        }
        Equal("'" + summary, f.Rows("events")[0]["description"]);
        Contains(f.Rows("releases")[0]["Features added or extended"], summary);
        Equal("1", f.Rows("feature-names")[1]["Other behavior and defaults"]);
    }

    private static void ReportsCliAndFileErrors(Fixture f)
    {
        var help = Invoke("--help");
        Equal(0, help.Code);
        Contains(help.Stdout.ToLowerInvariant(), "usage");
        var missingArguments = Invoke();
        Equal(2, missingArguments.Code);
        Contains(missingArguments.Stderr.ToLowerInvariant(), "usage");
        var missingFile = Invoke(f.NotesFile, f.ReviewFile, f.Output);
        Equal(1, missingFile.Code);
        Contains(missingFile.Stderr, "Cannot render release report");
        File.WriteAllText(f.NotesFile, "[");
        File.WriteAllText(f.ReviewFile, f.Review.ToJsonString());
        var invalidJson = Invoke(f.NotesFile, f.ReviewFile, f.Output);
        Equal(1, invalidJson.Code);
        Contains(invalidJson.Stderr, "Cannot render release report");
        Equal(false, Directory.Exists(f.Output));
    }
}
