#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=ForkIntakeTests
#:include ../fork_intake.cs

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;

internal static class ForkIntakeTests
{
    private const string Url = "https://github.com/tebeco/TeBeCoTerm/pull/38";
    private const string PullEndpoint = "repos/tebeco/TeBeCoTerm/pulls/38";
    private const string MainEndpoint = "repos/tebeco/TeBeCoTerm/git/ref/heads/main";
    private static readonly string Head = new('a', 40);
    private static readonly string MainSha = new('b', 40);

    internal static int Main(string[] args)
    {
        Action[] tests = [
            GreenForkOnlyProducesAdvisoryHoldAndReadsFixedEndpoints,
            GreenWrongSourceIsRejectedEvenWithTrustedName,
            ChangedHeadAndMainAreReportedOnNextRun,
            ChangedBaseRepositoryOrBranchIsRejected,
            MissingSourceOrApiStateFailsClosed,
            NoncanonicalUrlsNeverCallGh,
            NumericFieldsRequireJsonIntegers,
            FullShaAndMainRefAreRequired,
            HelpUsageAndPositionalDelimiter
        ];
        int failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {ex.Message}");
                failures++;
            }
        }
        Console.WriteLine($"Passed: {tests.Length - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }

    private static JsonObject Pull(string? sha = null) => new()
    {
        ["number"] = 38,
        ["state"] = "open",
        ["base"] = new JsonObject { ["ref"] = "main", ["repo"] = new JsonObject { ["id"] = 1486960816 } },
        ["head"] = new JsonObject { ["sha"] = sha ?? Head, ["repo"] = new JsonObject { ["id"] = 123 } },
        ["mergeable"] = true,
        ["mergeable_state"] = "clean",
        ["verified"] = true
    };

    private static JsonObject MainRef(string? sha = null) => new()
    {
        ["ref"] = "refs/heads/main",
        ["object"] = new JsonObject { ["type"] = "commit", ["sha"] = sha ?? MainSha }
    };

    private sealed record Result(int Status, string Output, string Error, List<string> Reads);

    private static Result Run(string[] args, params object[] responses)
    {
        var reads = new List<string>();
        string Execute(ProcessStartInfo startInfo, TimeSpan timeout)
        {
            Equal("gh", startInfo.FileName);
            Equal(false, startInfo.UseShellExecute);
            Equal(true, startInfo.RedirectStandardOutput);
            Equal(true, startInfo.RedirectStandardError);
            Equal(TimeSpan.FromSeconds(30), timeout);
            string[] arguments = startInfo.ArgumentList.ToArray();
            Equal(6, arguments.Length);
            Check(arguments.Take(5).SequenceEqual(["api", "--hostname", "github.com", "--method", "GET"],
                StringComparer.Ordinal), "Expected a GET on github.com");
            int index = reads.Count;
            reads.Add(arguments[5]);
            Check(index < responses.Length, $"Unexpected API read of {arguments[5]}");
            return responses[index] switch
            {
                JsonNode node => node.ToJsonString(),
                string json => json,
                Exception ex => throw ex,
                _ => throw new Exception("Invalid test response")
            };
        }

        using var output = new StringWriter();
        using var error = new StringWriter();
        int status = ForkIntake.Run(args, Execute, output, error);
        return new(status, output.ToString(), error.ToString(), reads);
    }

    private static void GreenForkOnlyProducesAdvisoryHoldAndReadsFixedEndpoints()
    {
        var result = Run([Url], Pull(), MainRef());
        Equal(1, result.Status);
        Equal("", result.Error);
        Equal($"HOLD: {Url} remains on maintainer intake. All fork results are advisory.{Environment.NewLine}" +
            $"Observed fork head SHA: {Head}{Environment.NewLine}Observed current main SHA: {MainSha}{Environment.NewLine}",
            result.Output);
        Check(result.Reads.SequenceEqual([PullEndpoint, MainEndpoint], StringComparer.Ordinal), "Wrong API endpoints");
    }

    private static void GreenWrongSourceIsRejectedEvenWithTrustedName()
    {
        var pr = Pull();
        pr["head"]!["repo"] = new JsonObject { ["id"] = 1486960816, ["full_name"] = "tebeco/TeBeCoTerm" };
        ExpectHold(1, "Same-repository", pr);
    }

    private static void ChangedHeadAndMainAreReportedOnNextRun()
    {
        Equal(1, Run([Url], Pull(), MainRef()).Status);
        string head = new('c', 40), main = new('d', 40);
        var next = Run([Url], Pull(head), MainRef(main));
        Equal(1, next.Status);
        Contains(next.Output, "Observed fork head SHA: " + head);
        Contains(next.Output, "Observed current main SHA: " + main);
        Check(!next.Output.Contains(Head, StringComparison.Ordinal) && !next.Output.Contains(MainSha, StringComparison.Ordinal),
            "Stale SHA reported");
    }

    private static void ChangedBaseRepositoryOrBranchIsRejected()
    {
        var pr = Pull();
        pr["base"]!["ref"] = "release";
        ExpectHold(1, "target", pr);
        pr = Pull();
        pr["base"]!["repo"] = new JsonObject { ["id"] = 999, ["full_name"] = "tebeco/TeBeCoTerm" };
        ExpectHold(1, "target", pr);
        pr = Pull();
        pr["state"] = "closed";
        ExpectHold(1, "not open", pr);
        pr = Pull();
        pr["number"] = 39;
        ExpectHold(1, "identity", pr);
    }

    private static void MissingSourceOrApiStateFailsClosed()
    {
        ExpectHold(1, "metadata", new JsonObject());
        var pr = Pull();
        pr["head"]!["repo"] = null;
        ExpectHold(1, "metadata", pr);
        pr = Pull();
        pr["head"]!.AsObject().Remove("sha");
        ExpectHold(1, "metadata", pr);
        foreach (object failure in new object[] { "bad JSON", new IOException(), new Win32Exception(), new OperationCanceledException() })
        {
            ExpectHold(1, "API read failed", failure);
            ExpectHold(2, "API read failed", Pull(), failure);
        }
        ExpectHold(2, "upstream main ref", Pull(), new JsonObject());
        ExpectHold(2, "upstream main ref", Pull(), MainRef("short"));
    }

    private static void NoncanonicalUrlsNeverCallGh()
    {
        foreach (string url in new[] {
            Url + "?tab=checks", Url + "/merge", Url + ";echo", Url + "\n",
            Url.Replace("github.com", "example.com"), Url.Replace("tebeco", "Tebeco"),
            Url.Replace("TeBeCoTerm", "Other"), Url.Replace("38", "038")
        })
            CheckHold(Run([url]), 0, "canonical upstream PR URL");
    }

    private static void NumericFieldsRequireJsonIntegers()
    {
        foreach (string json in new[] { "true", "false", "\"123\"", "0", "-1", "123.0", "123e0" })
        {
            var pr = Pull();
            pr["head"]!["repo"]!["id"] = JsonNode.Parse(json);
            ExpectHold(1, "source repository ID", pr);
        }
        var wrongNumber = Pull();
        wrongNumber["number"] = true;
        const string firstPr = "https://github.com/tebeco/TeBeCoTerm/pull/1";
        CheckHold(Run([firstPr], wrongNumber), 1, "identity", "repos/tebeco/TeBeCoTerm/pulls/1");
        var wrongBase = Pull();
        wrongBase["base"]!["repo"]!["id"] = JsonNode.Parse("1486960816.0");
        ExpectHold(1, "target", wrongBase);
    }

    private static void FullShaAndMainRefAreRequired()
    {
        string sha256 = new('f', 64);
        var valid = Run([Url], Pull(sha256), MainRef(sha256));
        Equal(1, valid.Status);
        Contains(valid.Output, sha256);
        foreach (string sha in new[] { Head + "\n", Head[1..], Head + "0", Head.ToUpperInvariant(), new string('g', 64) })
        {
            ExpectHold(1, "fork head SHA", Pull(sha));
            ExpectHold(2, "upstream main ref", Pull(), MainRef(sha));
        }
        var reference = MainRef();
        reference["ref"] = "refs/heads/Main";
        ExpectHold(2, "upstream main ref", Pull(), reference);
        reference = MainRef();
        reference["object"]!["type"] = "tag";
        ExpectHold(2, "upstream main ref", Pull(), reference);
    }

    private static void HelpUsageAndPositionalDelimiter()
    {
        foreach (string[] args in new string[][] { ["-h"], ["--hel"], [Url, "--help"] })
        {
            var help = Run(args);
            Equal(0, help.Status);
            Contains(help.Output, "Usage:");
            Equal(0, help.Reads.Count);
        }
        foreach (string[] args in new string[][] { [], ["--bogus"], [Url, "--bogus"], [Url, "--", "--help"] })
        {
            var usage = Run(args);
            Equal(2, usage.Status);
            Contains(usage.Error, "Usage:");
            Equal(0, usage.Reads.Count);
        }
        CheckHold(Run(["--", "--help"]), 0, "canonical upstream PR URL");
        foreach (string[] args in new string[][] { ["--", Url], [Url, "--"] })
        {
            var snapshot = Run(args, Pull(), MainRef());
            Equal(1, snapshot.Status);
            Contains(snapshot.Output, $"HOLD: {Url}");
            Check(snapshot.Reads.SequenceEqual([PullEndpoint, MainEndpoint], StringComparer.Ordinal), "Wrong API endpoints");
        }
    }

    private static void ExpectHold(int reads, string reason, params object[] responses) =>
        CheckHold(Run([Url], responses), reads, reason);

    private static void CheckHold(Result result, int reads, string reason, string pullEndpoint = PullEndpoint)
    {
        Equal(2, result.Status);
        Equal("", result.Output);
        Check(result.Error.StartsWith("HOLD: ", StringComparison.Ordinal), "Missing HOLD error");
        Contains(result.Error, reason);
        Check(result.Reads.SequenceEqual(new[] { pullEndpoint, MainEndpoint }.Take(reads), StringComparer.Ordinal),
            "Unexpected reads on HOLD");
    }

    private static void Contains(string text, string expected) =>
        Check(text.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}' in '{text}'");

    private static void Equal<T>(T expected, T actual) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected '{expected}', got '{actual}'");

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }
}
