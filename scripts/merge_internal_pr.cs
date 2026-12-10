#!/usr/bin/env dotnet
#:property PublishAot=false

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

// Run from trusted main to opt in one internal PR at one exact revision.
internal sealed class MergeInternalPr(
    Func<ProcessStartInfo, TimeSpan, string> runProcess,
    Func<TimeSpan> elapsed,
    Action<TimeSpan> sleep)
{
    private const string Repository = "tebeco/TeBeCoTerm";
    private const long RepositoryId = 1486960816;
    private const string PullUrl = "https://github.com/" + Repository + "/pull/";
    private const string Usage = "Usage: merge_internal_pr.cs PR_URL HEAD_SHA";
    private static readonly Regex CanonicalUrl = new(
        @"\Ahttps://github\.com/" + Regex.Escape(Repository) + @"/pull/(?<number>[1-9][0-9]*)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex FullSha = new(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromMinutes(45);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);
    private static readonly HashSet<string> WaitingStates = new(StringComparer.Ordinal)
        { "unknown", "blocked", "unstable", "clean" };

    private sealed class Hold(string message) : Exception(message);

    public static int Main(string[] args)
    {
        var clock = Stopwatch.StartNew();
        return new MergeInternalPr(RunProcess, () => clock.Elapsed, Thread.Sleep)
            .Run(args, Console.Out, Console.Error);
    }

    internal int Run(string[] args, TextWriter output, TextWriter error)
    {
        int separator = Array.FindIndex(args, arg => string.Equals(arg, "--", StringComparison.Ordinal));
        var options = separator >= 0 ? args[..separator] : args;
        if (options.Any(arg => string.Equals(arg, "-h", StringComparison.Ordinal) ||
            (arg.Length > 2 && "--help".StartsWith(arg, StringComparison.Ordinal))))
        {
            output.WriteLine(Usage);
            output.WriteLine($"Wait to merge one explicitly selected upstream PR revision. Use {PullUrl}NUMBER and its full head commit ID.");
            return 0;
        }

        if (separator >= 0)
            args = [..args[..separator], ..args[(separator + 1)..]];
        if (args.Length != 2 || !FullSha.IsMatch(args[1]))
            return UsageError(error);
        var url = CanonicalUrl.Match(args[0]);
        if (!url.Success)
            return UsageError(error);

        try
        {
            string commit = MergeWhenReady(url.Groups["number"].Value, args[1]);
            output.WriteLine($"Merged {args[0]} as {commit}");
            return 0;
        }
        catch (Hold hold)
        {
            error.WriteLine($"HOLD: {hold.Message}");
            return 1;
        }
    }

    private static int UsageError(TextWriter error)
    {
        error.WriteLine(Usage);
        error.WriteLine("Supply the canonical upstream PR URL and full head commit ID.");
        return 2;
    }

    private string MergeWhenReady(string number, string expectedHead)
    {
        string endpoint = $"repos/{Repository}/pulls/{number}";
        TimeSpan deadline = elapsed() + WaitTimeout;
        while (true)
        {
            var pr = Api("GET", endpoint, Remaining(deadline));
            RequireInternal(pr, number, expectedHead);
            string? state = StringField(pr, "mergeable_state");
            if (string.Equals(state, "behind", StringComparison.Ordinal))
                throw new Hold("PR is behind main; rebase, let CI run again, then opt in for the new head");

            var mergeable = Field(pr, "mergeable").ValueKind;
            if (state is null || !WaitingStates.Contains(state) ||
                mergeable is not (JsonValueKind.True or JsonValueKind.Null))
                throw new Hold("GitHub reports a conflict or an unrecognized merge state");

            TimeSpan remaining = Remaining(deadline);
            if (string.Equals(state, "clean", StringComparison.Ordinal) && mergeable == JsonValueKind.True)
            {
                // GitHub checks the expected head and branch protection at the actual write.
                var result = Api("PUT", endpoint + "/merge", remaining, "-f", "sha=" + expectedHead, "-f", "merge_method=merge");
                string? commit = StringField(result, "sha");
                if (Field(result, "merged").ValueKind == JsonValueKind.True && commit is not null && FullSha.IsMatch(commit))
                    return commit;
                throw new Hold("Merge not confirmed; check the PR before retrying");
            }
            sleep(remaining < PollInterval ? remaining : PollInterval);
        }
    }

    private TimeSpan Remaining(TimeSpan deadline)
    {
        TimeSpan remaining = deadline - elapsed();
        if (remaining <= TimeSpan.Zero)
            throw new Hold("Timed out waiting for GitHub requirements; PR left open");
        return remaining;
    }

    private static void RequireInternal(JsonElement pr, string number, string expectedHead)
    {
        var baseRef = Field(pr, "base");
        var head = Field(pr, "head");
        if (GetRepositoryId(baseRef) != RepositoryId || GetRepositoryId(head) != RepositoryId)
            throw new Hold("Fork and other cross-repository PRs must be merged manually");

        var actualNumber = Field(pr, "number");
        if (actualNumber.ValueKind != JsonValueKind.Number ||
            !string.Equals(actualNumber.GetRawText(), number, StringComparison.Ordinal) ||
            !string.Equals(StringField(baseRef, "ref"), "main", StringComparison.Ordinal))
            throw new Hold("PR identity or target branch changed");
        if (!string.Equals(StringField(head, "sha"), expectedHead, StringComparison.Ordinal))
            throw new Hold("PR head changed; review and opt in again for the new revision");
        if (!string.Equals(StringField(pr, "state"), "open", StringComparison.Ordinal) ||
            Field(pr, "draft").ValueKind != JsonValueKind.False ||
            Field(pr, "merged").ValueKind != JsonValueKind.False)
            throw new Hold("PR is not open and ready for review");
    }

    private static long GetRepositoryId(JsonElement branch)
    {
        var id = Field(Field(branch, "repo"), "id");
        if (id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out long value))
            return value;
        throw new Hold("Cannot verify PR identity, revision, or readiness");
    }

    private static JsonElement Field(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value : default;

    private static string? StringField(JsonElement obj, string name)
    {
        var value = Field(obj, name);
        if (value.ValueKind != JsonValueKind.String)
            return null;
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            // JsonDocument defers decoding Unicode escapes until the field is read.
            return null;
        }
    }

    private JsonElement Api(string method, string endpoint, TimeSpan remaining, params string[] fields)
    {
        var command = new ProcessStartInfo("gh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        foreach (string arg in new[] { "api", "--hostname", "github.com", "--method", method, endpoint }.Concat(fields))
            command.ArgumentList.Add(arg);
        try
        {
            string json = runProcess(command, remaining < RequestTimeout ? remaining : RequestTimeout);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document.RootElement.Clone();
            throw new Hold($"Unexpected GitHub {method} response; check the PR before retrying");
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or JsonException or TimeoutException)
        {
            throw new Hold($"GitHub {method} failed; check the PR before retrying");
        }
    }

    private static string RunProcess(ProcessStartInfo command, TimeSpan timeout)
    {
        using var process = Process.Start(command) ?? throw new IOException("Unable to start gh");
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            Task.WhenAll(stdout, stderr, process.WaitForExitAsync()).WaitAsync(timeout).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }
        if (process.ExitCode != 0)
            throw new IOException("gh exited unsuccessfully");
        return stdout.GetAwaiter().GetResult();
    }
}
