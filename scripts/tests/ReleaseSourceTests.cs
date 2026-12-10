#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=ReleaseSourceTests
#:include RepositoryFixture.cs

using System;
using System.Collections.Generic;

internal static class ReleaseSourceTests
{
    private const string Version = "0.0.987654";
    private const string Tag = "v" + Version;
    private const string TagRef = "refs/tags/" + Tag;

    public static int Main(string[] args) => RepositoryFixture.RunTests(
        test_accepts_lightweight_and_annotated_tags_on_main,
        test_rejects_wrong_repository_event_ref_or_version,
        test_rejects_event_checkout_or_tag_mismatch,
        test_rejects_source_outside_main);

    private static string SetUp(RepositoryFixture repo)
    {
        repo.Git("init", "-q", "-b", "main");
        repo.Git("config", "user.name", "Release fixture");
        repo.Git("config", "user.email", "fixture@example.test");
        repo.Git("commit", "-qm", "Tagged source", "--allow-empty");
        string eventCommit = repo.Git("rev-parse", "HEAD");
        repo.Git("tag", Tag);
        repo.Git("commit", "-qm", "Later main commit", "--allow-empty");
        repo.Git("update-ref", "refs/remotes/origin/main", "HEAD");
        repo.Git("checkout", "-q", "--detach", TagRef);
        return eventCommit;
    }

    private static RepositoryProcessResult Check(
        RepositoryFixture repo, string eventSha, string repositoryId = "1486960816",
        string eventName = "push", string gitRef = TagRef, string refName = Tag,
        string version = Version)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GITHUB_REPOSITORY_ID"] = repositoryId,
            ["GITHUB_EVENT_NAME"] = eventName,
            ["GITHUB_REF"] = gitRef,
            ["GITHUB_REF_NAME"] = refName,
            ["GITHUB_SHA"] = eventSha
        };
        return repo.BashScript("check-release-source.sh", environment, version);
    }

    private static void AssertRejected(RepositoryProcessResult result, string message)
    {
        if (result.ExitCode == 0 || !result.Stderr.Contains(message, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Expected rejection containing '{message}', got exit {result.ExitCode}.\n{result.Stderr}");
        }
    }

    private static void test_accepts_lightweight_and_annotated_tags_on_main()
    {
        using var repo = new RepositoryFixture();
        string eventCommit = SetUp(repo);
        Check(repo, eventCommit).SuccessOutput();

        repo.Git("tag", "-fa", Tag, "-m", "Fixture tag");
        Check(repo, eventCommit).SuccessOutput();
        Check(repo, repo.Git("rev-parse", TagRef)).SuccessOutput();
    }

    private static void test_rejects_wrong_repository_event_ref_or_version()
    {
        using var repo = new RepositoryFixture();
        string eventCommit = SetUp(repo);
        AssertRejected(Check(repo, eventCommit, repositoryId: "1"), "canonical repository");
        AssertRejected(Check(repo, eventCommit, eventName: "workflow_dispatch"), "push event");
        AssertRejected(Check(repo, eventCommit, gitRef: "refs/heads/" + Tag), "match App/Info.plist");
        AssertRejected(Check(repo, eventCommit, refName: "v0.0.1"), "match App/Info.plist");
        AssertRejected(Check(repo, eventCommit, version: Version + "-preview"), "match App/Info.plist");
    }

    private static void test_rejects_event_checkout_or_tag_mismatch()
    {
        using var repo = new RepositoryFixture();
        string eventCommit = SetUp(repo);
        string main = repo.Git("rev-parse", "refs/remotes/origin/main");
        const string message = "must resolve to the same commit";
        AssertRejected(Check(repo, main), message);

        repo.Git("checkout", "-q", "--detach", main);
        AssertRejected(Check(repo, eventCommit), message);

        repo.Git("checkout", "-q", "--detach", eventCommit);
        repo.Git("tag", "-f", Tag, main);
        AssertRejected(Check(repo, eventCommit), message);
    }

    private static void test_rejects_source_outside_main()
    {
        using var repo = new RepositoryFixture();
        SetUp(repo);
        repo.Git("commit", "-qm", "Commit outside main", "--allow-empty");
        repo.Git("tag", "-f", Tag);
        AssertRejected(Check(repo, repo.Git("rev-parse", "HEAD")), "Tag a commit on main");
    }
}
