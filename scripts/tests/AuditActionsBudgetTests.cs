#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=AuditActionsBudgetTests
#:include ../audit_actions_budget.cs

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class AuditActionsBudgetTests
{
    private const long Upstream = 1486960816;
    private const string Runs = "repos/tebeco/TeBeCoTerm/actions/runs";
    private const string RunsQuery = Runs + "?created=2026-12-08T12%3A00%3A00Z..2026-12-09T12%3A00%3A00Z&per_page=100&page=1";
    private const string Start = "2026-12-09T10:00:00Z";
    private const string Finish = "2026-12-09T10:02:30Z";
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    internal static int Main(string[] args)
    {
        Action[] tests = [
            GetOnlyRequest, UpstreamPushAndAllAttempts, ForkExecutionAndSameRepoPrEvent,
            ApprovalAndSkippedJobs, UnknownOriginAndAssignedJob, OtherRepositoryRejected,
            ReleaseRefsAndExactWorkflowNames, PaginationAndDuplicateDetection, InconsistentListings,
            RequestBudget, RunWindowAndJobOwnership, LargeIntegerIds, MalformedCompletedConclusions,
            StatusAndTiming, OperatorSignals
        ];
        foreach (var test in tests)
        {
            try { test(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{test.Method.Name} failed: {ex}");
                return 1;
            }
        }
        Console.WriteLine($"{tests.Length} Actions budget tests passed.");
        return 0;
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"expected <{expected}>, got <{actual}>");
    }

    private static void Invalid(string message, Action action)
    {
        try { action(); }
        catch (InvalidDataException ex) when (ex.Message.Contains(message, StringComparison.Ordinal)) { return; }
        throw new Exception($"expected invalid data with message containing <{message}>");
    }

    private static JsonObject Workflow(long id = 10, long? head = Upstream, string branch = "main",
                                       string path = ".github/workflows/ci.yml", string trigger = "push",
                                       long repository = Upstream, string created = Start) => new()
    {
        ["id"] = id, ["repository"] = new JsonObject { ["id"] = repository },
        ["head_repository"] = head.HasValue ? new JsonObject { ["id"] = head.Value } : null,
        ["head_branch"] = branch, ["event"] = trigger, ["path"] = path, ["created_at"] = created
    };

    private static JsonObject Job(long id = 20, long run = 10, long? runner = 5, string status = "completed",
                                  string? conclusion = "success", string? start = Start, string? end = Finish) => new()
    {
        ["id"] = id, ["run_id"] = run, ["runner_id"] = runner, ["status"] = status,
        ["conclusion"] = conclusion, ["started_at"] = start, ["completed_at"] = end
    };

    private static JsonElement Page(string key, IEnumerable<JsonObject> rows, int? total = null)
    {
        var items = rows.ToArray();
        return JsonSerializer.SerializeToElement(new Dictionary<string, object>
        {
            [key] = items, ["total_count"] = total ?? items.Length
        });
    }

    private static AuditActionsBudget.Result Audit(JsonObject[] runs, params (BigInteger Run, JsonObject[] Jobs)[] jobs)
    {
        var responses = new Queue<(string Endpoint, JsonElement Data)>();
        responses.Enqueue((RunsQuery, Page("workflow_runs", runs)));
        foreach (var (run, items) in jobs)
            responses.Enqueue(($"{Runs}/{run}/jobs?filter=all&per_page=100&page=1", Page("jobs", items)));
        var result = AuditActionsBudget.Audit(endpoint =>
        {
            var (expected, data) = responses.Dequeue();
            Equal(expected, endpoint);
            return data;
        }, Now);
        Equal(0, responses.Count);
        return result;
    }

    private static void Counters(AuditActionsBudget.Result result, int count, double seconds,
                                 params (BigInteger, BigInteger)[] unexpected)
    {
        Equal(count, result.Count);
        Equal(seconds, result.Seconds);
        Equal(true, result.Unexpected.SequenceEqual(unexpected));
    }

    private static void GetOnlyRequest()
    {
        var request = AuditActionsBudget.GetRequest(RunsQuery);
        Equal("gh", request.FileName);
        Equal(false, request.UseShellExecute);
        Equal(true, request.ArgumentList.SequenceEqual(["api", "--hostname", "github.com", "--method", "GET", RunsQuery],
                                                        StringComparer.Ordinal));
    }

    private static void UpstreamPushAndAllAttempts() =>
        Counters(Audit([Workflow()], (10, [Job(), Job(21, status: "in_progress", conclusion: null,
            start: "2026-12-09T11:58:00Z", end: null)])), 2, 270);

    private static void ForkExecutionAndSameRepoPrEvent() =>
        Counters(Audit([Workflow(head: 123), Workflow(11, trigger: "pull_request_target")],
            (10, [Job()]), (11, [Job(21, 11)])), 2, 300, (10, 20), (11, 21));

    private static void ApprovalAndSkippedJobs() =>
        Counters(Audit([Workflow(head: 123)], (10, [Job(runner: null, status: "waiting", conclusion: null),
            Job(21, runner: 0, conclusion: "skipped")])), 0, 0);

    private static void UnknownOriginAndAssignedJob() =>
        Counters(Audit([Workflow(head: null)], (10, [Job(status: "queued", start: null, end: null)])), 1, 0, (10, 20));

    private static void OtherRepositoryRejected() =>
        Invalid("different repository", () => Audit([Workflow(repository: 123)]));

    private static void ReleaseRefsAndExactWorkflowNames()
    {
        const string release = ".github/workflows/release.yml";
        Counters(Audit([Workflow(branch: "v1.0", path: release), Workflow(11, path: release)],
            (10, [Job()]), (11, [Job(21, 11)])), 2, 300, (11, 21));
        foreach (var run in new[] { Workflow(branch: "V1", path: release), Workflow(branch: ""),
                                    Workflow(trigger: "Push"), Workflow(path: ".github/workflows/CI.yml") })
            Counters(Audit([run], (10, [Job()])), 1, 150, (10, 20));
    }

    private static void PaginationAndDuplicateDetection()
    {
        var first = Enumerable.Range(1, 100).Select(i => Job(i)).ToArray();
        foreach (var last in new[] { 101, 100 })
        {
            int calls = 0;
            JsonElement Read(string endpoint)
            {
                calls++;
                Equal($"jobs?per_page=100&page={calls}", endpoint);
                return Page("jobs", calls == 1 ? first : [Job(last)], 101);
            }
            if (last == 101)
                Equal(101L, AuditActionsBudget.Collect(Read, "jobs", "jobs")[100].GetProperty("id").GetInt64());
            else
                Invalid("duplicate", () => AuditActionsBudget.Collect(Read, "jobs", "jobs"));
            Equal(2, calls);
        }
    }

    private static void InconsistentListings()
    {
        foreach (var (total, message) in new[] { (101, "incomplete"), (500, "audit limit"), (-1, "invalid count") })
            Invalid(message, () => AuditActionsBudget.Collect(_ => Page("jobs", [], total), "jobs", "jobs"));

        JsonElement Read(string endpoint) => endpoint.EndsWith("page=1", StringComparison.Ordinal)
            ? Page("jobs", Enumerable.Range(1, 100).Select(i => Job(i)), 101)
            : Page("jobs", [Job(101), Job(102)], 102);
        Invalid("count changed", () => AuditActionsBudget.Collect(Read, "jobs", "jobs"));

        var invalidId = Job();
        invalidId["id"] = true;
        Invalid("invalid GitHub ID", () => AuditActionsBudget.Collect(_ => Page("jobs", [invalidId]), "jobs", "jobs"));
    }

    private static void RequestBudget()
    {
        foreach (int total in new[] { 59, 60 })
        {
            int calls = 0;
            JsonElement Read(string endpoint)
            {
                calls++;
                if (endpoint.Contains("/jobs?", StringComparison.Ordinal))
                    return Page("jobs", []);
                return Page("workflow_runs", Enumerable.Range(1, total).Select(i => Workflow(i)));
            }
            if (total == 59)
                Counters(AuditActionsBudget.Audit(Read, Now), 0, 0);
            else
                Invalid("request budget", () => AuditActionsBudget.Audit(Read, Now));
            Equal(60, calls);
        }
    }

    private static void RunWindowAndJobOwnership()
    {
        foreach (string date in new[] { "2026-12-08T11:59:59Z", "2026-12-09T12:00:01Z" })
            Invalid("outside the requested window", () => Audit([Workflow(created: date)]));
        foreach (string date in new[] { "2026-12-08T12:00:00Z", "2026-12-09T12:00:00Z" })
            Counters(Audit([Workflow(created: date)], (10, [])), 0, 0);
        Invalid("different run", () => Audit([Workflow()], (10, [Job(run: 42)])));
    }

    private static void LargeIntegerIds()
    {
        const string runId = "18446744073709551616";
        const string jobId = "18446744073709551617";
        var run = Workflow(head: null);
        run["id"] = JsonNode.Parse(runId);
        var job = Job(status: "queued", start: null);
        job["run_id"] = JsonNode.Parse(runId);
        job["id"] = JsonNode.Parse(jobId);
        job["runner_id"] = JsonNode.Parse("18446744073709551618");
        var expectedRun = BigInteger.Parse(runId, CultureInfo.InvariantCulture);
        var result = Audit([run], (expectedRun, [job]));
        Counters(result, 1, 0, (expectedRun, BigInteger.Parse(jobId, CultureInfo.InvariantCulture)));
        var output = new StringWriter();
        Equal(1, AuditActionsBudget.Report(result, output));
        Equal(true, output.ToString().Contains($"/actions/runs/{runId}/job/{jobId}", StringComparison.Ordinal));
        foreach (string value in new[] { "1e2", "1.0", "0", "-1" })
        {
            run["id"] = JsonNode.Parse(value);
            Invalid("invalid GitHub ID", () => Audit([run]));
        }
    }

    private static void MalformedCompletedConclusions()
    {
        foreach (var value in new[] { "[]", "{}" })
        {
            var job = Job(runner: null);
            job["conclusion"] = JsonNode.Parse(value);
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Equal(2, AuditActionsBudget.Run([], endpoint => endpoint == RunsQuery
                ? Page("workflow_runs", [Workflow()]) : Page("jobs", [job]), Now, stdout, stderr));
            Equal("", stdout.ToString());
            Equal(true, stderr.ToString().StartsWith("INCOMPLETE: invalid job conclusion.", StringComparison.Ordinal));
            job["started_at"] = null;
            Counters(Audit([Workflow()], (10, [job])), 0, 0);
        }
    }

    private static void StatusAndTiming()
    {
        foreach (string status in new[] { "requested", "waiting", "pending", "queued" })
        {
            Counters(Audit([Workflow()], (10, [Job(runner: null, status: status), Job(21, status: status)])), 1, 0);
        }
        foreach (string conclusion in new[] { "success", "failure", "timed_out", "neutral" })
            Counters(Audit([Workflow()], (10, [Job(runner: 0, conclusion: conclusion)])), 1, 150);
        Counters(Audit([Workflow()], (10, [Job(runner: null, conclusion: "cancelled"),
            Job(21, runner: null, status: "in_progress", end: "2026-12-09T13:00:00Z")])), 1, 7200);
        Invalid("completion precedes start", () => Audit([Workflow()], (10, [Job(start: Finish, end: Start)])));
        Invalid("unknown job status", () => Audit([Workflow()], (10, [Job(status: "COMPLETED")])));
        Invalid("invalid runner assignment", () => Audit([Workflow()], (10, [Job(runner: -1)])));
    }

    private static void OperatorSignals()
    {
        foreach (var (result, code, message) in new (AuditActionsBudget.Result, int, string)[]
        {
            (new(29, 299 * 60, []), 0, "OK:"), (new(30, 0, []), 1, "REVIEW:"),
            (new(1, 300 * 60, []), 1, "REVIEW:"),
            (new(1, 0, [(10, 20)]), 1, "Unexpected origin or trigger: https://github.com/tebeco/TeBeCoTerm/actions/runs/10/job/20")
        })
        {
            var output = new StringWriter();
            Equal(code, AuditActionsBudget.Report(result, output));
            Equal(true, output.ToString().Contains(message, StringComparison.Ordinal));
        }

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Equal(0, AuditActionsBudget.Run([], endpoint =>
        {
            Equal(RunsQuery, endpoint);
            return Page("workflow_runs", []);
        }, Now.AddMilliseconds(800), stdout, stderr));
        Equal("Upstream runs created in the past 24h: 0 assigned/started jobs, 0.0 elapsed job minutes (not billing)."
            + Environment.NewLine + "OK: No audit threshold reached or unexpected execution found." + Environment.NewLine,
            stdout.ToString());
        Equal("", stderr.ToString());

        stdout.GetStringBuilder().Clear();
        Equal(2, AuditActionsBudget.Run(["unexpected"], _ => throw new Exception("extra request"), Now, stdout, stderr));
        Equal("", stdout.ToString());
        Equal(true, stderr.ToString().StartsWith("Usage:", StringComparison.Ordinal));
        stderr.GetStringBuilder().Clear();
        int calls = 0;
        JsonElement Read(string _) => ++calls switch
        {
            1 => Page("workflow_runs", [Workflow(), Workflow(11)]), 2 => Page("jobs", [Job()]),
            _ => Page("jobs", [], 1)
        };
        Equal(2, AuditActionsBudget.Run([], Read, Now, stdout, stderr));
        Equal("", stdout.ToString());
        Equal(true, stderr.ToString().StartsWith("INCOMPLETE: incomplete jobs page.", StringComparison.Ordinal));
    }
}
