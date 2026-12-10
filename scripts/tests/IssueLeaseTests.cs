#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=IssueLeaseTests
#:include RepositoryFixture.cs

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

internal static class IssueLeaseTests
{
    // Both workers have the same identity and timestamps. Only the nonce can
    // distinguish their claim commits for the same key.
    private static readonly Dictionary<string, string> ClaimDates = new(StringComparer.Ordinal)
    {
        ["GIT_AUTHOR_DATE"] = "2024-01-01T00:00:00Z",
        ["GIT_COMMITTER_DATE"] = "2024-01-01T00:00:00Z"
    };

    public static int Main(string[] args) => RepositoryFixture.RunTests(
        test_only_one_winner_and_stale_release_cannot_unlock_successor,
        test_failure_is_not_reported_as_contention);

    private static void Clone(RepositoryFixture worker, RepositoryFixture origin)
    {
        worker.Git("clone", origin.Root, ".");
        worker.Git("config", "user.name", "Same worker");
        worker.Git("config", "user.email", "worker@example.test");
        worker.Git("config", "commit.gpgsign", "false");
    }

    private static RepositoryProcessResult Acquire(RepositoryFixture worker, string key) =>
        worker.Script("issue-lease.sh", ClaimDates, "acquire", key);

    private static RepositoryProcessResult Release(RepositoryFixture worker, string key, string receipt) =>
        worker.Script("issue-lease.sh", "release", key, receipt);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void test_only_one_winner_and_stale_release_cannot_unlock_successor()
    {
        using var origin = new RepositoryFixture();
        using var workerA = new RepositoryFixture();
        using var workerB = new RepositoryFixture();
        origin.Git("init", "--bare");
        Clone(workerA, origin);
        Clone(workerB, origin);

        const string key = "issue-42";
        using var barrier = new Barrier(2);
        Task<RepositoryProcessResult> Contend(RepositoryFixture worker) => Task.Run(() =>
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Timed out synchronizing the two lease claims.");
            return Acquire(worker, key);
        });

        var claims = Task.WhenAll(Contend(workerA), Contend(workerB)).GetAwaiter().GetResult();
        var (a, b) = (claims[0], claims[1]);
        Assert((a.ExitCode, b.ExitCode) is (0, 3) or (3, 0),
            $"Expected one successful claim and one contention. A exited {a.ExitCode}: {a.Stderr}\nB exited {b.ExitCode}: {b.Stderr}");
        var (first, second) = a.ExitCode == 0 ? (workerA, workerB) : (workerB, workerA);
        string oldReceipt = (a.ExitCode == 0 ? a : b).SuccessOutput();

        foreach (string otherKey in new[] { "issue-43", "triage" })
        {
            string otherReceipt = Acquire(second, otherKey).SuccessOutput();
            Release(second, otherKey, otherReceipt).SuccessOutput();
        }

        Release(first, key, oldReceipt).SuccessOutput();
        string newReceipt = Acquire(second, key).SuccessOutput();
        Assert(!string.Equals(oldReceipt, newReceipt, StringComparison.Ordinal), "The successor reused the old receipt.");
        Assert(Release(first, key, oldReceipt).ExitCode != 0, "A stale release succeeded.");

        const string leaseRef = "refs/heads/agents/leases/issue-42";
        string advertised = first.Git("ls-remote", "--refs", "origin", leaseRef);
        Assert(string.Equals(advertised, $"{newReceipt}\t{leaseRef}", StringComparison.Ordinal),
            $"Expected the successor to still hold {leaseRef}, got '{advertised}'.");
        Release(second, key, newReceipt).SuccessOutput();
    }

    private static void test_failure_is_not_reported_as_contention()
    {
        using var origin = new RepositoryFixture();
        using var worker = new RepositoryFixture();
        origin.Git("init", "--bare");
        Clone(worker, origin);

        var invalidKey = Acquire(worker, "main");
        Assert(invalidKey.ExitCode == 2, $"Expected usage error 2, got {invalidKey.ExitCode}.");
        worker.Git("remote", "remove", "origin");
        var missingOrigin = Acquire(worker, "triage");
        Assert(missingOrigin.ExitCode == 1, $"Expected remote failure 1, got {missingOrigin.ExitCode}.");
        Assert(missingOrigin.Stdout.Length == 0, $"Expected no receipt, got '{missingOrigin.Stdout}'.");
    }
}
