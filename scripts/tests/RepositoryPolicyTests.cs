#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=RepositoryPolicyTests
#:include RepositoryFixture.cs

using System.Text.Json;
using System.Text.RegularExpressions;

internal static class RepositoryPolicyTests
{
    private const int OwnerId = 2266487;
    private static string GitHubDirectory => Path.Combine(RepositoryFixture.RepositoryRoot, ".github");

    public static int Main(string[] args) => RepositoryFixture.RunTests(
        test_creation_bypass_cannot_bypass_tag_immutability,
        test_sole_owner_can_review_but_cannot_bypass_review,
        test_selected_actions_are_exact_pins,
        test_reviewed_workflow_references_are_listed);

    private static void test_creation_bypass_cannot_bypass_tag_immutability()
    {
        var creation = LoadPolicy("tag-creation");
        var immutability = LoadPolicy("tag-immutability");
        foreach (var policy in new[] { creation, immutability })
        {
            AssertProperty(policy, "target", "\"tag\"");
            AssertProperty(policy, "enforcement", "\"active\"");
            AssertProperty(policy.GetProperty("conditions"), "ref_name",
                """{"include":["refs/tags/v*"],"exclude":[]}""");
        }

        AssertProperty(creation, "rules", """[{"type":"creation"}]""");
        AssertProperty(creation, "bypass_actors",
            $$"""[{"actor_type":"User","actor_id":{{OwnerId}},"bypass_mode":"always"}]""");
        AssertProperty(immutability, "bypass_actors", "[]");
        AssertProperty(immutability, "rules",
            """
            [
              {"type":"update","parameters":{"update_allows_fetch_and_merge":false}},
              {"type":"deletion"}
            ]
            """);
    }

    private static void test_sole_owner_can_review_but_cannot_bypass_review()
    {
        var policy = LoadPolicy("environment");
        AssertProperty(policy, "reviewers", $$"""[{"type":"User","id":{{OwnerId}}}]""");
        AssertProperty(policy, "prevent_self_review", "false");
        AssertProperty(policy, "can_admins_bypass", "false");
        AssertProperty(policy, "deployment_branch_policy",
            """{"protected_branches":false,"custom_branch_policies":true}""");
    }

    private static void test_selected_actions_are_exact_pins()
    {
        var payload = LoadTrustedActions();
        var keys = payload.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        Assert(keys.SetEquals(["github_owned_allowed", "verified_allowed", "patterns_allowed"]),
            $"Unexpected trusted-actions keys: {string.Join(", ", keys)}");
        AssertProperty(payload, "github_owned_allowed", "false");
        AssertProperty(payload, "verified_allowed", "false");

        var pins = ReadPins(payload);
        Assert(pins.Length == 3, $"Expected 3 action pins, got {pins.Length}.");
        var actions = pins.Select(pin => pin.Split('@')[0]).ToHashSet(StringComparer.Ordinal);
        Assert(actions.SetEquals(["actions/checkout", "actions/upload-artifact", "actions/download-artifact"]),
            $"Unexpected selected actions: {string.Join(", ", actions)}");
        var invalidPins = pins.Where(pin =>
            !Regex.IsMatch(pin, @"\Aactions/[a-z-]+@[0-9a-f]{40}\z", RegexOptions.CultureInvariant)).ToArray();
        Assert(invalidPins.Length == 0, $"Invalid action pins: {string.Join(", ", invalidPins)}");
    }

    private static void test_reviewed_workflow_references_are_listed()
    {
        var pins = ReadPins(LoadTrustedActions()).ToHashSet(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var name in new[] { "ci.yml", "release.yml" })
        {
            var workflow = File.ReadAllText(Path.Combine(GitHubDirectory, "workflows", name));
            // Only the checked-in block syntax is covered by this policy.
            var references = Regex.Matches(workflow, @"^[ \t]*(?:- )?uses: *(\S+)",
                RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (references.Count == 0)
                failures.Add($"{name} has no action references.");

            var unlisted = references.Select(match => match.Groups[1].Value).Except(pins, StringComparer.Ordinal);
            failures.AddRange(unlisted.Select(reference => $"{name} uses unlisted action {reference}."));
        }
        Assert(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static JsonElement LoadPolicy(string name) =>
        LoadJson(Path.Combine(GitHubDirectory, "release-policy", name + ".json"));

    private static JsonElement LoadTrustedActions() =>
        LoadJson(Path.Combine(GitHubDirectory, "trusted-actions.json"));

    private static JsonElement LoadJson(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    private static string[] ReadPins(JsonElement payload) =>
        payload.GetProperty("patterns_allowed").EnumerateArray().Select(pin =>
            pin.GetString() ?? throw new InvalidOperationException("Action pin is null.")).ToArray();

    private static void AssertProperty(JsonElement parent, string name, string expectedJson)
    {
        var actual = parent.GetProperty(name);
        using var expected = JsonDocument.Parse(expectedJson);
        Assert(JsonElement.DeepEquals(actual, expected.RootElement),
            $"Expected {name} to equal {expectedJson}, got {actual.GetRawText()}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
