#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=MergeInternalPrTests
#:include ../merge_internal_pr.cs

using System.Diagnostics;
using System.Text.Json.Nodes;

internal static class MergeInternalPrTests
{
    private const string Url = "https://github.com/tebeco/TeBeCoTerm/pull/36";
    private const string Endpoint = "repos/tebeco/TeBeCoTerm/pulls/36";
    private static readonly string Head = new('a', 40);
    private static readonly string Commit = new('b', 40);
    private static readonly string Confirmation = $$"""{"merged":true,"sha":"{{Commit}}"}""";

    public static int Main(string[] args)
    {
        Action[] tests = [
            PollsPendingThenMergesExpectedHead,
            RejectsIneligiblePullRequestsWithoutPut,
            RejectsRevisionChangeWhileWaiting,
            TimesOutWithoutPut,
            DoesNotRetryMergeDenialOrError,
            TransportUsesAHeadBoundNormalRestMerge,
            RequiresCanonicalUrlAndFullHead,
            StopsOnMalformedReads
        ];
        int failures = 0;
        foreach (Action test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {ex.Message}");
            }
        }
        Console.WriteLine($"Passed: {tests.Length - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }

    private static string Pull(Action<JsonObject>? change = null, string? head = null)
    {
        var pr = JsonNode.Parse($$$"""
            {
              "number":36, "state":"open", "draft":false, "merged":false,
              "mergeable":true, "mergeable_state":"clean",
              "base":{"ref":"main","repo":{"id":1486960816}},
              "head":{"sha":"{{{head ?? Head}}}","repo":{"id":1486960816}}
            }
            """)!.AsObject();
        change?.Invoke(pr);
        return pr.ToJsonString();
    }

    private sealed class Fixture(Func<int, string> reply)
    {
        internal Fixture(params string[] replies) : this(index => replies[index]) { }
        internal readonly List<ProcessStartInfo> Commands = [];
        internal readonly List<TimeSpan> Limits = [];
        internal readonly List<TimeSpan> Sleeps = [];
        internal readonly StringWriter Output = new();
        internal readonly StringWriter Error = new();
        internal TimeSpan Now { get; private set; }
        internal TimeSpan RequestDuration { get; init; }

        internal int Run(params string[] args)
        {
            var waiter = new MergeInternalPr(
                (command, timeout) =>
                {
                    Commands.Add(command);
                    Limits.Add(timeout);
                    Now += RequestDuration;
                    return reply(Commands.Count - 1);
                },
                () => Now,
                delay => { Sleeps.Add(delay); Now += delay; });
            return waiter.Run(args, Output, Error);
        }

        internal void AssertHold(string label)
        {
            Equal(1, Run(Url, Head), label);
            Check(Error.ToString().StartsWith("HOLD: ", StringComparison.Ordinal), label + " hold diagnostic");
            Equal("", Output.ToString(), label + " stdout");
        }

        internal void AssertReads(int count, string label)
        {
            Equal(count, Commands.Count, label + " read count");
            foreach (var command in Commands)
                AssertCommand(command, "GET", Endpoint);
        }
    }

    private static void PollsPendingThenMergesExpectedHead()
    {
        foreach (var head in new[] { Head, new string('a', 64) })
        {
            var fixture = new Fixture(
                Pull(p => p["mergeable_state"] = "blocked", head),
                Pull(p => { p["mergeable_state"] = "unknown"; p["mergeable"] = null; }, head),
                Pull(p => p["mergeable_state"] = "unstable", head),
                Pull(p => p["mergeable"] = null, head),
                Pull(head: head), Confirmation);
            Equal(0, fixture.Run(Url, head), "successful merge");
            Equal($"Merged {Url} as {Commit}{Environment.NewLine}", fixture.Output.ToString(), "merge output");
            Equal("", fixture.Error.ToString(), "merge stderr");
            Equal(6, fixture.Commands.Count, "request count");
            foreach (var command in fixture.Commands.Take(5))
                AssertCommand(command, "GET", Endpoint);
            AssertCommand(fixture.Commands[5], "PUT", Endpoint + "/merge", "-f", "sha=" + head, "-f", "merge_method=merge");
            Check(fixture.Sleeps.SequenceEqual(Enumerable.Repeat(TimeSpan.FromSeconds(15), 4)), "poll interval");
        }
    }

    private static void RejectsIneligiblePullRequestsWithoutPut()
    {
        (string Label, Action<JsonObject> Change)[] cases = [
            ("same-owner fork", p => {
                p["base"]!["repo"]!["owner"] = new JsonObject { ["login"] = "tebeco" };
                p["head"]!["repo"]!["owner"] = new JsonObject { ["login"] = "tebeco" };
                p["head"]!["repo"]!["id"] = 123;
            }),
            ("missing head repo", p => p["head"]!.AsObject().Remove("repo")),
            ("null head repo", p => p["head"]!["repo"] = null),
            ("other base repository", p => p["base"]!["repo"]!["id"] = 123),
            ("string repository ID", p => p["head"]!["repo"]!["id"] = "1486960816"),
            ("boolean repository ID", p => p["base"]!["repo"]!["id"] = true),
            ("retargeted", p => p["base"]!["ref"] = "Main"),
            ("other PR", p => p["number"] = 37),
            ("string PR number", p => p["number"] = "36"),
            ("boolean PR number", p => p["number"] = true),
            ("draft", p => p["draft"] = true),
            ("unknown draft state", p => p["draft"] = null),
            ("numeric draft state", p => p["draft"] = 0),
            ("already merged", p => p["merged"] = true),
            ("numeric merged state", p => p["merged"] = 0),
            ("closed", p => p["state"] = "closed"),
            ("behind", p => p["mergeable_state"] = "behind"),
            ("conflict", p => { p["mergeable_state"] = "dirty"; p["mergeable"] = false; }),
            ("unknown state spelling", p => p["mergeable_state"] = "Clean"),
            ("clean but not mergeable", p => p["mergeable"] = false),
            ("missing mergeable", p => p.Remove("mergeable")),
            ("numeric mergeable", p => p["mergeable"] = 1),
            ("string mergeable", p => p["mergeable"] = "true")
        ];
        foreach (var (label, change) in cases)
        {
            var fixture = new Fixture(Pull(change));
            fixture.AssertHold(label);
            fixture.AssertReads(1, label);
        }

        var firstPull = new Fixture(Pull(p => p["number"] = true));
        Equal(1, firstPull.Run(Url[..^2] + "1", Head), "boolean number on PR 1");
        Equal(1, firstPull.Commands.Count, "boolean number on PR 1 read count");
        AssertCommand(firstPull.Commands[0], "GET", Endpoint[..^2] + "1");
    }

    private static void RejectsRevisionChangeWhileWaiting()
    {
        var fixture = new Fixture(Pull(p => p["mergeable_state"] = "blocked"), Pull(head: new string('c', 40)));
        fixture.AssertHold("stale revision");
        fixture.AssertReads(2, "stale revision");
    }

    private static void TimesOutWithoutPut()
    {
        var pending = Pull(p => { p["mergeable_state"] = "unknown"; p["mergeable"] = null; });
        var fixture = new Fixture(Enumerable.Repeat(pending, 180).ToArray());
        fixture.AssertHold("45-minute deadline");
        fixture.AssertReads(180, "45-minute deadline");
        Equal(TimeSpan.FromMinutes(45), fixture.Now, "total wait");

        var slowRead = new Fixture(Pull()) { RequestDuration = TimeSpan.FromMinutes(45) };
        slowRead.AssertHold("clean response at deadline");
        slowRead.AssertReads(1, "clean response at deadline");
    }

    private static void DoesNotRetryMergeDenialOrError()
    {
        foreach (string? result in new string?[] {
            """{"merged":false,"message":"merge denied"}""",
            $$"""{"merged":1,"sha":"{{Commit}}"}""",
            $$"""{"merged":"true","sha":"{{Commit}}"}""",
            """{"merged":true}""", """{"merged":true,"sha":"bad"}""",
            "[]", "{", null
        })
        {
            var fixture = new Fixture(index => index switch
            {
                0 => Pull(),
                1 => result ?? throw new IOException("gh failed"),
                _ => throw new Exception("Retried an unconfirmed merge")
            });
            fixture.AssertHold("denied or unconfirmed merge");
            Equal(2, fixture.Commands.Count, "denied merge request count");
            AssertCommand(fixture.Commands[0], "GET", Endpoint);
            AssertCommand(fixture.Commands[1], "PUT", Endpoint + "/merge", "-f", "sha=" + Head, "-f", "merge_method=merge");
        }
    }

    private static void TransportUsesAHeadBoundNormalRestMerge()
    {
        var fixture = new Fixture(Pull(), Confirmation);
        Equal(0, fixture.Run(Url, Head), "merge exit");
        Equal(2, fixture.Commands.Count, "request count");
        AssertCommand(fixture.Commands[0], "GET", Endpoint);
        AssertCommand(fixture.Commands[1], "PUT", Endpoint + "/merge", "-f", "sha=" + Head, "-f", "merge_method=merge");
        Check(fixture.Limits.SequenceEqual(Enumerable.Repeat(TimeSpan.FromSeconds(30), 2)), "gh timeouts");
    }

    private static void RequiresCanonicalUrlAndFullHead()
    {
        string[][] cases = [
            ["https://github.com/fork/TeBeCoTerm/pull/36", Head],
            [Url.Replace("tebeco", "Tebeco", StringComparison.Ordinal), Head], [Url + "/", Head],
            [Url + "\n", Head], [Url + "?head=other", Head], [Url[..^2] + "036", Head],
            [Url[..^2] + "0", Head], [Url[..^2] + "٣٦", Head], [Url, Head + "\n"],
            [Url, Head[..7]], [Url, Head.ToUpperInvariant()], [Url], [Url, Head, "extra"], ["--", "--help", Head]
        ];
        foreach (var args in cases)
        {
            var fixture = new Fixture();
            Equal(2, fixture.Run(args), "invalid arguments exit");
            Equal(0, fixture.Commands.Count, "invalid arguments requests");
            Equal("", fixture.Output.ToString(), "invalid arguments stdout");
        }
        var help = new Fixture();
        Equal(0, help.Run("--hel", "--"), "abbreviated help before option terminator");
        Check(help.Output.ToString().Contains("Usage:", StringComparison.Ordinal), "help output");
        Equal(0, help.Commands.Count, "help requests");
    }

    private static void StopsOnMalformedReads()
    {
        foreach (string malformed in new[] { "null", "[]", "{", "{}",
            Pull().Replace(Head, @"\uD800", StringComparison.Ordinal),
            Pull().Replace("\"draft\":false", "\"draft\":true,\"draft\":false", StringComparison.Ordinal) })
        {
            var fixture = new Fixture(malformed);
            fixture.AssertHold("unverifiable read");
            fixture.AssertReads(1, "unverifiable read");
        }
    }

    private static void AssertCommand(ProcessStartInfo actual, string method, string endpoint, params string[] fields)
    {
        Equal("gh", actual.FileName, "executable");
        Check(!actual.UseShellExecute, "direct invocation");
        string[] expected = ["api", "--hostname", "github.com", "--method", method, endpoint, ..fields];
        Check(actual.ArgumentList.SequenceEqual(expected, StringComparer.Ordinal), "unexpected " + method + " arguments");
    }

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{label}: expected {expected}, got {actual}");
    }

    private static void Check(bool condition, string label)
    {
        if (!condition)
            throw new Exception(label);
    }
}
