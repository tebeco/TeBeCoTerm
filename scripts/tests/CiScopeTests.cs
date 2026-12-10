#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=CiScopeTests
#:include RepositoryFixture.cs

using System;
using System.IO;

internal static class CiScopeTests
{
    private const string LastChange = "HEAD^...HEAD";

    public static int Main(string[] args) => RepositoryFixture.RunTests(
        test_docs_skills_and_tooling_need_no_app,
        test_tests_only_and_mixed_changes,
        test_packaging_and_build_inputs,
        test_new_build_input_alongside_swift_tests_requires_full_app,
        test_moving_a_file_out_of_sources_counts_as_a_deletion,
        test_pr_merge_base_and_full_push_range,
        test_an_unavailable_base_is_an_error_not_an_exemption,
        test_topic_readme_followup_keeps_prior_app_change_in_scope,
        test_topic_uses_merge_base_with_origin_main,
        test_main_push_uses_all_commits_since_before,
        test_push_with_missing_baseline_requires_full_app,
        test_push_rejects_invalid_head_and_non_branch_ref);

    private static RepositoryFixture CreateRepository(out string start)
    {
        var repo = new RepositoryFixture();
        try
        {
            repo.Git("init", "-b", "main");
            repo.Git("config", "user.name", "CI test");
            repo.Git("config", "user.email", "ci@example.test");
            repo.Git("config", "commit.gpgsign", "false");
            start = Commit(repo, "README.md", "Sources/Terminal.swift");
            return repo;
        }
        catch
        {
            repo.Dispose();
            throw;
        }
    }

    private static string Commit(RepositoryFixture repo, params string[] paths)
    {
        foreach (var path in paths)
        {
            var fullPath = Path.Combine(repo.Root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.AppendAllText(fullPath, path + "\n");
        }
        repo.Git("add", "-A");
        repo.Git("commit", "-qm", "change");
        return repo.Git("rev-parse", "HEAD");
    }

    private static void ExpectScope(RepositoryFixture repo, string expected, string range = LastChange, string? context = null)
    {
        var actual = repo.Script("ci-scope.sh", range).SuccessOutput();
        Equal(expected, actual, context ?? range);
    }

    private static void ExpectPushScope(RepositoryFixture repo, string expected, string branch, string before, string head)
    {
        var actual = repo.Script("ci-scope.sh", "--push", $"refs/heads/{branch}", before, head).SuccessOutput();
        Equal(expected, actual, $"push to {branch} from {before} to {head}");
    }

    private static void Equal(string expected, string actual, string context)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException($"{context}: expected '{expected}', got '{actual}'");
    }

    private static void ExpectError(RepositoryFixture repo, params string[] arguments)
    {
        var result = repo.Script("ci-scope.sh", arguments);
        var context = string.Join(" ", arguments);
        if (result.ExitCode == 0)
            throw new InvalidOperationException($"{context}: expected a nonzero exit code");
        Equal("", result.Stdout, context);
    }

    private static void test_docs_skills_and_tooling_need_no_app()
    {
        using var repo = CreateRepository(out _);
        Commit(repo, ".agents/skills/process-issues/SKILL.md", ".claude/skills/process-issues",
            "README.md", "AGENTS.md", "docs/build.md", ".gitignore", ".github/dependabot.yml",
            "scripts/issue-lease.sh", "scripts/tests/IssueLeaseTests.cs", "scripts/github_status.cs",
            "scripts/github_status.css", "scripts/GitHubReleases.cs", "scripts/release_notes.cs",
            "scripts/release_picker.cs", "scripts/wt_stable_releases.cs", "scripts/ReleaseCatalog.cs",
            "scripts/render_release_report.cs", "global.json");
        ExpectScope(repo, "tooling");
    }

    private static void test_tests_only_and_mixed_changes()
    {
        using var repo = CreateRepository(out var start);
        Commit(repo, "Tests/Example/test.swift", "README.md");
        ExpectScope(repo, "tests");
        Commit(repo, "Sources/TeBeCoTerm/Resources/schemes.json", ".agents/new-skill");
        ExpectScope(repo, "app", start + "...HEAD");
    }

    private static void test_packaging_and_build_inputs()
    {
        using var repo = CreateRepository(out _);
        string[] paths = [
            "Package.swift", "Package@swift-6.2.swift", "Package.resolved", "Makefile",
            "Sources/TeBeCoTerm/App.swift", "Sources/TeBeCoTerm/Resources/Help.md", "App/Info.plist",
            "App/AppIcon.icns", "LICENSE", "Notices/MIT.txt", "scripts/build-app.sh",
            "scripts/verify-app.sh", "scripts/package-release.sh", "scripts/ci-scope.sh",
            ".github/workflows/ci.yml", ".github/workflows/release.yml", "scripts/new-tool.cs",
            "Sources/TeBeCoTerm/Resources/global.json"
        ];
        foreach (var path in paths)
        {
            Commit(repo, path);
            ExpectScope(repo, "app", context: path);
        }
    }

    private static void test_new_build_input_alongside_swift_tests_requires_full_app()
    {
        using var repo = CreateRepository(out _);
        Commit(repo, "Tests/Example/test.swift", "Build/TeBeCoTerm.entitlements");
        ExpectScope(repo, "app");
    }

    private static void test_moving_a_file_out_of_sources_counts_as_a_deletion()
    {
        using var repo = CreateRepository(out _);
        repo.Git("mv", "Sources/Terminal.swift", "example.md");
        Commit(repo);
        ExpectScope(repo, "app");
    }

    private static void test_pr_merge_base_and_full_push_range()
    {
        using var repo = CreateRepository(out var start);
        repo.Git("checkout", "-qb", "skills");
        Commit(repo, "README.md");
        repo.Git("checkout", "-q", "main");
        Commit(repo, "App/Info.plist");
        Commit(repo, "README.md");
        ExpectScope(repo, "tooling", "main...skills");
        ExpectScope(repo, "app", start + "..main");
    }

    private static void test_an_unavailable_base_is_an_error_not_an_exemption()
    {
        using var repo = CreateRepository(out _);
        ExpectError(repo, "missing...HEAD");
    }

    private static void test_topic_readme_followup_keeps_prior_app_change_in_scope()
    {
        using var repo = CreateRepository(out var start);
        repo.Git("update-ref", "refs/remotes/origin/main", start);
        repo.Git("checkout", "-qb", "topic");
        var before = Commit(repo, "Sources/Terminal.swift");
        var head = Commit(repo, "README.md");
        ExpectPushScope(repo, "app", "topic", before, head);
    }

    private static void test_topic_uses_merge_base_with_origin_main()
    {
        using var repo = CreateRepository(out var start);
        var upstream = Commit(repo, "App/Info.plist");
        repo.Git("update-ref", "refs/remotes/origin/main", upstream);
        repo.Git("checkout", "-qb", "topic", start);
        var tooling = Commit(repo, "README.md", "scripts/issue-lease.sh");
        var tests = Commit(repo, "Tests/Example/test.swift");
        ExpectPushScope(repo, "tooling", "topic", start, tooling);
        ExpectPushScope(repo, "tests", "topic", tooling, tests);
    }

    private static void test_main_push_uses_all_commits_since_before()
    {
        using var repo = CreateRepository(out var start);
        var app = Commit(repo, "Sources/Terminal.swift");
        var head = Commit(repo, "README.md");
        ExpectPushScope(repo, "app", "main", start, head);
        ExpectPushScope(repo, "tooling", "main", app, head);
    }

    private static void test_push_with_missing_baseline_requires_full_app()
    {
        using var repo = CreateRepository(out var start);
        var head = Commit(repo, "README.md");
        ExpectPushScope(repo, "app", "main", new string('0', 40), head);
        ExpectPushScope(repo, "app", "main", new string('f', 40), head);
        ExpectPushScope(repo, "app", "topic", start, head);
    }

    private static void test_push_rejects_invalid_head_and_non_branch_ref()
    {
        using var repo = CreateRepository(out var start);
        var unknown = new string('f', 40);
        ExpectError(repo, "--push", "refs/heads/main", start, unknown);
        ExpectError(repo, "--push", "refs/heads/topic", start, unknown);
        ExpectError(repo, "--push", "refs/tags/topic", start, start);
    }
}
