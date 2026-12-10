#!/usr/bin/env dotnet
#:property PublishAot=false

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal sealed class GithubStatus
{
    private const string Usage = "usage: github_status.cs [-h] [--output OUTPUT] [--watch] [number]";
    private const string Help = Usage + "\n\n" + """
        Show the TeBeCoTerm issue board in FreeHand’s right pane, or focus on a
        numbered issue/PR.

        positional arguments:
          number           optional issue/PR number; default: repository issue board

        options:
          -h, --help       show this help message and exit
          --output OUTPUT  HTML file (default: in the FreeHand session)
          --watch          refresh every minute, up to 30 snapshots; Ctrl-C to stop
        """;

    private sealed class UsageError(string message) : Exception(message);
    private sealed record Options(int? Number, string Path, bool Watch);

    private static Options? ParseArgs(string[] args, string? session)
    {
        int? number = null;
        string? path = null;
        bool watch = false, positionalOnly = false;
        string[] names = ["--help", "--output", "--watch"];
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!positionalOnly && arg == "--")
            {
                positionalOnly = true;
                continue;
            }

            if (!positionalOnly && arg == "-h")
                return null;
            if (!positionalOnly && arg.StartsWith("--", StringComparison.Ordinal))
            {
                var parts = arg.Split('=', 2);
                // argparse accepts unambiguous long option abbreviations.
                var option = names.FirstOrDefault(name => name.StartsWith(parts[0], StringComparison.Ordinal));
                if (parts[0] == "--" || option == null)
                    throw new UsageError("unrecognized argument");
                if (option != "--output" && parts.Length > 1)
                    throw new UsageError($"argument {option} does not take a value");
                if (option == "--help")
                    return null;
                if (option == "--watch")
                {
                    watch = true;
                    continue;
                }

                if (parts.Length > 1)
                    path = parts[1];
                else if (i + 1 < args.Length && (args[i + 1] == "-" || !args[i + 1].StartsWith('-')))
                    path = args[++i];
                else
                    throw new UsageError("argument --output: expected one argument");
                continue;
            }

            if (number.HasValue)
                throw new UsageError("unrecognized argument");
            if (!int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new UsageError("argument number: expected an integer");
            if (value < 1)
                throw new UsageError("expected a positive issue or PR number");
            number = value;
        }

        if (path == null)
        {
            if (string.IsNullOrEmpty(session))
                throw new UsageError("outside FreeHand, supply --output FILE.html");
            path = Path.Combine(session, "github-status", number.HasValue ? $"{number}.html" : "board.html");
        }
        if (!Path.GetExtension(path).Equals(".html", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileNameWithoutExtension(path).TrimStart('.').Length == 0)
            throw new UsageError("choose an .html output file");
        return new Options(number, Path.GetFullPath(path), watch);
    }

    private static void WriteCard(string path, string html)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var file = new FileStream(temporary, options);
        try
        {
            using (file)
            using (var writer = new StreamWriter(file))
                writer.Write(html);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private int Watch(Options options, TextWriter output, TextWriter error, CancellationToken cancellation)
    {
        (string Time, string Cards)? lastLive = null;
        var count = options.Watch ? 30 : 1;
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    var interval = TimeSpan.FromMinutes(1);
                    if (sleep == null)
                        cancellation.WaitHandle.WaitOne(interval);
                    else
                        sleep(interval);
                }
                cancellation.ThrowIfCancellationRequested();
                if (i > 0 && Path.Exists(Path.ChangeExtension(options.Path, ".stop")))
                    break;

                var now = clock();
                var errors = new List<string>();
                string cards;
                try
                {
                    cards = Snapshot(options.Number, now, errors);
                }
                catch (ReadError problem)
                {
                    errors.Add(problem.Message);
                    cards = Section("GitHub", [new("Unavailable", problem.Message)]);
                }
                var follow = i + 1 < count && errors.Count == 0;
                WriteCard(options.Path, Render(options.Number, now, cards, follow));
                lastLive = follow ? (now, cards) : null;
                if (i == 0)
                {
                    output.WriteLine(options.Path);
                    output.Flush();
                }
                if (errors.Count > 0)
                {
                    foreach (var problem in errors)
                        error.WriteLine(problem);
                    return 1;
                }
            }
        }
        finally
        {
            // A stop file or Ctrl-C freezes the last preview, without another network read.
            if (lastLive is { } last)
                WriteCard(options.Path, Render(options.Number, last.Time, last.Cards, false));
        }
        return 0;
    }

    internal int Run(string[] args, TextWriter output, TextWriter error, string? session, CancellationToken cancellation = default)
    {
        try
        {
            var options = ParseArgs(args, session);
            if (options == null)
            {
                output.WriteLine(Help);
                return 0;
            }
            return Watch(options, output, error, cancellation);
        }
        catch (UsageError problem)
        {
            error.WriteLine(Usage);
            error.WriteLine($"github_status.cs: error: {problem.Message}");
            return 2;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine($"Cannot write status card: {problem.Message}");
            return 1;
        }
    }

    public static int Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs ev)
        {
            ev.Cancel = true;
            stop.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        try
        {
            var widget = new GithubStatus(args => ReadGh(args, stop.Token));
            return widget.Run(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable("FREEHAND_SESSION"), stop.Token);
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }
    }

    internal const string Repo = "tebeco/TeBeCoTerm";
    private const string Repository = """repository(owner:"tebeco", name:"TeBeCoTerm")""";
    private const string IssueFields = "number title url state assignees(first:5){nodes{login}}";
    private const string PrFields = """
        number title url state isDraft reviewDecision mergeStateStatus autoMergeRequest{enabledAt}
        baseRefName headRefName headRefOid repository{nameWithOwner} headRepository{nameWithOwner} mergeCommit{oid}
        """;
    private const string ReleaseFields = "tagName url isDraft publishedAt tagCommit{oid} releaseAssets(first:100){nodes{name}}";
    private const string Selection = $$"""
        query($n:Int!) { {{Repository}} { latestRelease { {{ReleaseFields}} }
          issueOrPullRequest(number:$n) { __typename
            ... on Issue { {{IssueFields}} closedByPullRequestsReferences(first:10, includeClosedPrs:true) {
              totalCount nodes { {{PrFields}} } } }
            ... on PullRequest { {{PrFields}} closingIssuesReferences(first:10) { totalCount nodes { {{IssueFields}} } } }
          } } }
        """;
    private const string BoardPage = $$"""
        query($after:String, $first:Boolean!) { {{Repository}} {
          latestRelease @include(if:$first) { {{ReleaseFields}} }
          open: issues(states:OPEN, first:50, after:$after, orderBy:{field:CREATED_AT, direction:DESC}) {
            pageInfo {hasNextPage endCursor} nodes {...boardIssue} }
          recent: issues(states:CLOSED, first:10, orderBy:{field:UPDATED_AT, direction:DESC}) @include(if:$first) {
            totalCount nodes {...boardIssue} }
        } }
        fragment boardIssue on Issue { number title url closedByPullRequestsReferences(first:20, includeClosedPrs:true) {
          totalCount nodes {number title url state isDraft headRefName headRefOid repository{nameWithOwner}
            headRepository{nameWithOwner} } } }
        """;
    private const string ByTag = $$"""
        query($tag:String!) { {{Repository}} { release(tagName:$tag) { {{ReleaseFields}} } } }
        """;
    private static readonly Regex VersionTag = new(@"\Av[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant);

    internal sealed class ReadError(string message) : Exception(message);

    private readonly Func<string[], JsonObject> read;
    private readonly Func<string> clock;
    private readonly Action<TimeSpan>? sleep;

    internal GithubStatus(Func<string[], JsonObject> read, Func<string>? clock = null, Action<TimeSpan>? sleep = null)
    {
        this.read = read;
        this.clock = clock ?? (() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        this.sleep = sleep;
    }

    internal static ProcessStartInfo GhStartInfo(string[] arguments)
    {
        var info = new ProcessStartInfo("gh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        info.Environment["GH_PROMPT_DISABLED"] = "1";
        info.Environment.Remove("GH_DEBUG");
        foreach (var argument in (string[])["api", "--hostname", "github.com", .. arguments])
            info.ArgumentList.Add(argument);
        return info;
    }

    private static JsonObject ReadGh(string[] arguments, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = GhStartInfo(arguments) };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new ReadError($"Cannot run gh: {error.Message}");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
            // Bound pipe draining too: a descendant can inherit the handles after gh exits.
            Task.WhenAll(stdout, stderr, process.WaitForExitAsync(deadline.Token))
                .WaitAsync(deadline.Token).GetAwaiter().GetResult();
            return ParseResponse(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { } // gh already exited
            catch (Win32Exception) { } // the process may have disappeared during termination
            cancellation.ThrowIfCancellationRequested();
            throw new ReadError("GitHub request timed out after 30 seconds");
        }
        catch (IOException)
        {
            throw new ReadError("Cannot read gh output");
        }
    }

    // gh stderr may contain credentials, request headers and bodies. Emit only known diagnostic categories.
    private static string SafeReason(string diagnostic, string fallback)
    {
        bool Mentions(string text) => diagnostic.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Mentions("rate limit") || Mentions("HTTP 429"))
            return "rate limited";
        if (Mentions("forbidden") || Mentions("not accessible") || Mentions("HTTP 403"))
            return "forbidden";
        if (Mentions("auth") || Mentions("gh_token") || Mentions("bad credentials") || Mentions("HTTP 401"))
            return "auth required";
        if (Mentions("could not resolve to") || Mentions("not found") || Mentions("HTTP 404"))
            return "not found";
        if (Mentions("connect") || Mentions("no such host"))
            return "cannot connect to GitHub";
        return fallback;
    }

    internal static JsonObject ParseResponse(int exitCode, string stdout, string stderr)
    {
        JsonObject? data = null;
        try
        {
            data = JsonNode.Parse(stdout) as JsonObject;
        }
        catch (JsonException)
        {
            if (exitCode == 0)
                throw new ReadError("GitHub returned invalid JSON");
        }
        // gh can exit nonzero and still return structured GraphQL errors on stdout.
        if (exitCode != 0)
            throw GraphError(data) ?? new ReadError(SafeReason(stderr, $"gh exited with status {exitCode}"));
        return data ?? throw InvalidData();
    }

    private static ReadError InvalidData() => new("GitHub returned an unexpected response");
    private static JsonObject Object(JsonObject obj, string key) => obj[key] as JsonObject ?? throw InvalidData();
    private static T Value<T>(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<T>(out var value) ? value : throw InvalidData();
    private static string Str(JsonObject? obj, string key) => obj?[key] == null ? "" : Value<string>(obj, key);
    private static string RequiredText(JsonObject obj, string key) =>
        Value<string>(obj, key) is { Length: > 0 } text ? text : throw InvalidData();
    private static int Int(JsonObject obj, string key) => Value<int>(obj, key);
    private static bool Flag(JsonObject obj, string key) => Value<bool>(obj, key);
    private static int Total(JsonObject data) => data["total_count"] == null ? 0 : Int(data, "total_count");
    private static List<JsonObject> Objects(JsonObject obj, string key) =>
        (obj[key] as JsonArray ?? throw InvalidData()).Select(node => node as JsonObject ?? throw InvalidData()).ToList();
    private static List<JsonObject> Nodes(JsonObject obj, string key) => Objects(Object(obj, key), "nodes");
    private static string ShortSha(string sha) => sha[..Math.Min(7, sha.Length)];
    private static string Normalize(string state) => state.Replace('_', ' ').ToLowerInvariant();

    private static ReadError? GraphError(JsonObject? response)
    {
        if (response?["errors"] is not JsonArray { Count: > 0 } errors)
            return null;
        var reasons = errors.Select(e => Str(e as JsonObject, "type") switch
        {
            "NOT_FOUND" => "not found",
            "FORBIDDEN" => "forbidden",
            "RATE_LIMITED" => "rate limited",
            _ => SafeReason(Str(e as JsonObject, "message"), "GitHub GraphQL request failed")
        });
        return new ReadError(string.Join("; ", reasons.Distinct(StringComparer.Ordinal)));
    }

    private JsonObject Graphql(string query, params string[] variables)
    {
        var data = read(["graphql", "-f", $"query={query}", .. variables]);
        if (GraphError(data) is { } problem)
            throw problem;
        return Object(Object(data, "data"), "repository");
    }

    private JsonObject Actions(string path, params string[] filters)
    {
        var args = new List<string> { "--method", "GET", $"repos/{Repo}/actions/{path}" };
        foreach (var field in filters.Append("per_page=100"))
        {
            args.Add("-f");
            args.Add(field);
        }
        return read(args.ToArray());
    }

    private static string Elapsed(string start, string end)
    {
        if (start.StartsWith("0001-", StringComparison.Ordinal) || end.StartsWith("0001-", StringComparison.Ordinal) ||
            !DateTimeOffset.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var from) ||
            !DateTimeOffset.TryParse(end, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var to))
            return "—";

        var elapsed = to - from;
        if (elapsed < TimeSpan.Zero)
            return "—";
        if (elapsed.TotalHours >= 1)
            return $"{(long)elapsed.TotalHours}h {elapsed.Minutes}m";
        return elapsed.Minutes > 0 ? $"{elapsed.Minutes}m {elapsed.Seconds:00}s" : $"{elapsed.Seconds}s";
    }

    private static string State(JsonObject item)
    {
        var conclusion = Str(item, "conclusion");
        return Normalize(conclusion.Length > 0 ? conclusion : RequiredText(item, "status"));
    }

    internal static Row JobRow(JsonObject job, string now)
    {
        var status = Str(job, "status");
        var waiting = status is "queued" or "waiting" or "pending" or "requested";
        var start = waiting || Str(job, "conclusion") == "skipped" ? "" : Str(job, "started_at");
        var queue = Elapsed(Str(job, "created_at"), waiting ? now : start);
        var build = Elapsed(start, status == "in_progress" ? now : Str(job, "completed_at"));
        return new Row(Str(job, "name"), $"Queue {queue} · Build {build}", Str(job, "html_url"), State(job));
    }

    private List<Row> RunRows(JsonObject run, string now, List<string>? errors = null)
    {
        var attempt = Int(run, "run_attempt");
        var name = $"{Str(run, "name")} #{Int(run, "run_number")}";
        var rows = new List<Row> { new($"{name} · attempt {attempt}", "", Str(run, "html_url"), State(run)) };
        // Workflow run IDs can exceed Int32.MaxValue.
        if (!long.TryParse(run["id"]?.ToJsonString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            throw InvalidData();
        JsonObject data;
        try
        {
            data = Actions($"runs/{id}/attempts/{attempt}/jobs");
        }
        catch (ReadError error) when (errors != null)
        {
            // Workflow names are display data. Keep control characters out of terminal diagnostics.
            var context = name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
                ? $"Workflow run {id}" : name;
            errors.Add($"{context}: {error.Message}");
            rows.Add(new("Jobs unavailable", error.Message));
            return rows;
        }

        var jobs = Objects(data, "jobs");
        rows.AddRange(jobs.Select(job => JobRow(job, now)));
        var total = Total(data);
        if (total > jobs.Count)
            rows.Add(new("Jobs", $"Showing {jobs.Count} of {total} jobs"));
        if (jobs.Count == 0)
        {
            var note = "Not reported yet";
            if (attempt == 1 && Str(run, "status") == "queued")
                note += " · Queue " + Elapsed(Str(run, "created_at"), now);
            rows.Add(new("Jobs", note));
        }
        return rows;
    }

    private List<Row> PrActionRows(JsonObject pr, string now, List<string> errors)
    {
        var sha = RequiredText(pr, "headRefOid");
        var data = Actions("runs", $"head_sha={sha}", $"branch={RequiredText(pr, "headRefName")}");
        var runs = Objects(data, "workflow_runs");
        var rows = new List<Row>();
        var number = Int(pr, "number");
        var headRepository = Str(pr["headRepository"] as JsonObject, "nameWithOwner");
        foreach (var run in runs)
        {
            var refs = Objects(run, "pull_requests");
            // When GitHub omits the PR refs, the queried SHA and branch must also belong to the same fork.
            bool matches = refs.Count > 0
                ? refs.Any(link => Int(link, "number") == number)
                : headRepository.Length > 0 && headRepository.Equals(Str(run["head_repository"] as JsonObject, "full_name"),
                                                                    StringComparison.OrdinalIgnoreCase);
            if (matches)
                rows.AddRange(RunRows(run, now, errors));
        }
        if (rows.Count == 0)
            rows.Add(new("Actions", $"No matching runs for PR head {ShortSha(sha)}"));
        if (Total(data) > runs.Count)
            rows.Add(new("History", "Checked the 100 most recent runs on this head"));
        return rows;
    }

    private static bool Published(JsonObject? release) =>
        release != null && !Flag(release, "isDraft") && Str(release, "publishedAt").Length > 0;

    private static bool Packaged(JsonObject release)
    {
        var tag = Str(release, "tagName");
        if (!Published(release) || !VersionTag.IsMatch(tag))
            return false;
        var archive = $"TeBeCoTerm-{tag}-macOS-arm64.zip";
        var assets = Nodes(release, "releaseAssets").Select(asset => Str(asset, "name")).ToHashSet(StringComparer.Ordinal);
        return assets.Contains(archive) && assets.Contains(archive + ".sha256");
    }

    private static Row Publication(string label, JsonObject? release)
    {
        if (release == null || !Published(release))
            return new(label, "Not published");
        var tag = Str(release, "tagName");
        var date = Str(release, "publishedAt");
        var text = Packaged(release)
            ? $"{tag} · arm64 ZIP + SHA-256 · {date[..Math.Min(10, date.Length)]}"
            : $"{tag} · ZIP/checksum pair not found";
        return new(label, text, Str(release, "url"));
    }

    private static string Commit(JsonObject obj, string key) => Str(obj[key] as JsonObject, "oid");

    private bool IncludesMerge(string merge, string tip)
    {
        if (tip == merge)
            return true;
        var comparison = read([$"repos/{Repo}/compare/{Uri.EscapeDataString(merge)}...{Uri.EscapeDataString(tip)}?per_page=1"]);
        return Str(comparison, "status") switch
        {
            "ahead" or "identical" => true,
            "behind" or "diverged" => false,
            _ => throw InvalidData()
        };
    }

    private List<Row> PackageRows(JsonObject pr, JsonObject? release, string now)
    {
        var sha = Str(pr, "state") == "MERGED" ? Commit(pr, "mergeCommit") : Str(pr, "headRefOid");
        if (sha.Length == 0)
            return [new("Package", "Merge commit unavailable")];

        var runs = Actions("workflows/release.yml/runs", "event=push", $"head_sha={sha}");
        var run = Objects(runs, "workflow_runs").FirstOrDefault(run => VersionTag.IsMatch(Str(run, "head_branch")));
        var rows = new List<Row>();
        if (run != null)
        {
            var tag = Str(run, "head_branch");
            rows.Add(new("Package tag", tag));
            rows.AddRange(RunRows(run, now));
            if (Str(release, "tagName") != tag)
                release = Graphql(ByTag, "-f", $"tag={tag}")["release"] as JsonObject;
        }

        var label = $"Package at {ShortSha(sha)}";
        rows.Add(release != null && Commit(release, "tagCommit") == sha
            ? Publication(label, release)
            : new(label, "No published package found for this commit"));
        return rows;
    }

    private static Row PrRow(JsonObject pr)
    {
        var state = Str(pr, "state");
        var status = state == "OPEN" && Flag(pr, "isDraft") ? "draft" : Normalize(state);
        return new($"PR #{Int(pr, "number")}", Str(pr, "title"), Str(pr, "url"), status);
    }

    private static bool InRepository(JsonObject pr) =>
        Repo.Equals(Str(Object(pr, "repository"), "nameWithOwner"), StringComparison.OrdinalIgnoreCase);

    private static (List<Row> Rows, JsonObject? Pr) WorkRows(JsonObject target)
    {
        var isIssue = Str(target, "__typename") == "Issue";
        var links = Object(target, isIssue ? "closedByPullRequestsReferences" : "closingIssuesReferences");
        var linked = Objects(links, "nodes");
        List<JsonObject> issues = isIssue ? [target] : linked;
        List<JsonObject> prs = isIssue ? linked : [target];
        var rows = new List<Row>();
        foreach (var issue in issues)
        {
            var owners = string.Join(", ", Nodes(issue, "assignees").Select(user => "@" + Str(user, "login")));
            var title = Str(issue, "title") + (owners.Length > 0 ? " · " + owners : "");
            rows.Add(new($"Issue #{Int(issue, "number")}", title, Str(issue, "url"), Normalize(Str(issue, "state")) + " issue"));
        }
        if (issues.Count == 0)
            rows.Add(new("Issue", "No linked closing issue"));
        rows.AddRange(prs.Select(PrRow));
        if (prs.Count == 0)
            rows.Add(new("Pull request", "No linked fixing PR yet"));
        var total = Int(links, "totalCount");
        if (total > linked.Count)
            rows.Add(new("Linked work", $"Showing {linked.Count} of {total} links"));
        if (prs.Count > 1)
            rows.Add(new("Select a PR", "Use its number to see its build and package"));
        else if (prs.Count == 1)
        {
            var pr = prs[0];
            if (!InRepository(pr))
            {
                rows.Add(new("CI", "Linked PR belongs to another repository"));
                return (rows, null);
            }

            rows.Add(new("Branch", $"{Str(pr, "headRefName")} → {Str(pr, "baseRefName")} · {ShortSha(Str(pr, "headRefOid"))}"));
            var review = Normalize(Str(pr, "reviewDecision"));
            if (review.Length > 0)
                rows.Add(new("Review", review));
            if (Str(pr, "state") == "OPEN")
            {
                var merge = Normalize(Str(pr, "mergeStateStatus"));
                if (pr["autoMergeRequest"] is JsonObject)
                    merge += " · auto-merge enabled";
                rows.Add(new("Merge", merge));
            }
            return (rows, pr);
        }
        return (rows, null);
    }

    private string IssueBoard(string now, List<string> errors)
    {
        var issues = new Dictionary<int, JsonObject>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        JsonObject? recent = null, latest = null;
        string? after = null;
        while (true)
        {
            var data = after == null ? Graphql(BoardPage, "-F", "first=true")
                : Graphql(BoardPage, "-F", "first=false", "-f", $"after={after}");
            if (after == null)
            {
                recent = Object(data, "recent");
                latest = data["latestRelease"] as JsonObject;
            }
            var open = Object(data, "open");
            foreach (var issue in Objects(open, "nodes"))
                issues[Int(issue, "number")] = issue;
            var page = Object(open, "pageInfo");
            if (!Flag(page, "hasNextPage"))
                break;
            after = Str(page, "endCursor");
            if (after.Length == 0 || !cursors.Add(after))
                throw new ReadError("GitHub did not advance the open-issues page");
        }

        var workflows = new Dictionary<string, List<Row>>(StringComparer.Ordinal);
        foreach (var issue in issues.Values.Concat(Objects(recent!, "nodes")))
        {
            foreach (var pr in Nodes(issue, "closedByPullRequestsReferences"))
            {
                var url = Str(pr, "url");
                if (workflows.ContainsKey(url))
                    continue;
                try
                {
                    workflows[url] = InRepository(pr) ? PrActionRows(pr, now, errors)
                        : [new("Actions", "Not queried: linked PR is in another repository")];
                }
                catch (ReadError error)
                {
                    errors.Add($"PR #{Int(pr, "number")}: {error.Message}");
                    workflows[url] = [new("Actions unavailable", error.Message)];
                }
            }
        }
        return BoardHtml(issues.Values, recent!, workflows, latest);
    }

    private string Snapshot(int? number, string now, List<string> errors)
    {
        if (!number.HasValue)
            return IssueBoard(now, errors);

        var data = Graphql(Selection, "-F", $"n={number}");
        var target = data["issueOrPullRequest"] as JsonObject
            ?? throw new ReadError($"No accessible issue or PR #{number} in {Repo}");
        var latest = data["latestRelease"] as JsonObject;
        var (work, pr) = WorkRows(target);
        var sections = new List<string> { Section("Work", work) };

        void AddSection(string title, Func<List<Row>> fetch)
        {
            try { sections.Add(Section(title, fetch())); }
            catch (ReadError error)
            {
                errors.Add(error.Message);
                sections.Add(Section(title, [new("Unavailable", error.Message)]));
            }
        }

        if (pr != null)
        {
            AddSection("GitHub Actions", () => PrActionRows(pr, now, errors));
            AddSection("Packaging", () => PackageRows(pr, latest, now));
        }
        var repoRows = new List<Row> { Publication("Latest release (repo-wide)", latest) };
        if (pr != null && Str(pr, "state") == "MERGED" && Commit(pr, "mergeCommit") is { Length: > 0 } merge &&
            latest != null && Packaged(latest) && Commit(latest, "tagCommit") is { Length: > 0 } tip)
        {
            string contains;
            try
            {
                contains = IncludesMerge(merge, tip) ? "Yes" : "No";
            }
            catch (ReadError error)
            {
                errors.Add(error.Message);
                contains = $"Unavailable: {error.Message}";
            }
            repoRows.Add(new($"{Str(latest, "tagName")} includes PR #{Int(pr, "number")}?", contains));
        }
        sections.Add(Section("Repository", repoRows));
        return string.Join("\n", sections);
    }

    internal sealed record Row(string Label, string Value, string Url = "", string Status = "");

    // Keep Unicode text readable while protecting text nodes and quoted attributes.
    private static string Escape(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;")
        .Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#x27;");

    private static bool IsGithubSource(string url) =>
        Regex.IsMatch(url, @"\A(?i:https)://github\.com(?:[/#?]|\z)", RegexOptions.CultureInvariant);

    private static string Badge(string status, string? text = null)
    {
        var tone = status switch
        {
            "open" or "open issue" or "success" => "success",
            "merged" or "closed issue" => "done",
            "closed" or "failure" or "timed out" or "startup failure" => "danger",
            "queued" or "pending" or "requested" or "waiting" or "in progress" or "action required" => "attention",
            _ => "neutral"
        };
        return $"<span class=\"badge {tone}\">{Escape(text ?? status)}</span>";
    }

    internal static string Display(Row row)
    {
        var value = Escape(row.Value);
        if (row.Status.Length > 0)
            value = $"{Badge(row.Status)} {value}".TrimEnd();
        if (IsGithubSource(row.Url))
            value = $"<details><summary>{value}</summary><code>{Escape(row.Url)}</code></details>";
        return $"<dt>{Escape(row.Label)}</dt><dd>{value}</dd>";
    }

    internal static string Section(string title, IEnumerable<Row> rows) =>
        $"<section><h2>{Escape(title)}</h2><dl>{string.Concat(rows.Select(Display))}</dl></section>";

    internal static string IssuePanel(JsonObject issue, Dictionary<string, List<Row>> workflows)
    {
        var badges = new List<string>();
        var articles = new StringBuilder();
        foreach (var pr in Nodes(issue, "closedByPullRequestsReferences"))
        {
            var row = PrRow(pr);
            badges.Add(Badge(row.Status, $"{row.Label} · {row.Status}"));
            var jobs = string.Concat(workflows[row.Url].Select(Display));
            var sha = Escape(ShortSha(Str(pr, "headRefOid")));
            articles.Append($"<article><dl>{Display(row)}</dl><h4>GitHub Actions · {sha}</h4><dl>{jobs}</dl></article>");
        }

        var total = Int(Object(issue, "closedByPullRequestsReferences"), "totalCount");
        if (total > badges.Count)
            badges.Add($"<span>Showing {badges.Count} of {total} linked PRs</span>");
        var summary = badges.Count == 0 ? "No linked PR" : string.Join(" ", badges);
        if (articles.Length == 0)
            articles.Append("<p>No linked pull request to show Actions for.</p>");
        var number = Int(issue, "number");
        var url = Str(issue, "url");
        var source = IsGithubSource(url) ? $"<small><code>{Escape(url)}</code></small>" : "";
        return $"<details class=\"issue\" id=\"issue-{number}\"><summary><strong>#{number}</strong> {Escape(Str(issue, "title"))}" +
               $"<span class=\"links\">{summary}</span></summary>{articles}{source}</details>";
    }

    internal static string BoardHtml(IEnumerable<JsonObject> open, JsonObject recent,
        Dictionary<string, List<Row>> workflows, JsonObject? latest)
    {
        string Panels(List<JsonObject> issues, string empty) => issues.Count == 0 ? $"<p>{empty}</p>"
            : string.Concat(issues.Select(issue => IssuePanel(issue, workflows)));

        var opened = open.OrderByDescending(issue => Nodes(issue, "closedByPullRequestsReferences")
            .Any(pr => Str(pr, "state") == "OPEN")).ToList();
        var closed = Objects(recent, "nodes");
        return "<p>Select an issue to see its linked PRs and their Actions runs and jobs.</p>" +
               $"<section><h2>Open issues ({opened.Count})</h2>{Panels(opened, "No open issues.")}</section>" +
               $"<section><h2>Recently closed ({closed.Count} of {Int(recent, "totalCount")})</h2>" +
               $"{Panels(closed, "No closed issues.")}</section>" +
               $"<section><dl>{Display(Publication("Latest release (repo-wide)", latest))}</dl></section>";
    }

    // Refresh from the local preview and retain expanded panels and keyboard focus.
    private const string BoardRefresh = """
        <script>
        async function refreshBoard() {
          const old = document.querySelector('main');
          if (location.protocol === 'file:') { location.reload(); return; }
          try {
            const response = await fetch(location.href, {cache: 'no-store'});
            if (!response.ok) throw Error();
            const fresh = new DOMParser().parseFromString(await response.text(), 'text/html').querySelector('main');
            if (!fresh) throw Error();
            if (old.dataset.checked !== fresh.dataset.checked || old.dataset.live !== fresh.dataset.live) {
              const focused = document.activeElement?.closest('details.issue')?.id;
              for (const panel of old.querySelectorAll('.issue[open]')) {
                const next = fresh.querySelector('#' + panel.id);
                if (next) next.open = true;
              }
              old.replaceWith(fresh);
              if (focused) document.getElementById(focused)?.querySelector('summary')?.focus({preventScroll:true});
            }
            document.querySelector('#notice').textContent = '';
          } catch { document.querySelector('#notice').textContent = 'Preview refresh unavailable; showing the last snapshot.'; }
          if (document.querySelector('main').dataset.live === 'yes') setTimeout(refreshBoard, 30000);
        }
        setTimeout(refreshBoard, 30000);
        </script>
        """;

    private static string ReadStyle([CallerFilePath] string sourceFile = "") =>
        File.ReadAllText(Path.ChangeExtension(sourceFile, ".css"));

    internal static string Render(int? number, string now, string cards, bool watching)
    {
        var title = number.HasValue ? $"#{number}" : "Issue board";
        var refresh = watching && number.HasValue ? "<meta http-equiv=\"refresh\" content=\"30\">" : "";
        var mode = watching ? "Watching · checks every minute" : "Snapshot";
        var timestamp = Escape(now);
        return $"""
            <!doctype html><html lang="en"><head><meta charset="utf-8">{refresh}
            <meta name="viewport" content="width=device-width, initial-scale=1"><title>GitHub status · {title}</title>
            <style>{ReadStyle()}</style>
            </head><body><main data-checked="{timestamp}" data-live="{(watching ? "yes" : "no")}">
            <header><p>{Repo}</p><h1>{title}</h1><p>{mode}<br>Checked {timestamp}</p></header>
            {cards}<footer>Expand a status to copy its GitHub URL.</footer></main><p id="notice" role="status"></p>
            {(watching && !number.HasValue ? BoardRefresh : "")}</body></html>
            """;
    }
}
