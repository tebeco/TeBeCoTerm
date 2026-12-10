#!/usr/bin/env dotnet
#:property PublishAot=false

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

internal static class AuditActionsBudget
{
    private const string RunsEndpoint = "repos/tebeco/TeBeCoTerm/actions/runs";
    private const long RepositoryId = 1486960816;
    private const int PageSize = 100;
    private const int MaxPages = 5;
    private const int MaxRequests = 60;
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private static readonly HashSet<string> KnownStatuses = new(StringComparer.Ordinal)
        { "queued", "requested", "waiting", "pending", "in_progress", "completed" };
    private static readonly HashSet<string> ExecutedConclusions = new(StringComparer.Ordinal)
        { "success", "failure", "timed_out", "neutral" };

    internal sealed record Result(int Count, double Seconds, List<(BigInteger RunId, BigInteger JobId)> Unexpected);

    internal static int Main(string[] args) =>
        Run(args, ReadApi, DateTimeOffset.UtcNow, Console.Out, Console.Error);

    internal static int Run(string[] args, Func<string, JsonElement> readApi, DateTimeOffset now,
                            TextWriter output, TextWriter error)
    {
        if (args.Length != 0)
        {
            error.WriteLine("Usage: dotnet run --file scripts/audit_actions_budget.cs");
            return 2;
        }

        Result result;
        try
        {
            var snapshot = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
            result = Audit(readApi, snapshot);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Win32Exception
                                   or JsonException or KeyNotFoundException or InvalidOperationException
                                   or FormatException or TimeoutException)
        {
            error.WriteLine($"INCOMPLETE: {ex.Message}. Review upstream Actions manually.");
            return 2;
        }

        return Report(result, output);
    }

    internal static ProcessStartInfo GetRequest(string endpoint) => new("gh")
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        ArgumentList = { "api", "--hostname", "github.com", "--method", "GET", endpoint }
    };

    private static JsonElement ReadApi(string endpoint)
    {
        using var process = Process.Start(GetRequest(endpoint))
            ?? throw new IOException("could not start gh");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            Task.WhenAll(stdout, stderr, process.WaitForExitAsync())
                .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw new TimeoutException("GitHub GET request timed out");
        }

        if (process.ExitCode != 0)
            throw new IOException($"GitHub GET request failed (gh exit {process.ExitCode})");
        using var document = JsonDocument.Parse(stdout.GetAwaiter().GetResult());
        return document.RootElement.Clone();
    }

    private static bool TryInteger(JsonElement value, out BigInteger number)
    {
        number = default;
        return value.ValueKind == JsonValueKind.Number &&
            BigInteger.TryParse(value.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);
    }

    private static BigInteger PositiveId(JsonElement value) =>
        TryInteger(value, out var id) && id > 0
            ? id : throw new InvalidDataException("invalid GitHub ID");

    private static DateTimeOffset Timestamp(JsonElement value) =>
        DateTimeOffset.ParseExact(value.GetString() ?? "", TimestampFormat, CultureInfo.InvariantCulture,
                                  DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static string? Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static List<JsonElement> Collect(Func<string, JsonElement> read, string endpoint,
                                               string key, string query = "")
    {
        var rows = new List<JsonElement>();
        var seen = new HashSet<BigInteger>();
        string prefix = query.Length == 0 ? "" : query + "&";
        int? expected = null;
        for (int page = 1; page <= MaxPages; page++)
        {
            var data = read(FormattableString.Invariant($"{endpoint}?{prefix}per_page={PageSize}&page={page}"));
            var count = data.GetProperty("total_count");
            if (count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out int total)
                || total < 0 || total >= PageSize * MaxPages)
                throw new InvalidDataException($"{key} listing exceeds the audit limit or has an invalid count");
            if (expected.HasValue && total != expected)
                throw new InvalidDataException($"{key} count changed during pagination");
            expected = total;

            var batch = data.GetProperty(key);
            if (batch.ValueKind != JsonValueKind.Array || batch.GetArrayLength() != Math.Min(PageSize, total - rows.Count))
                throw new InvalidDataException($"incomplete {key} page");
            foreach (var row in batch.EnumerateArray())
            {
                if (!seen.Add(PositiveId(row.GetProperty("id"))))
                    throw new InvalidDataException($"duplicate entry in {key} listing");
                rows.Add(row);
            }
            if (rows.Count == total)
                return rows;
        }
        throw new InvalidDataException($"truncated {key} listing");
    }

    private static bool ExpectedOrigin(JsonElement run)
    {
        var head = run.GetProperty("head_repository");
        var branch = Text(run.GetProperty("head_branch"));
        var path = Text(run.GetProperty("path"));
        return head.ValueKind != JsonValueKind.Null && PositiveId(head.GetProperty("id")) == RepositoryId
            && string.Equals(Text(run.GetProperty("event")), "push", StringComparison.Ordinal)
            && !string.IsNullOrEmpty(branch)
            && (string.Equals(path, ".github/workflows/ci.yml", StringComparison.Ordinal)
                || (string.Equals(path, ".github/workflows/release.yml", StringComparison.Ordinal)
                    && branch.StartsWith("v", StringComparison.Ordinal)));
    }

    private static bool HasExecutedConclusion(JsonElement conclusion) => conclusion.ValueKind switch
    {
        JsonValueKind.Array or JsonValueKind.Object => throw new InvalidDataException("invalid job conclusion"),
        JsonValueKind.String => ExecutedConclusions.Contains(conclusion.GetString()!),
        _ => false
    };

    private static double? JobUsage(JsonElement job, DateTimeOffset now)
    {
        var status = Text(job.GetProperty("status"));
        var conclusion = job.GetProperty("conclusion");
        var runner = job.GetProperty("runner_id");
        BigInteger assigned = 0;
        if (runner.ValueKind != JsonValueKind.Null && (!TryInteger(runner, out assigned) || assigned < 0))
            throw new InvalidDataException("invalid runner assignment");
        if (status is null || !KnownStatuses.Contains(status))
            throw new InvalidDataException("unknown job status");

        var startValue = job.GetProperty("started_at");
        // Queued or skipped jobs can carry timestamps without ever executing.
        bool running = string.Equals(status, "in_progress", StringComparison.Ordinal);
        bool completed = string.Equals(status, "completed", StringComparison.Ordinal);
        bool started = startValue.ValueKind != JsonValueKind.Null
            && (running || (completed && HasExecutedConclusion(conclusion)));
        if (assigned == 0 && !started)
            return null;
        if (startValue.ValueKind == JsonValueKind.Null || !(running || completed))
            return 0;

        var start = Timestamp(startValue);
        var endValue = job.GetProperty("completed_at");
        var end = endValue.ValueKind == JsonValueKind.Null || endValue.ValueEquals("") ? now : Timestamp(endValue);
        if (end < start)
            throw new InvalidDataException("job completion precedes start");
        return Math.Max(0, ((end < now ? end : now) - start).TotalSeconds);
    }

    internal static Result Audit(Func<string, JsonElement> readApi, DateTimeOffset now)
    {
        int requests = 0;
        JsonElement Read(string endpoint)
        {
            if (++requests > MaxRequests)
                throw new InvalidDataException("audit request budget exceeded");
            return readApi(endpoint);
        }

        var start = now.AddHours(-24);
        string created = start.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture) + ".."
            + now.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        var runs = Collect(Read, RunsEndpoint, "workflow_runs", $"created={Uri.EscapeDataString(created)}");
        int count = 0;
        double seconds = 0;
        var unexpected = new List<(BigInteger, BigInteger)>();
        foreach (var run in runs)
        {
            if (PositiveId(run.GetProperty("repository").GetProperty("id")) != RepositoryId)
                throw new InvalidDataException("run belongs to a different repository");
            var createdAt = Timestamp(run.GetProperty("created_at"));
            if (createdAt < start || createdAt > now)
                throw new InvalidDataException("run outside the requested window");
            var runId = PositiveId(run.GetProperty("id"));
            bool expected = ExpectedOrigin(run);
            string jobs = FormattableString.Invariant($"{RunsEndpoint}/{runId}/jobs");
            foreach (var job in Collect(Read, jobs, "jobs", "filter=all"))
            {
                if (PositiveId(job.GetProperty("run_id")) != runId)
                    throw new InvalidDataException("job belongs to a different run");
                if (JobUsage(job, now) is not double usage)
                    continue;
                count++;
                seconds += usage;
                if (!expected)
                    unexpected.Add((runId, PositiveId(job.GetProperty("id"))));
            }
        }
        return new(count, seconds, unexpected);
    }

    internal static int Report(Result result, TextWriter output)
    {
        output.WriteLine(FormattableString.Invariant($"Upstream runs created in the past 24h: {result.Count} assigned/started jobs, {result.Seconds / 60:F1} elapsed job minutes (not billing)."));
        foreach (var (runId, jobId) in result.Unexpected)
            output.WriteLine(FormattableString.Invariant($"Unexpected origin or trigger: https://github.com/tebeco/TeBeCoTerm/actions/runs/{runId}/job/{jobId}"));
        if (result.Unexpected.Count != 0 || result.Count >= 30 || result.Seconds >= 300 * 60)
        {
            output.WriteLine("REVIEW: Inspect upstream run provenance and recent activity. "
                + "Cancel confirmed unwanted active runs and investigate the trigger.");
            return 1;
        }
        output.WriteLine("OK: No audit threshold reached or unexpected execution found.");
        return 0;
    }
}
