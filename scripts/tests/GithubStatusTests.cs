#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=GithubStatusTests
#:include ../github_status.cs

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Row = GithubStatus.Row;

internal static class GithubStatusTests
{
    private const string Repo = "tebeco/TeBeCoTerm";
    private const string Url = "https://github.com/" + Repo;
    private const string Branch = "fix/issue-3-receipt";
    private const string Now = "2026-02-01T10:01:25Z";
    private const string Created = "2026-02-01T10:00:00Z";
    private const string Started = "2026-02-01T10:00:10Z";
    private const string Completed = "2026-02-01T10:00:40Z";
    private static readonly string Head = new('a', 40);
    private static readonly string Merge = new('b', 40);

    public static int Main(string[] args)
    {
        Action[] tests = [
            SelectsLinkedWorkInBothDirections,
            MissingAmbiguousAndExternalPullRequestsNeverReadBuilds,
            JobClockUsesOnlyApplicableTimestamps,
            CiReadsTheHeadAndSelectedAttempt,
            QueueBeforeFirstJobExcludesTimeSinceOriginalAttemptOnRetry,
            PackageUsesAssetsOnTheMergeCommit,
            OnlyPublishedVersionTagsWithBothAssetsIndicatePackaging,
            LaterReleaseIncludesThePullRequestOnlyWhenItsTagContainsTheMerge,
            PartialReadFailureIsNotAnEmptyQueue,
            MarkupIsEscapedAndOnlyGitHubSourcesAreShown,
            BoardAndCardRenderLabeledStatesWithTheSameLocalTheme,
            OnlyExplicitStatesAreBadgesAndUnknownStatesAreNeutral,
            WatchErrorWritesTheSessionCardAndStops,
            WatchStopFreezesTheCardWithoutAnotherRead,
            DefaultBoardPagesOpenIssuesAndExpandsEveryLinkedPullRequest,
            MultipleWorkflowsKeepRunAndJobStatesSeparateOnPartialFailure,
            NoRunsUnavailableAndEmptyBoardAreDistinct,
            BoardWatchStopsAfterThirtySnapshots,
            StoppingTheBoardKeepsAPrivateAtomicallyReplacedSnapshot,
            CliHelpAndInvalidArgumentsFinishBeforeAnyRead,
            MissingIssueReportsTheRequestedNumber,
            FailedGitHubResponsesOnlyExposeSafeDiagnostics,
            MalformedDataDoesNotBecomeAReportedOutcome,
            GitHubCommandPreservesLiteralArguments,
        ];
        int failures = 0;
        foreach (Action test in tests)
        {
            try
            {
                test();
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

    private static JsonArray Nodes(params JsonObject[] items) =>
        new(items.Select(item => item.DeepClone()).ToArray());

    private static JsonObject Refs(params JsonObject[] items) =>
        new() { ["totalCount"] = items.Length, ["nodes"] = Nodes(items) };

    private static JsonObject Issue(params JsonObject[] pulls) => new()
    {
        ["__typename"] = "Issue", ["number"] = 3, ["url"] = Url + "/issues/3",
        ["state"] = "OPEN", ["title"] = "Resize panes",
        ["assignees"] = Refs(new JsonObject { ["login"] = "worker" }),
        ["closedByPullRequestsReferences"] = Refs(pulls),
    };

    private static JsonObject Pr(int number = 13, string title = "Fix sizing", string state = "OPEN",
        string repository = Repo, string branch = Branch) => new()
    {
        ["__typename"] = "PullRequest", ["number"] = number, ["url"] = $"https://github.com/{repository}/pull/{number}",
        ["state"] = state, ["isDraft"] = true, ["title"] = title, ["headRefName"] = branch, ["baseRefName"] = "main",
        ["repository"] = new JsonObject { ["nameWithOwner"] = repository },
        ["headRepository"] = new JsonObject { ["nameWithOwner"] = Repo },
        ["headRefOid"] = Head, ["mergeCommit"] = new JsonObject { ["oid"] = Merge },
        ["reviewDecision"] = "REVIEW_REQUIRED", ["mergeStateStatus"] = "BLOCKED",
        ["autoMergeRequest"] = new JsonObject { ["enabledAt"] = Now }, ["closingIssuesReferences"] = Refs(Issue()),
    };

    private static JsonObject Job(string status = "completed", string? conclusion = "failure",
        string? started = Started, string? completed = Completed) => new()
    {
        ["name"] = "macOS build and test", ["html_url"] = Url + "/actions/runs/50/job/27",
        ["status"] = status, ["conclusion"] = conclusion, ["created_at"] = Created,
        ["started_at"] = started, ["completed_at"] = completed,
    };

    private static JsonObject Run(int id = 50, string name = "CI", int attempt = 2,
        string status = "completed", string? conclusion = "success", string repository = Repo) => new()
    {
        ["name"] = name, ["run_number"] = 4, ["id"] = id, ["run_attempt"] = attempt,
        ["html_url"] = $"{Url}/actions/runs/{id}", ["status"] = status, ["conclusion"] = conclusion,
        ["head_repository"] = new JsonObject { ["full_name"] = repository },
        ["pull_requests"] = new JsonArray(), ["created_at"] = Created,
    };

    private static JsonObject Release(string tag = "v1.2.3", string? sha = null,
        bool draft = false, string? published = Now)
    {
        string archive = $"TeBeCoTerm-{tag}-macOS-arm64.zip";
        return new JsonObject
        {
            ["tagName"] = tag, ["url"] = Url + "/releases/tag/" + tag,
            ["isDraft"] = draft, ["publishedAt"] = published, ["tagCommit"] = new JsonObject { ["oid"] = sha ?? Merge },
            ["releaseAssets"] = Refs(new JsonObject { ["name"] = archive }, new JsonObject { ["name"] = archive + ".sha256" }),
        };
    }

    private static JsonObject BoardPage(JsonObject[]? opened = null, JsonObject[]? closed = null, string? after = null) =>
        new()
        {
            ["open"] = new JsonObject
            {
                ["nodes"] = Nodes(opened ?? []),
                ["pageInfo"] = new JsonObject { ["hasNextPage"] = after != null, ["endCursor"] = after },
            },
            ["recent"] = Refs(closed ?? []), ["latestRelease"] = null,
        };

    // Every attempted read consumes one expected gh api argument list. Unexpected and missing requests fail the fixture.
    private sealed class Reads
    {
        private readonly Queue<(string[] Args, string? QueryField, Func<JsonObject> Reply)> requests = new();

        private void Graph(string field, JsonObject response, params string[] variables) =>
            requests.Enqueue((["graphql", "-f", "", .. variables], field, () => response));

        private void Query(string field, JsonObject repository, params string[] variables) =>
            Graph(field, new JsonObject { ["data"] = new JsonObject { ["repository"] = repository } }, variables);

        public void Selection(int number, JsonObject? target, JsonObject? latest = null) =>
            Query("issueOrPullRequest", new JsonObject { ["issueOrPullRequest"] = target, ["latestRelease"] = latest },
                "-F", $"n={number}");

        public void SelectionError(int number, string message) =>
            Graph("issueOrPullRequest", new JsonObject { ["errors"] = Nodes(new JsonObject { ["message"] = message }) },
                "-F", $"n={number}");

        public void Board(JsonObject page, string? after = null) =>
            Query("issues(", page, after is null ? ["-F", "first=true"] : ["-F", "first=false", "-f", $"after={after}"]);

        public void ByTag(string tag, JsonObject release) =>
            Query("release(tagName:", new JsonObject { ["release"] = release }, "-f", $"tag={tag}");

        public void Compare(string tip, string status) =>
            requests.Enqueue(([$"repos/{Repo}/compare/{Merge}...{tip}?per_page=1"], null, () => new() { ["status"] = status }));

        private void Actions(string path, Func<JsonObject> reply, params string[] fields) =>
            requests.Enqueue((["--method", "GET", $"repos/{Repo}/actions/{path}", .. fields], null, reply));

        public void Ci(JsonObject[]? runs = null, string branch = Branch, string? error = null) =>
            Actions("runs", () => error is null ? new() { ["workflow_runs"] = Nodes(runs ?? []) } : throw new GithubStatus.ReadError(error),
                "-f", $"head_sha={Head}", "-f", $"branch={branch}", "-f", "per_page=100");

        public void Jobs(int id = 50, int attempt = 2, JsonObject[]? jobs = null, string? error = null) =>
            Actions($"runs/{id}/attempts/{attempt}/jobs",
                () => error is null ? new() { ["jobs"] = Nodes(jobs ?? []) } : throw new GithubStatus.ReadError(error),
                "-f", "per_page=100");

        public void Packages(string sha, params JsonObject[] runs) =>
            Actions("workflows/release.yml/runs", () => new() { ["workflow_runs"] = Nodes(runs) },
                "-f", "event=push", "-f", $"head_sha={sha}", "-f", "per_page=100");

        public JsonObject Read(string[] actual)
        {
            if (!requests.TryDequeue(out var expected))
                throw new InvalidOperationException($"Unexpected request: {string.Join(" ", actual)}");
            Equal(expected.Args.Length, actual.Length);
            for (int i = 0; i < actual.Length; i++)
            {
                if (i == 2 && expected.QueryField != null)
                {
                    Contains(actual[i], "query=");
                    Contains(actual[i], expected.QueryField);
                }
                else Equal(expected.Args[i], actual[i]);
            }
            return expected.Reply();
        }

        public void Verify() => Equal(0, requests.Count);
    }

    private static string Preview(Reads reads, int? number = null, bool watch = false, bool customOutput = false,
        string? expectedError = null, Action<TimeSpan, string>? sleep = null)
    {
        var folder = Directory.CreateTempSubdirectory("github-status-fixture-");
        try
        {
            string path = customOutput ? Path.Combine(folder.FullName, "status.html")
                : Path.Combine(folder.FullName, "github-status", $"{number?.ToString() ?? "board"}.html");
            List<string> args = [];
            if (number.HasValue) args.Add(number.Value.ToString());
            if (watch) args.Add("--watch");
            if (customOutput) args.AddRange(["--output", path]);

            var widget = new GithubStatus(reads.Read, () => Now, delay =>
            {
                if (sleep == null) throw new InvalidOperationException("Unexpected watch sleep");
                sleep(delay, path);
            });
            using var output = new StringWriter();
            using var error = new StringWriter();
            int exit = widget.Run(args.ToArray(), output, error, customOutput ? null : folder.FullName);
            Equal(expectedError ?? "", error.ToString().TrimEnd());
            Equal(expectedError == null ? 0 : 1, exit);
            Equal(path + output.NewLine, output.ToString());
            reads.Verify();
            return File.ReadAllText(path);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'");
    }

    private static void Contains(string text, string expected)
    {
        if (!text.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Missing '{expected}'");
    }

    private static void Excludes(string text, string unexpected)
    {
        if (text.Contains(unexpected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Unexpected '{unexpected}'");
    }

    private static string Between(string text, string start, string end)
    {
        int begin = text.IndexOf(start, StringComparison.Ordinal);
        if (begin < 0) throw new InvalidOperationException($"Missing '{start}'");
        begin += start.Length;
        int finish = text.IndexOf(end, begin, StringComparison.Ordinal);
        if (finish < 0) throw new InvalidOperationException($"Missing '{end}' after '{start}'");
        return text[begin..finish];
    }

    private static string Section(string html, string heading) => Between(html, $"<h2>{heading}</h2><dl>", "</dl>");

    private static void SelectsLinkedWorkInBothDirections()
    {
        foreach (var (number, target) in new[] { (3, Issue(Pr())), (13, Pr()) })
        {
            var reads = new Reads();
            reads.Selection(number, target);
            reads.Ci();
            reads.Packages(Head);
            string work = Section(Preview(reads, number), "Work");
            foreach (Row row in new Row[] {
                new("PR #13", "Fix sizing", Url + "/pull/13", "draft"),
                new("Issue #3", "Resize panes · @worker", Url + "/issues/3", "open issue"),
                new("Review", "review required"), new("Merge", "blocked · auto-merge enabled") })
                Contains(work, GithubStatus.Display(row));
        }
    }

    private static void MissingAmbiguousAndExternalPullRequestsNeverReadBuilds()
    {
        foreach (var (issue, message) in new[] {
            (Issue(), "No linked fixing PR"), (Issue(Pr(), Pr(14)), "Select a PR"),
            (Issue(Pr(repository: "other/repo")), "another repository") })
        {
            var reads = new Reads();
            reads.Selection(3, issue);
            string html = Preview(reads, 3);
            string headings = string.Join(", ", Regex.Matches(html, "<h2>([^<]+)</h2>").Select(m => m.Groups[1].Value));
            Equal("Work, Repository", headings);
            Contains(Section(html, "Work"), message);
        }
    }

    private static void JobClockUsesOnlyApplicableTimestamps()
    {
        foreach (var (job, status, value) in new[] {
            (Job(), "failure", "Queue 10s · Build 30s"),
            (Job("queued", null), "queued", "Queue 1m 25s · Build —"),
            (Job("in_progress", null), "in progress", "Queue 10s · Build 1m 15s"),
            (Job(conclusion: "skipped"), "skipped", "Queue — · Build —"),
            (Job(conclusion: "cancelled", started: null), "cancelled", "Queue — · Build —"),
            (Job(started: "0001-01-01T00:00:00Z"), "failure", "Queue — · Build —"),
            (Job(completed: null), "failure", "Queue 10s · Build —") })
        {
            var row = GithubStatus.JobRow(job, Now);
            Equal((status, value), (row.Status, row.Value));
        }
    }

    private static void CiReadsTheHeadAndSelectedAttempt()
    {
        var unrelated = Run(id: 78);
        unrelated["pull_requests"] = Nodes(new JsonObject { ["number"] = 14 });
        var reads = new Reads();
        reads.Selection(13, Pr());
        reads.Ci([unrelated, Run(id: 79, repository: "fork/repo"), Run()]);
        reads.Jobs(jobs: [Job()]);
        reads.Packages(Head);
        string ci = Section(Preview(reads, 13), "GitHub Actions");
        Contains(ci, "attempt 2");
        Contains(ci, "Build 30s");
    }

    private static void QueueBeforeFirstJobExcludesTimeSinceOriginalAttemptOnRetry()
    {
        foreach ((int attempt, string note) in new[] { (1, "Not reported yet · Queue 1m 25s"), (2, "Not reported yet") })
        {
            var reads = new Reads();
            reads.Selection(13, Pr());
            reads.Ci([Run(attempt: attempt, status: "queued", conclusion: null)]);
            reads.Jobs(attempt: attempt);
            reads.Packages(Head);
            Contains(Section(Preview(reads, 13), "GitHub Actions"), GithubStatus.Display(new Row("Jobs", note)));
        }
    }

    private static void PackageUsesAssetsOnTheMergeCommit()
    {
        var tagged = Run(name: "Release");
        tagged["head_branch"] = "v1.2.3";
        var reads = new Reads();
        reads.Selection(13, Pr(state: "MERGED"), Release("v2.0.0", "unrelated"));
        reads.Ci();
        reads.Packages(Merge, tagged);
        reads.Jobs();
        reads.ByTag("v1.2.3", Release());
        reads.Compare("unrelated", "diverged");
        string packaging = Section(Preview(reads, 13), "Packaging");
        Contains(packaging, "v1.2.3 · arm64 ZIP + SHA-256");
        Excludes(packaging, "v2.0.0");
    }

    private static void OnlyPublishedVersionTagsWithBothAssetsIndicatePackaging()
    {
        var noChecksum = Release();
        noChecksum["releaseAssets"]!["nodes"]!.AsArray().RemoveAt(1);
        foreach (var candidate in new JsonObject?[] { null, Release(draft: true), Release(published: null), noChecksum, Release("nightly") })
        {
            var reads = new Reads();
            reads.Selection(3, Issue(), candidate);
            Excludes(Section(Preview(reads, 3), "Repository"), "arm64 ZIP + SHA-256");
        }
        var unrelated = new Reads();
        unrelated.Selection(13, Pr(), Release());
        unrelated.Ci();
        unrelated.Packages(Head);
        Excludes(Section(Preview(unrelated, 13), "Packaging"), "v1.2.3");
    }

    private static void LaterReleaseIncludesThePullRequestOnlyWhenItsTagContainsTheMerge()
    {
        foreach (var (status, includes) in new[] { ("ahead", "Yes"), ("behind", "No"), ("diverged", "No") })
        {
            var reads = new Reads();
            reads.Selection(13, Pr(state: "MERGED"), Release(sha: Head));
            reads.Ci();
            reads.Packages(Merge);
            reads.Compare(Head, status);
            Contains(Section(Preview(reads, 13), "Repository"), GithubStatus.Display(new Row("v1.2.3 includes PR #13?", includes)));
        }
    }

    private static void PartialReadFailureIsNotAnEmptyQueue()
    {
        var reads = new Reads();
        reads.Selection(13, Pr(), Release());
        reads.Ci(error: "rate limited");
        reads.Packages(Head);
        string html = Preview(reads, 13, expectedError: "rate limited");
        Equal(GithubStatus.Display(new Row("Unavailable", "rate limited")), Section(html, "GitHub Actions"));
        Contains(Section(html, "Work"), "PR #13");
        Contains(Section(html, "Repository"), "v1.2.3");
    }

    private static void MarkupIsEscapedAndOnlyGitHubSourcesAreShown()
    {
        string markup = GithubStatus.Display(new Row("</dt>", "<img src=x>", "javascript:alert(1)"));
        Contains(markup, "&lt;img src=x&gt;");
        Contains(markup, "&lt;/dt&gt;");
        Excludes(markup, "javascript:");
        var reads = new Reads();
        var issue = Issue();
        issue["title"] = "<img src=x>";
        issue["url"] = "javascript:alert(1)";
        reads.Selection(3, issue);
        string html = Preview(reads, 3);
        Contains(html, "&lt;img src=x&gt;");
        Excludes(html, "javascript:");
        Excludes(html, "http-equiv");
    }

    private static void BoardAndCardRenderLabeledStatesWithTheSameLocalTheme()
    {
        var card = new Reads();
        card.Selection(13, Pr(state: "MERGED"));
        card.Ci([Run()]);
        card.Jobs(jobs: [Job(), Job("queued", null)]);
        card.Packages(Merge);
        var board = new Reads();
        board.Board(BoardPage([Issue(Pr(state: "MERGED"))]));
        board.Ci([Run()]);
        board.Jobs(jobs: [Job(), Job("queued", null)]);
        string boardHtml = Preview(board);
        Contains(boardHtml, "<span class=\"badge done\">PR #13 · merged</span>");
        foreach (var html in new[] { boardHtml, Preview(card, 13) })
        {
            foreach (var (tone, label) in new[] { ("done", "merged"), ("success", "success"), ("danger", "failure"), ("attention", "queued") })
                Contains(html, $"<span class=\"badge {tone}\">{label}</span>");
            Contains(html, "Queue 10s · Build 30s");
            Contains(html, "@media (prefers-color-scheme: dark)");
            Excludes(html, "rel=\"stylesheet\"");
        }
    }

    private static void OnlyExplicitStatesAreBadgesAndUnknownStatesAreNeutral()
    {
        foreach (var title in new[] { "success", "merged", "failure" })
            Excludes(GithubStatus.Display(new Row("Title", title)), "class=\"badge");
        var reads = new Reads();
        reads.Selection(13, Pr());
        reads.Ci();
        reads.Packages(Head);
        Contains(Section(Preview(reads, 13), "Work"), "<span class=\"badge neutral\">draft</span>");
        foreach (var state in new[] { "cancelled", "skipped", "<unexpected>" })
        {
            string markup = GithubStatus.Display(new Row("Run", "", Status: state));
            Contains(markup, "class=\"badge neutral\"");
            Excludes(markup, "<unexpected>");
            if (state == "<unexpected>") Contains(markup, "&lt;unexpected&gt;");
        }
    }

    private static void WatchErrorWritesTheSessionCardAndStops()
    {
        var reads = new Reads();
        reads.SelectionError(3, "auth required");
        string html = Preview(reads, 3, watch: true, expectedError: "auth required");
        Contains(html, "Unavailable");
        Excludes(html, "http-equiv");
    }

    private static void WatchStopFreezesTheCardWithoutAnotherRead()
    {
        var reads = new Reads();
        reads.Selection(3, Issue());
        int sleeps = 0;
        string html = Preview(reads, 3, watch: true, customOutput: true, sleep: (delay, path) =>
        {
            sleeps++;
            Equal(TimeSpan.FromSeconds(60), delay);
            Contains(File.ReadAllText(path), "http-equiv=\"refresh\"");
            File.WriteAllText(Path.ChangeExtension(path, ".stop"), "");
        });
        Equal(1, sleeps);
        Excludes(html, "http-equiv=\"refresh\"");
    }

    private static void DefaultBoardPagesOpenIssuesAndExpandsEveryLinkedPullRequest()
    {
        var other = Pr(14, "Second PR", state: "MERGED", branch: "second");
        var foreign = Pr(repository: "other/repo");
        var unlinked = Issue();
        unlinked["number"] = 5;
        unlinked["title"] = "<unfinished>";
        var shared = Issue(Pr(), foreign);
        shared["number"] = 2;
        var reads = new Reads();
        reads.Board(BoardPage([unlinked], [shared], after: "next"));
        reads.Board(BoardPage([Issue(Pr(), other)]), after: "next");
        reads.Ci([Run(name: "result for PR 13")]);
        reads.Jobs();
        reads.Ci([Run(id: 51, name: "result for PR 14")], branch: "second");
        reads.Jobs(id: 51);
        string html = Preview(reads);
        Contains(html, "Open issues (2)");
        Contains(html, "Recently closed (1 of 1)");
        string active = Between(html, "<details class=\"issue\" id=\"issue-3\">", "id=\"issue-5\"");
        string summary = Between(active, "<summary>", "</summary>");
        Contains(summary, "PR #13 · draft");
        Contains(summary, "PR #14 · merged");
        Contains(active, "result for PR 13");
        Contains(active, "result for PR 14");
        string unlinkedSummary = Between(html, "id=\"issue-5\">", "</summary>");
        Contains(unlinkedSummary, "No linked PR");
        Contains(unlinkedSummary, "&lt;unfinished&gt;");
        Contains(html, "another repository");
    }

    private static void MultipleWorkflowsKeepRunAndJobStatesSeparateOnPartialFailure()
    {
        var reads = new Reads();
        reads.Selection(13, Pr());
        reads.Ci([Run(100, "Lint"), Run(101, "Build", status: "in_progress", conclusion: null),
            Run(102, "Checks", status: "queued", conclusion: null)]);
        reads.Jobs(100, error: "forbidden");
        reads.Jobs(101, jobs: [Job("in_progress", null)]);
        reads.Jobs(102);
        reads.Packages(Head);
        string actions = Section(Preview(reads, 13, expectedError: "Lint #4: forbidden"), "GitHub Actions");
        Row[] expected = [
            new("Lint #4 · attempt 2", "", Url + "/actions/runs/100", "success"),
            new("Jobs unavailable", "forbidden"),
            new("Build #4 · attempt 2", "", Url + "/actions/runs/101", "in progress"),
            new("macOS build and test", "Queue 10s · Build 1m 15s", Url + "/actions/runs/50/job/27", "in progress"),
            new("Checks #4 · attempt 2", "", Url + "/actions/runs/102", "queued"),
            new("Jobs", "Not reported yet"),
        ];
        Equal(string.Concat(expected.Select(GithubStatus.Display)), actions);
    }

    private static void NoRunsUnavailableAndEmptyBoardAreDistinct()
    {
        var noRuns = new Reads();
        noRuns.Board(BoardPage([Issue(Pr())]));
        noRuns.Ci();
        Contains(Preview(noRuns), "No matching runs");
        var unavailable = new Reads();
        unavailable.Board(BoardPage([Issue(Pr())]));
        unavailable.Ci(error: "rate limit");
        string html = Preview(unavailable, expectedError: "PR #13: rate limit");
        Contains(html, "Actions unavailable");
        Excludes(html, "No matching runs");
        var empty = new Reads();
        empty.Board(BoardPage());
        html = Preview(empty);
        Contains(html, "No open issues.");
        Contains(html, "No closed issues.");
    }

    private static JsonObject BoardWithTitle(string title)
    {
        var issue = Issue();
        issue["title"] = title;
        return BoardPage([issue]);
    }

    private static void BoardWatchStopsAfterThirtySnapshots()
    {
        var reads = new Reads();
        for (int i = 1; i <= 30; i++) reads.Board(BoardWithTitle($"snapshot [{i}]"));

        int sleeps = 0;
        string frozen = Preview(reads, watch: true, sleep: (delay, path) =>
        {
            sleeps++;
            Equal(TimeSpan.FromSeconds(60), delay);
            string current = File.ReadAllText(path);
            Contains(current, $"snapshot [{sleeps}]");
            Contains(current, "data-live=\"yes\"");
            if (sleeps != 1) return;
            Contains(current, "location.protocol === 'file:'");
            Contains(current, "location.reload()");
            Contains(current, "fetch(location.href");
            Contains(current, ".issue[open]");
            Contains(current, ".focus({preventScroll:true})");
            Contains(current, "dataset.live === 'yes'");
            Contains(current, "setTimeout(refreshBoard, 30000)");
            Excludes(current, "http-equiv=\"refresh\"");
        });
        Equal(29, sleeps);
        Contains(frozen, "snapshot [30]");
        Contains(frozen, "data-live=\"no\"");
        Excludes(frozen, "setTimeout(refreshBoard");
    }

    private static void StoppingTheBoardKeepsAPrivateAtomicallyReplacedSnapshot()
    {
        var reads = new Reads();
        reads.Board(BoardWithTitle("First snapshot"));
        reads.Board(BoardWithTitle("Second snapshot"));
        int sleeps = 0;
        FileStream? first = null;
        try
        {
            string frozen = Preview(reads, watch: true, sleep: (delay, path) =>
            {
                sleeps++;
                if (!OperatingSystem.IsWindows())
                    Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
                Equal(1, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
                if (sleeps == 1)
                {
                    first = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    return;
                }
                Equal(2, sleeps);
                using var firstContents = new StreamReader(first!);
                Contains(firstContents.ReadToEnd(), "First snapshot");
                Contains(File.ReadAllText(path), "Second snapshot");
                File.WriteAllText(Path.ChangeExtension(path, ".stop"), "");
            });
            Equal(2, sleeps);
            Contains(frozen, "Second snapshot");
            Contains(frozen, "data-live=\"no\"");
            Excludes(frozen, "setTimeout(refreshBoard");
        }
        finally
        {
            first?.Dispose();
        }
    }

    private static void CliHelpAndInvalidArgumentsFinishBeforeAnyRead()
    {
        var widget = new GithubStatus(new Reads().Read, () => Now,
            _ => throw new InvalidOperationException("Unexpected watch sleep"));
        foreach (var help in new[] { "-h", "--help" })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            Equal(0, widget.Run([help], output, error, null));
            Contains(output.ToString(), "--watch");
            Contains(output.ToString(), "--output");
            Equal("", error.ToString());
        }

        string[][] invalid = [[], ["--unknown"], ["--output"], ["0"], ["-1"], ["not-a-number"],
            ["3", "4"], ["3", "--output", "preview.txt"]];
        foreach (var args in invalid)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            Equal(2, widget.Run(args, output, error, null));
            Equal("", output.ToString());
            if (string.IsNullOrWhiteSpace(error.ToString()))
                throw new InvalidOperationException($"Missing CLI diagnostic for [{string.Join(", ", args)}]");
        }
    }

    private static void MissingIssueReportsTheRequestedNumber()
    {
        var reads = new Reads();
        reads.Selection(29, null);
        string message = $"No accessible issue or PR #29 in {Repo}";
        string html = Preview(reads, 29, expectedError: message);
        Contains(Section(html, "GitHub"), GithubStatus.Display(new Row("Unavailable", message)));
    }

    private static void FailedGitHubResponsesOnlyExposeSafeDiagnostics()
    {
        (int exit, string stdout, string stderr, string expected)[] cases = [
            (1, "private fixture stdout", "HTTP 403 forbidden, private fixture stderr", "forbidden"),
            (3, "private fixture stdout", "Erreur inconnue, private fixture stderr", "gh exited with status 3"),
            (1, """{"errors":[{"type":"NOT_FOUND","message":"Objet introuvable"}]}""", "private fixture stderr", "not found"),
            (0, "{invalid private fixture JSON", "", "GitHub returned invalid JSON"),
        ];
        foreach (var (exit, stdout, stderr, expected) in cases)
        {
            try
            {
                GithubStatus.ParseResponse(exit, stdout, stderr);
                throw new InvalidOperationException("Failed GitHub response was accepted");
            }
            catch (GithubStatus.ReadError error)
            {
                Equal(expected, error.Message);
            }
        }

        foreach (var (diagnostic, expected) in new[] {
            ("rate limit reached (private fixture data)", "rate limited"),
            ("Erreur inconnue (private fixture data)", "GitHub GraphQL request failed") })
        {
            var reads = new Reads();
            reads.SelectionError(3, diagnostic);
            string html = Preview(reads, 3, expectedError: expected);
            Contains(Section(html, "GitHub"), GithubStatus.Display(new Row("Unavailable", expected)));
            Excludes(html, "private fixture data");
        }
    }

    private static void MalformedDataDoesNotBecomeAReportedOutcome()
    {
        const string invalid = "GitHub returned an unexpected response";
        var comparison = new Reads();
        comparison.Selection(13, Pr(state: "MERGED"), Release(sha: Head));
        comparison.Ci();
        comparison.Packages(Merge);
        comparison.Compare(Head, "unknown");
        Contains(Section(Preview(comparison, 13, expectedError: invalid), "Repository"), $"Unavailable: {invalid}");

        var malformed = new Reads();
        var issue = Issue();
        issue["number"] = "<bad>";
        malformed.Selection(3, issue);
        Contains(Section(Preview(malformed, 3, expectedError: invalid), "GitHub"), invalid);

        var partial = new Reads();
        partial.Selection(13, Pr());
        partial.Ci([Run(name: "workflow\nprivate fixture log text")]);
        partial.Jobs(error: "forbidden");
        partial.Packages(Head);
        Contains(Section(Preview(partial, 13, expectedError: "Workflow run 50: forbidden"), "GitHub Actions"), "Jobs unavailable");
    }

    private static void GitHubCommandPreservesLiteralArguments()
    {
        string[] fields = ["--method", "GET", $"repos/{Repo}/actions/runs", "-f", "branch=space & punctuation"];
        var info = GithubStatus.GhStartInfo(fields);
        Equal("gh", info.FileName);
        Equal(false, info.UseShellExecute);
        Equal(true, info.RedirectStandardOutput && info.RedirectStandardError);
        Equal("1", info.Environment["GH_PROMPT_DISABLED"]);
        string[] expected = ["api", "--hostname", "github.com", .. fields];
        Equal(true, expected.SequenceEqual(info.ArgumentList, StringComparer.Ordinal));
    }
}
