#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=ReleasePickerTests
#:include ../release_picker.cs

using System.Text.Json;

internal static class ReleasePickerTests
{
    private const string Wt = "microsoft/terminal";
    private const string July = "2026-07-01T04:00:00Z";
    private static readonly JsonElement[] Releases =
    [
        Release("v1.20.8.0"), Release("v2.3.120.0"), Release("v2.3.20"), Release("v10.0.0.0"),
        Release("v3.20.0.0", draft: true), Release("v2.3.20"), Release("v2.3.201", prerelease: true),
        Release("v4.20.0.0", name: "WT Preview"), Release("1904.29002", name: "Color Tool")
    ];

    public static int Main(string[] args)
    {
        Action[] tests = [ListFiltersTags, UnicodeLiteralSearch, ListArgumentForms, SeriesMatchesComponents, FilterBackspaceAndArrows,
            ScrollDownAndUp, StrictlyNewerEnd, CancelEitherPrompt, InsufficientCatalog,
            ResizeSmallScreen, RedirectedInput, ReadOnlyInvocations, RejectInvalidOptions];
        int failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{test.Method.Name}: {ex.Message}");
                failures++;
            }
        }
        Console.WriteLine($"Passed: {tests.Length - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }

    private static JsonElement Release(string tag, bool draft = false, bool prerelease = false,
        string? name = null, string published = July) =>
        JsonSerializer.SerializeToElement(new { tag_name = tag, draft, prerelease, name, published_at = published });

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected '{expected}', got '{actual}'.");
    }

    private static void Contains(string text, string expected)
    {
        if (!text.Contains(expected, StringComparison.Ordinal))
            throw new Exception($"'{expected}' missing from '{text}'.");
    }

    // Arrow glyphs script navigation, and ↔ simulates a resize before the next key.
    private sealed class Screen(string keys, int height = 5) : IReleasePickerScreen
    {
        private readonly Queue<char> keysToRead = new(keys);
        public (int Width, int Height) Size { get; private set; } = (80, height);
        public List<string[]> Frames { get; } = [];
        public void Draw(IEnumerable<string> lines, int width) => Frames.Add(lines.ToArray());

        public ConsoleKeyInfo? ReadKey((int Width, int Height) size)
        {
            char key = keysToRead.Dequeue();
            if (key == '↔')
            {
                Size = (80, 5);
                return null;
            }
            var code = key switch
            {
                '↓' => ConsoleKey.DownArrow,
                '↑' => ConsoleKey.UpArrow,
                '\r' => ConsoleKey.Enter,
                '\x1b' => ConsoleKey.Escape,
                '\b' or '\x7f' => ConsoleKey.Backspace,
                '\x03' => ConsoleKey.C,
                _ => ConsoleKey.NoName
            };
            return new ConsoleKeyInfo(key, code, false, false, key == '\x03');
        }
    }

    private static (int Exit, string Out, string Error) Run(string[] args, IEnumerable<JsonElement> releases,
        Screen? screen = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int calls = 0;
        var exit = ReleasePicker.Run(args, repo =>
        {
            Equal(args[0], repo);
            calls++;
            return releases;
        }, screen != null, catalog => ReleasePicker.PickRange(
            screen ?? throw new Exception("Listing opened the interactive picker."), catalog), output, error);
        Equal(1, calls);
        return (exit, output.ToString(), error.ToString());
    }

    private static void ListFiltersTags()
    {
        var result = Run([Wt, "--list", ".20"], Releases);
        Equal(0, result.Exit);
        Equal("", result.Error);
        Equal($"v2.3.20             stable      2026-07-01{Environment.NewLine}" +
              $"v1.20.8.0           stable      2026-07-01{Environment.NewLine}", result.Out);
        Equal($"No matching published stable releases for {Wt}.{Environment.NewLine}",
            Run([Wt, "--list=absent"], Releases).Out);
        var mixed = Run(["Example/Another", "--list", "SPR"], [Release("spring"), Release("v1.0")]);
        Contains(mixed.Out, "spring");
    }

    private static void SeriesMatchesComponents()
    {
        var tags = new[] { "v1.25.9.0", "v1.250.1.0", "v11.25.50.0", "v1.25.10.0",
            "v1.25.10", "v1.1.10.0", "v1.10.2.0", "v10.1.1.0", "v11.0.0.0" };
        var rows = new ReleaseCatalog(Wt, tags.Select(tag => Release(tag))).Rows.Reverse().ToArray();
        foreach (string query in new[] { "1.25", "v1.25.*", "1", "1.*", "1.x", "v1", "v1.*", "v1.x" })
        {
            string expected = query.Contains("25", StringComparison.Ordinal)
                ? "v1.25.10.0 v1.25.10 v1.25.9.0"
                : "v1.250.1.0 v1.25.10.0 v1.25.10 v1.25.9.0 v1.10.2.0 v1.1.10.0";
            Equal(expected, string.Join(" ", ReleasePicker.Matching(rows, query).Select(r => r.Tag)));
            Equal(expected.Split(' ')[0], ReleasePicker.Choose(new Screen(query + "\r"), "Select", rows));
        }
    }

    private static void UnicodeLiteralSearch()
    {
        const string repo = "Example/Another";
        foreach (var (tag, query) in new[] { ("Straße", "STRASSE"), ("İstanbul", "i\u0307s"),
                     ("Ὀδυσσεύς", "ΣΣΕΎΣ"), ("Aﬃn", "affi"), ("xᾀ", "ἀι") })
        {
            var result = Run([repo, "--list", query], [Release(tag)]);
            Equal(0, result.Exit);
            Contains(result.Out, tag);
        }
        Equal($"No matching published stable releases for {repo}.{Environment.NewLine}",
            Run([repo, "--list", "e"], [Release("é")]).Out);
        Equal("📦".PadRight(19) + "  stable      2026-07-01" + Environment.NewLine,
            Run([repo, "--list"], [Release("📦")]).Out);
    }

    private static void ListArgumentForms()
    {
        const string repo = "Example/Another";
        foreach (string query in new[] { "-", "-1", "-.5" })
            Contains(Run([repo, "--list", query], [Release($"release{query}")]).Out, $"release{query}");
        using var output = new StringWriter();
        int exit = ReleasePicker.Run(["--list=", "--", repo], _ => Releases, false,
            _ => throw new Exception("Listing opened the interactive picker."), output, TextWriter.Null);
        Equal(0, exit);
        Contains(output.ToString(), "v2.3.20");
    }

    private static void FilterBackspaceAndArrows()
    {
        var screen = new Screen(".20x\r\x7f↓\r.20\r");
        var range = ReleasePicker.PickRange(screen, new ReleaseCatalog(Wt, Releases));
        Equal(("v1.20.8.0", "v2.3.20"), range);
        Equal(true, screen.Frames.Any(f => f.Contains(
            "No matching versions. Backspace to broaden the search.", StringComparer.Ordinal)));
    }

    private static void ScrollDownAndUp()
    {
        var rows = new ReleaseCatalog(Wt, Releases).Rows.Reverse().ToArray();
        var screen = new Screen("↓↓↓↑\r");
        Equal("v2.3.20", ReleasePicker.Choose(screen, "Select", rows));
        Equal(5, screen.Frames[3].Length);
        Contains(screen.Frames[3][4], "> v1.20.8.0");
    }

    private static void StrictlyNewerEnd()
    {
        var catalog = new ReleaseCatalog(Wt, [.. Releases, Release("v2.3.20.0")]);
        var screen = new Screen("↓↓\r\r", 20);
        Equal(("v2.3.20", "v10.0.0.0"), ReleasePicker.PickRange(screen, catalog));
        static string VisibleTags(string[] frame) => string.Join(" ", frame.Skip(3)
            .Select(line => line[2..].Split(' ')[0]));
        Equal("v2.3.120.0 v2.3.20.0 v2.3.20 v1.20.8.0", VisibleTags(screen.Frames[0]));
        Equal("v10.0.0.0 v2.3.120.0", VisibleTags(screen.Frames[^1]));
    }

    private static void CancelEitherPrompt()
    {
        foreach (var keys in new[] { "\x1b", "\r\x1b", "\x03" })
        {
            var result = Run([Wt], Releases, new Screen(keys));
            Equal(130, result.Exit);
            Equal("", result.Out);
            Contains(result.Error, "Selection cancelled.");
        }
    }

    private static void InsufficientCatalog()
    {
        JsonElement[][] cases = [[], [Releases[0]], [Release("v1.0.0"), Release("v1.0.0.0")]];
        foreach (var releases in cases)
        {
            var result = Run([Wt], releases, new Screen(""));
            Equal(1, result.Exit);
            Equal("", result.Out);
            Contains(result.Error, "two distinct");
        }
    }

    private static void ResizeSmallScreen()
    {
        var screen = new Screen("\r↔\r", height: 2);
        Equal("v10.0.0.0", ReleasePicker.Choose(screen, "Select",
            new ReleaseCatalog(Wt, Releases).Rows.Reverse().ToArray()));
        Contains(screen.Frames[0][0], "Resize terminal");
        Equal(3, screen.Frames.Count);
    }

    private static void RedirectedInput()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = ReleasePicker.Run([Wt], _ => throw new Exception("Redirected input fetched releases."),
            false, _ => throw new Exception("Redirected input opened picker."), output, error);
        Equal(2, exit);
        Equal("", output.ToString());
        Contains(error.ToString(), "dotnet run --file scripts/release_picker.cs");
        Contains(error.ToString(), "--list");
    }

    private static void ReadOnlyInvocations()
    {
        const string repo = "Example/Another";
        var result = Run([repo], [Release("spring", published: "2026-04-01T00:00:00Z"), Release("fall")],
            new Screen("\r\r"));
        Equal(0, result.Exit);
        Equal($"Codex:       $release-plan {repo} spring fall{Environment.NewLine}" +
              $"Claude Code: /release plan {repo} spring fall{Environment.NewLine}", result.Out);
    }

    private static void RejectInvalidOptions()
    {
        foreach (var args in new string[][] { [], ["owner/.."], [Wt, "--lis"], [Wt, "--list", "a", "b"] })
        {
            using var error = new StringWriter();
            int exit = ReleasePicker.Run(args, _ => throw new Exception("Invalid CLI fetched releases."), false,
                _ => throw new Exception("Invalid CLI opened picker."), TextWriter.Null, error);
            Equal(2, exit);
            Contains(error.ToString(), "usage:");
        }
    }
}
