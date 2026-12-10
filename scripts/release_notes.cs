#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ReleaseCatalog.cs

using System.Text.Encodings.Web;
using System.Text.Json;

internal static class ReleaseNotes
{
    private const string Usage = "usage: release_notes.cs [-h] [--list] ORG/NAME [FROM] [TO]";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static int Main(string[] args) => Run(args, GitHubReleases.FetchReleases, Console.Out, Console.Error);

    internal static int Run(string[] args, Func<string, IEnumerable<JsonElement>> fetch,
        TextWriter output, TextWriter error)
    {
        var positionals = new List<string>();
        bool list = false, options = true;
        foreach (string arg in args)
        {
            if (options && arg == "--")
                options = false;
            else if (options && arg == "--list")
                list = true;
            else if (options && arg is "-h" or "--help")
            {
                output.WriteLine(Usage);
                output.WriteLine("""

                    List stable GitHub releases or read their full release notes in (FROM, TO].

                    positional arguments:
                      ORG/NAME    GitHub repository to read
                      FROM        excluded lower bound
                      TO          inclusive upper bound

                    options:
                      -h, --help  show this help message and exit
                      --list      list tags, dates, channels and URLs; omit both bounds to list all
                    """);
                return 0;
            }
            else if (options && ReleaseCommandLine.IsOption(arg))
                return UsageError(error, $"unrecognized arguments: {arg}");
            else
                positionals.Add(arg);
        }

        if (positionals.Count == 0)
            return UsageError(error, "the following arguments are required: ORG/NAME");
        string repo;
        try
        {
            repo = GitHubReleases.Repository(positionals[0]);
        }
        catch (ArgumentException ex)
        {
            return UsageError(error, ex.Message);
        }
        if (positionals.Count != 3 && !(list && positionals.Count == 1))
            return UsageError(error, "pass both FROM and TO, or use --list without bounds for the full inventory");

        try
        {
            var catalog = new ReleaseCatalog(repo, fetch(repo));
            if (catalog.Rows.Count == 0)
                throw new InvalidDataException("no published stable releases");
            var rows = catalog.Rows;
            if (positionals.Count == 3)
            {
                var range = catalog.Interval(positionals[1], positionals[2]);
                rows = range.Rows;
                error.WriteLine($"{repo} range (FROM, TO]: ({range.Start}, {range.End}]");
            }
            if (list)
            {
                foreach (var row in rows)
                {
                    string date = row.PublishedAt[..Math.Min(10, row.PublishedAt.Length)];
                    output.WriteLine($"{row.Tag}\t{date}\t{row.Channel}\t{row.Url}");
                }
            }
            else
            {
                foreach (var row in rows)
                    if (row.Body is null || row.Body.All(c => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f'))
                        throw new InvalidDataException($"missing release notes for {row.Url}");
                output.WriteLine(JsonSerializer.Serialize(rows, JsonOptions));
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException
            or ArgumentException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            error.WriteLine($"Cannot read {repo} release notes: {ex.Message}");
            return 1;
        }
    }

    private static int UsageError(TextWriter error, string message)
    {
        error.WriteLine(Usage);
        error.WriteLine($"release_notes.cs: error: {message}");
        return 2;
    }
}
