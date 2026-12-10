#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ReleaseCatalog.cs

using System.Text;
using System.Text.Json;

internal static class ReleasePicker
{
    private const string Usage = "usage: release_picker.cs [-h] [--list [TEXT]] ORG/NAME";
    private const string KeyGuide = "Up/Down: move   Enter: select   Type/Backspace: filter   Esc: cancel";

    public static int Main(string[] args) =>
        Run(args, GitHubReleases.FetchReleases, !Console.IsInputRedirected && !Console.IsOutputRedirected,
            PickInConsole, Console.Out, Console.Error);

    internal static int Run(string[] args, Func<string, IEnumerable<JsonElement>> fetch, bool interactive,
        Func<ReleaseCatalog, (string Start, string End)?> pick, TextWriter output, TextWriter error)
    {
        string repo;
        string? query;
        try
        {
            if (args.TakeWhile(arg => arg != "--").Any(arg => arg is "-h" or "--help"))
            {
                output.WriteLine(Usage);
                output.WriteLine("""

                    Pick stable FROM and TO releases in a terminal and print the release-planning
                    skill invocation.

                    positional arguments:
                      ORG/NAME       GitHub repository to read

                    options:
                      -h, --help     show this help message and exit
                      --list [TEXT]  list a major or major.minor series (e.g. v1.x or 1.1.*), or
                                     search for literal text
                    """);
                return 0;
            }
            (repo, query) = ParseArguments(args);
        }
        catch (ArgumentException ex)
        {
            error.WriteLine(Usage);
            error.WriteLine($"release_picker.cs: error: {ex.Message}");
            return 2;
        }

        if (query is null)
        {
            if (!interactive)
            {
                error.WriteLine($"Open 'make release-plan REPO={repo}' in your terminal, list versions with " +
                    $"'dotnet run --file scripts/release_picker.cs -- {repo} --list [TEXT]', or pass FROM TO " +
                    $"directly to /release plan {repo}.");
                return 2;
            }
            error.WriteLine($"Fetching stable releases from {repo}...");
            error.Flush();
        }
        try
        {
            var catalog = new ReleaseCatalog(repo, fetch(repo));
            if (query is not null)
            {
                var matches = Matching(catalog.Rows.Reverse(), query);
                if (matches.Count == 0)
                    output.WriteLine($"No matching published stable releases for {repo}.");
                foreach (var row in matches)
                    output.WriteLine(VersionLine(row));
                return 0;
            }

            var range = pick(catalog);
            if (range is null)
            {
                error.WriteLine("Selection cancelled.");
                return 130;
            }
            var (start, end) = range.Value;
            output.WriteLine($"Codex:       $release-plan {repo} {start} {end}");
            output.WriteLine($"Claude Code: /release plan {repo} {start} {end}");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or JsonException or
                                   ArgumentException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            error.WriteLine($"Cannot select releases from {repo}: {ex.Message}");
            return 1;
        }
    }

    private static (string Repo, string? Query) ParseArguments(string[] args)
    {
        string? repo = null, query = null;
        bool positionalOnly = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!positionalOnly && arg == "--")
                positionalOnly = true;
            else if (!positionalOnly && arg == "--list")
                query = i + 1 < args.Length && !ReleaseCommandLine.IsOption(args[i + 1]) ? args[++i] : "";
            else if (!positionalOnly && arg.StartsWith("--list=", StringComparison.Ordinal))
                query = arg["--list=".Length..];
            else if (repo is null && (positionalOnly || !ReleaseCommandLine.IsOption(arg)))
                repo = GitHubReleases.Repository(arg);
            else
                throw new ArgumentException($"unrecognized argument: {arg}");
        }
        return (repo ?? throw new ArgumentException("expected a GitHub ORG/NAME such as microsoft/terminal"), query);
    }

    internal static List<ReleaseRow> Matching(IEnumerable<ReleaseRow> rows, string query)
    {
        var series = GitHubReleases.SeriesKey(query);
        if (series is not null)
            return rows.Where(row => GitHubReleases.IsNumericTag(row.Tag) && GitHubReleases.InSeries(row.Tag, series)).ToList();
        string needle = FoldCase(query);
        return rows.Where(row => FoldCase(row.Tag).Contains(needle, StringComparison.Ordinal)).ToList();
    }

    // OrdinalIgnoreCase compares one scalar at a time. Full Unicode case folding also
    // expands a few characters (for example Straße -> strasse) for substring searches.
    private static string FoldCase(string text)
    {
        if (text.All(char.IsAscii))
            return text.ToLowerInvariant();
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var lower = Rune.ToLowerInvariant(rune);
            string folded = lower.Value switch
            {
                0x00df => "ss",
                0x0131 => "ı", // Dotless i has its own default (non-Turkic) fold.
                // Greek prosgegrammeni folds into an independent iota after the vowel.
                >= 0x1f80 and <= 0x1f87 => $"{(char)(lower.Value - 0x80)}ι",
                >= 0x1f90 and <= 0x1f97 => $"{(char)(lower.Value - 0x70)}ι",
                >= 0x1fa0 and <= 0x1fa7 => $"{(char)(lower.Value - 0x40)}ι",
                0x1fb2 => "ὰι", 0x1fb4 => "άι", 0x1fc2 => "ὴι", 0x1fc4 => "ήι",
                0x1ff2 => "ὼι", 0x1ff4 => "ώι",
                // These full folds are the compatibility decomposition of the scalar,
                // lowercased, with combining ypogegrammeni changed to ordinary iota.
                0x0130 or 0x0149 or 0x01f0 or 0x0390 or 0x03b0 or 0x0587 or
                (>= 0x1e96 and <= 0x1e9a) or 0x1f50 or 0x1f52 or 0x1f54 or 0x1f56 or
                0x1fb3 or 0x1fb6 or 0x1fb7 or 0x1fc3 or 0x1fc6 or 0x1fc7 or
                0x1fd2 or 0x1fd3 or 0x1fd6 or 0x1fd7 or 0x1fe2 or 0x1fe3 or
                0x1fe4 or 0x1fe6 or 0x1fe7 or 0x1ff3 or 0x1ff6 or 0x1ff7 or
                (>= 0xfb00 and <= 0xfb06) or (>= 0xfb13 and <= 0xfb17) =>
                    lower.ToString().Normalize(NormalizationForm.FormKD).ToLowerInvariant().Replace('\u0345', 'ι'),
                _ => Rune.ToLowerInvariant(Rune.ToUpperInvariant(lower)).ToString()
            };
            result.Append(folded);
        }
        return result.ToString();
    }

    private static string VersionLine(ReleaseRow row)
    {
        int padding = Math.Max(0, 18 - row.Tag.EnumerateRunes().Count());
        return $"{row.Tag}{new string(' ', padding)}  {row.Channel,-10}  " +
            string.Concat(row.PublishedAt.EnumerateRunes().Take(10));
    }

    private static (string Start, string End)? PickInConsole(ReleaseCatalog catalog)
    {
        bool previousControlC = Console.TreatControlCAsInput;
        try
        {
            Console.TreatControlCAsInput = true;
            Console.Write("\u001b[?1049h\u001b[?25l"); // Alternate screen; hide the cursor while choosing.
            return PickRange(new ReleasePickerConsole(), catalog);
        }
        finally
        {
            Console.TreatControlCAsInput = previousControlC;
            Console.Write("\u001b[?25h\u001b[?1049l");
        }
    }

    internal static (string Start, string End)? PickRange(IReleasePickerScreen screen, ReleaseCatalog catalog)
    {
        var rows = catalog.Rows.Reverse().ToList();
        if (rows.Count == 0 || catalog.CompareTags(rows[0].Tag, rows[^1].Tag) == 0)
            throw new ArgumentException("need two distinct published stable releases to plan a range");
        var starts = rows.Where(row => catalog.CompareTags(row.Tag, rows[0].Tag) < 0).ToList();
        string? start = Choose(screen, "1/2  FROM - already accounted for (excluded)", starts);
        if (start is null)
            return null;
        var ends = rows.Where(row => catalog.CompareTags(row.Tag, start) > 0).ToList();
        string? end = Choose(screen, $"2/2  TO - include changes after {start} through:", ends);
        return end is null ? null : (start, end);
    }

    internal static string? Choose(IReleasePickerScreen screen, string title, IReadOnlyList<ReleaseRow> rows)
    {
        string query = "";
        int index = 0;
        while (true)
        {
            var matches = Matching(rows, query);
            var size = screen.Size;
            int room = Math.Max(0, size.Height - 3);
            int first = Math.Max(0, index - room + 1);
            var lines = new List<string> { title, KeyGuide, $"Search ({matches.Count}): {query}" };
            if (room == 0)
                lines[0] = "Resize terminal to see versions (Esc: cancel).";
            else if (matches.Count == 0)
                lines.Add("No matching versions. Backspace to broaden the search.");
            else
            {
                for (int i = first; i < matches.Count && i - first < room; i++)
                    lines.Add((i == index ? "> " : "  ") + VersionLine(matches[i]));
            }
            screen.Draw(lines.Take(size.Height), size.Width);

            var key = screen.ReadKey(size);
            if (key is null) // Terminal resized.
                continue;
            var input = key.Value;
            if (input.Key == ConsoleKey.Escape || input.KeyChar == '\x03' ||
                (input.Key == ConsoleKey.C && input.Modifiers.HasFlag(ConsoleModifiers.Control)))
                return null;
            if (input.Key == ConsoleKey.Enter && matches.Count > 0 && room > 0)
                return matches[index].Tag;
            if (input.Key == ConsoleKey.UpArrow && index > 0)
                index--;
            else if (input.Key == ConsoleKey.DownArrow && index + 1 < matches.Count)
                index++;
            else if (input.Key == ConsoleKey.Backspace || input.KeyChar is '\b' or '\x7f')
            {
                if (query.Length > 0)
                    query = query[..^1];
                index = 0;
            }
            else if (input.KeyChar is >= ' ' and <= '~')
            {
                query += input.KeyChar;
                index = 0;
            }
        }
    }
}

internal interface IReleasePickerScreen
{
    (int Width, int Height) Size { get; }
    void Draw(IEnumerable<string> lines, int width);
    ConsoleKeyInfo? ReadKey((int Width, int Height) size);
}

internal sealed class ReleasePickerConsole : IReleasePickerScreen
{
    public (int Width, int Height) Size => (Console.WindowWidth, Console.WindowHeight);

    public void Draw(IEnumerable<string> lines, int width)
    {
        // Never render terminal commands embedded in an upstream tag.
        var clipped = lines.Select((line, index) =>
        {
            string text = string.Concat(line.EnumerateRunes().Take(Math.Max(0, width - 1))
                .Select(rune => Rune.IsControl(rune) ? "?" : rune.ToString()));
            if (index == 0)
                return "\u001b[1m" + text + "\u001b[0m";
            if (index >= 3 && line.StartsWith("> ", StringComparison.Ordinal))
                return "\u001b[7m" + text + "\u001b[0m";
            return text;
        });
        Console.Write("\u001b[H\u001b[2J" + string.Join(Environment.NewLine, clipped));
    }

    public ConsoleKeyInfo? ReadKey((int Width, int Height) size)
    {
        while (!Console.KeyAvailable)
        {
            if (Size != size)
                return null;
            Thread.Sleep(50);
        }
        return Console.ReadKey(intercept: true);
    }
}
