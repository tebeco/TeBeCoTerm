#!/usr/bin/env dotnet
#:property PublishAot=false

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class ForkIntake
{
    private const string Repository = "tebeco/TeBeCoTerm";
    private const string RepositoryId = "1486960816";
    private const string Usage = "Usage: fork_intake.cs https://github.com/" + Repository + "/pull/NUMBER";
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(30);
    private static readonly Regex PrUrl = new(
        @"\Ahttps://github\.com/" + Regex.Escape(Repository) + @"/pull/([1-9][0-9]*)\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex Sha = new(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant);
    private static readonly Regex PositiveId = new(@"\A[1-9][0-9]*\z", RegexOptions.CultureInvariant);

    private sealed class Hold(string message) : Exception(message);

    internal static int Main(string[] args) =>
        Run(args, (startInfo, timeout) => ExecuteAsync(startInfo, timeout).GetAwaiter().GetResult(),
            Console.Out, Console.Error);

    internal static int Run(string[] args, Func<ProcessStartInfo, TimeSpan, string> execute,
        TextWriter output, TextWriter error)
    {
        int delimiter = Array.IndexOf(args, "--");
        string[] beforeDelimiter = delimiter < 0 ? args : args[..delimiter];
        if (beforeDelimiter.Any(arg => arg is "-h" or "--h" or "--he" or "--hel" or "--help"))
        {
            output.WriteLine(Usage);
            output.WriteLine("Report an advisory fork PR snapshot for maintainer intake.");
            return 0;
        }
        if (delimiter >= 0)
            args = [.. beforeDelimiter, .. args[(delimiter + 1)..]];
        if (args.Length != 1 || beforeDelimiter.Any(arg => arg.Length > 1 && arg[0] == '-'))
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var match = PrUrl.Match(args[0]);
            if (!match.Success)
                throw new Hold("Supply a canonical upstream PR URL");
            string number = match.Groups[1].Value;
            using var pull = ReadApi($"repos/{Repository}/pulls/{number}", execute);
            string head = ForkHead(pull.RootElement, number);
            using var reference = ReadApi($"repos/{Repository}/git/ref/heads/main", execute);
            string main = MainCommit(reference.RootElement);

            output.WriteLine($"HOLD: {args[0]} remains on maintainer intake. All fork results are advisory.");
            output.WriteLine($"Observed fork head SHA: {head}");
            output.WriteLine($"Observed current main SHA: {main}");
            return 1;
        }
        catch (Hold hold)
        {
            error.WriteLine($"HOLD: {hold.Message}");
            return 2;
        }
    }

    private static string ForkHead(JsonElement pr, string number)
    {
        try
        {
            var target = pr.GetProperty("base");
            var source = pr.GetProperty("head");
            if (!string.Equals(Number(pr.GetProperty("number")), number, StringComparison.Ordinal) ||
                !string.Equals(Number(target.GetProperty("repo").GetProperty("id")), RepositoryId, StringComparison.Ordinal) ||
                !string.Equals(Text(target.GetProperty("ref")), "main", StringComparison.Ordinal))
                throw new Hold("PR identity or target does not match upstream main");
            if (!string.Equals(Text(pr.GetProperty("state")), "open", StringComparison.Ordinal))
                throw new Hold("PR is not open");

            string? sourceId = Number(source.GetProperty("repo").GetProperty("id"));
            if (sourceId is null || !PositiveId.IsMatch(sourceId))
                throw new Hold("Missing or invalid source repository ID");
            if (string.Equals(sourceId, RepositoryId, StringComparison.Ordinal))
                throw new Hold("Same-repository PRs are outside fork intake");
            string? sha = Text(source.GetProperty("sha"));
            if (sha is null || !Sha.IsMatch(sha))
                throw new Hold("Missing or invalid fork head SHA");
            return sha;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            throw new Hold("Missing or invalid PR metadata");
        }
    }

    private static string MainCommit(JsonElement reference)
    {
        try
        {
            var commit = reference.GetProperty("object");
            string? sha = Text(commit.GetProperty("sha"));
            if (!string.Equals(Text(reference.GetProperty("ref")), "refs/heads/main", StringComparison.Ordinal) ||
                !string.Equals(Text(commit.GetProperty("type")), "commit", StringComparison.Ordinal) ||
                sha is null || !Sha.IsMatch(sha))
                throw new Hold("Invalid upstream main ref");
            return sha;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            throw new Hold("Missing or invalid upstream main ref");
        }
    }

    private static string? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;

    private static string? Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonDocument ReadApi(string endpoint, Func<ProcessStartInfo, TimeSpan, string> execute)
    {
        var startInfo = new ProcessStartInfo("gh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "api", "--hostname", "github.com", "--method", "GET", endpoint }
        };
        try
        {
            return JsonDocument.Parse(execute(startInfo, ApiTimeout));
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException
            or UnauthorizedAccessException or OperationCanceledException or JsonException)
        {
            throw new Hold("GitHub API read failed");
        }
    }

    private static async Task<string> ExecuteAsync(ProcessStartInfo startInfo, TimeSpan timeout)
    {
        using var process = Process.Start(startInfo) ?? throw new IOException("Unable to start gh");
        using var deadline = new CancellationTokenSource(timeout);
        var token = deadline.Token;
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(token);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(token)).WaitAsync(token);
            if (process.ExitCode != 0)
                throw new IOException("gh exited unsuccessfully");
            return await stdout;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { } // The child already exited.
            throw;
        }
    }
}
