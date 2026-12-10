#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=ReleaseHandoffTests
#:include ../check-release-handoff.cs

using System.Text;
using System.Text.Json.Nodes;

internal static class ReleaseHandoffTests
{
    private static readonly string Digest = new('a', 64);
    private static readonly string Head = new('b', 40);
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
    private const int RepositoryId = 1486960816;

    public static int Main(string[] args)
    {
        Action[] tests = [AcceptsBothDigestFormsForEachHandoff, RejectsBadArtifactMetadata,
            RejectsOtherRunCommitAndRepository, RejectsMissingOrMalformedProducerDigest,
            RejectsForkEvenIfRunAndSourceMatchIt, RequiresEnvironmentAndPositiveIds,
            RequiresAllMetadataFields, ChecksExpirationInUtc, RejectsMalformedJson];
        foreach (var test in tests)
        {
            try
            {
                test();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"{test.Method.Name} failed: {error.Message}");
                return 1;
            }
        }
        Console.WriteLine($"{tests.Length} release handoff tests passed.");
        return 0;
    }

    private static JsonObject Artifact() => new()
    {
        ["id"] = 42, ["name"] = "release-build-3", ["digest"] = $"sha256:{Digest}",
        ["expired"] = false, ["expires_at"] = "2026-12-10T00:00:00Z",
        ["workflow_run"] = new JsonObject
        {
            ["id"] = 73, ["head_sha"] = Head,
            ["repository_id"] = RepositoryId, ["head_repository_id"] = RepositoryId
        }
    };

    private static Dictionary<string, string> Producer() => new(StringComparer.Ordinal)
    {
        ["ARTIFACT_ID"] = "42", ["ARTIFACT_NAME"] = "release-build-3", ["ARTIFACT_DIGEST"] = Digest,
        ["GITHUB_RUN_ID"] = "73", ["GITHUB_SHA"] = Head, ["GITHUB_REPOSITORY_ID"] = "1486960816"
    };

    private static void Check(string json, Dictionary<string, string> producer, string? rejection = null)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        using var errors = new StringWriter();
        int exitCode = ReleaseHandoff.Run(input, errors, key => producer.GetValueOrDefault(key), () => Now);
        string message = errors.ToString();
        if (rejection is null)
        {
            if (exitCode != 0 || message.Length != 0)
                throw new Exception($"Expected acceptance. Exit {exitCode}, stderr '{message.TrimEnd()}'");
        }
        else if (exitCode != 1 || !message.StartsWith("Release handoff rejected: ", StringComparison.Ordinal) ||
                 !message.Contains(rejection, StringComparison.Ordinal))
        {
            throw new Exception($"Expected rejection containing '{rejection}'. Exit {exitCode}, stderr '{message.TrimEnd()}'");
        }
    }

    private static void AcceptsBothDigestFormsForEachHandoff()
    {
        foreach (string name in new[] { "release-build-3", "release-signed-3" })
        foreach (string uploaded in new[] { Digest, $"sha256:{Digest}" })
        foreach (string reported in new[] { Digest, $"sha256:{Digest}" })
        {
            var artifact = Artifact();
            artifact["name"] = name;
            artifact["digest"] = reported;
            var producer = Producer();
            producer["ARTIFACT_NAME"] = name;
            producer["ARTIFACT_DIGEST"] = uploaded;
            Check(artifact.ToJsonString(), producer);
        }
    }

    private static void RejectsBadArtifactMetadata()
    {
        (string Key, JsonNode? Value, string Error)[] cases =
        [
            ("id", "42", "mismatch for id"), ("id", 43, "mismatch for id"), ("id", true, "mismatch for id"),
            ("id", JsonNode.Parse("42.0"), "mismatch for id"), ("id", JsonNode.Parse("42e0"), "mismatch for id"),
            ("name", "release-build-2", "mismatch for name"), ("name", "release-signed-3", "mismatch for name"),
            ("name", "Release-build-3", "mismatch for name"), ("digest", new string('c', 64), "digest mismatch"),
            ("digest", Digest.ToUpperInvariant(), "lowercase SHA-256"), ("digest", $"sha512:{Digest}", "lowercase SHA-256"),
            ("digest", null, "lowercase SHA-256"), ("expired", true, "expiry status"),
            ("expired", null, "expiry status"), ("expired", 0, "expiry status"), ("expired", "false", "expiry status"),
            ("expires_at", "2026-12-09T00:00:00Z", "in the future"),
            ("expires_at", "2026-12-10T00:00:00", "in the future"),
            ("expires_at", null, "expiration time"), ("workflow_run", null, "workflow run metadata")
        ];
        foreach (var (key, value, error) in cases)
        {
            var artifact = Artifact();
            artifact[key] = value;
            Check(artifact.ToJsonString(), Producer(), error);
        }
    }

    private static void RejectsOtherRunCommitAndRepository()
    {
        (string Key, JsonNode Value)[] cases =
        [
            ("id", 74), ("id", "73"), ("head_sha", new string('c', 40)), ("head_sha", Head.ToUpperInvariant()),
            ("repository_id", 1), ("head_repository_id", 1)
        ];
        foreach (var (key, value) in cases)
        {
            var artifact = Artifact();
            artifact["workflow_run"]![key] = value;
            Check(artifact.ToJsonString(), Producer(), $"mismatch for {key}");
        }
    }

    private static void RejectsMissingOrMalformedProducerDigest()
    {
        foreach (string invalid in new[] { "", $"sha256:{Digest.ToUpperInvariant()}", Digest + "\n", Digest[..63] })
        {
            var producer = Producer();
            producer["ARTIFACT_DIGEST"] = invalid;
            Check(Artifact().ToJsonString(), producer, "lowercase SHA-256");
        }
    }

    private static void RejectsForkEvenIfRunAndSourceMatchIt()
    {
        var artifact = Artifact();
        artifact["workflow_run"]!["repository_id"] = 1;
        artifact["workflow_run"]!["head_repository_id"] = 1;
        var producer = Producer();
        producer["GITHUB_REPOSITORY_ID"] = "1";
        Check(artifact.ToJsonString(), producer, "canonical repository");
    }

    private static void RequiresEnvironmentAndPositiveIds()
    {
        string json = Artifact().ToJsonString();
        foreach (var key in Producer().Keys)
        {
            var producer = Producer();
            producer.Remove(key);
            Check(json, producer, key);
        }
        foreach (var key in new[] { "ARTIFACT_ID", "GITHUB_RUN_ID", "GITHUB_REPOSITORY_ID" })
        foreach (var invalid in new[] { "", "0", "042", "+42", "42 ", "٤٢" })
        {
            var producer = Producer();
            producer[key] = invalid;
            Check(json, producer, "positive numeric ID");
        }
    }

    private static void RequiresAllMetadataFields()
    {
        foreach (var (key, _) in Artifact())
        {
            var artifact = Artifact();
            artifact.Remove(key);
            Check(artifact.ToJsonString(), Producer(), "Release handoff rejected");
        }
        foreach (var (key, _) in Artifact()["workflow_run"]!.AsObject())
        {
            var artifact = Artifact();
            artifact["workflow_run"]!.AsObject().Remove(key);
            Check(artifact.ToJsonString(), Producer(), $"mismatch for {key}");
        }
    }

    private static void ChecksExpirationInUtc()
    {
        var artifact = Artifact();
        foreach (var future in new[] { "2026-12-08T23:59:59-01:00", "20261208 235959-0100",
                                       "2026-12-09t01:00:00,000001+01", "2026-W50-3T00:00:00.000001Z",
                                       "2026W51T00:00:00Z", "2026-12-09T01:00:00.000002+01:00:00.000001" })
        {
            artifact["expires_at"] = future;
            Check(artifact.ToJsonString(), Producer());
        }
        foreach (var boundary in new[] { "2026-12-09T01:00:00+01:00", "2026W503T000000Z",
                                         "2026-12-09T01:00:00.500+01:00:00.500",
                                         "2026-12-09T00:00:00-00:00:00.500",
                                         "2026-12-09T00:00:00.500+00:00:00.500" })
        {
            artifact["expires_at"] = boundary;
            Check(artifact.ToJsonString(), Producer(), "in the future");
        }
        artifact["expires_at"] = "2026-12-09T00:59:59+01:00";
        Check(artifact.ToJsonString(), Producer(), "in the future");
        artifact["expires_at"] = "2026-12-09T00:00:00.0000001Z";
        Check(artifact.ToJsonString(), Producer(), "in the future");
        artifact["expires_at"] = "2026-12-09T00:00:00.000001Z";
        Check(artifact.ToJsonString(), Producer());
        foreach (var invalid in new[] { "bogus", "2026-12-10T00:00:00+24:00", "2026-12-32T00:00:00Z",
                                        "2026-12-10T00:00:00+01:60", "2026-12-10T24:00:00Z",
                                        "2026-12-10T23:59:60Z", "2027-W53-3T00:00:00Z",
                                        "9999-W52-7T00:00:00Z", "2026-12-10T02.5+01:00" })
        {
            artifact["expires_at"] = invalid;
            Check(artifact.ToJsonString(), Producer(), "in the future");
        }
    }

    private static void RejectsMalformedJson()
    {
        Check("[]", Producer(), "metadata object");
        Check("{", Producer(), "Release handoff rejected");
    }
}
