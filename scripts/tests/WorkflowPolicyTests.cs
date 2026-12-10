#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=WorkflowPolicyTests
#:include ../check_workflow_policy.cs

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

internal static class WorkflowPolicyTests
{
    internal static int Main(string[] args)
    {
        string originalDirectory = Directory.GetCurrentDirectory();
        var temporary = Directory.CreateTempSubdirectory("workflow-policy-");
        try
        {
            string trustedWorkflows = TrustedWorkflows();
            string scratch = temporary.CreateSubdirectory("trusted scratch").FullName;
            Directory.SetCurrentDirectory(scratch);
            var repo = new Fixture(temporary, "sha1", trustedWorkflows);
            Action<Fixture>[] tests = [
                AcceptsReviewedWorkflows, RejectsNewHandlers, RejectsChangesToReviewedHandlers,
                RejectsMissingAndNonRegularEntries, ChecksRawTreeNamesAndModes,
                ChecksRawContentsAndSize, RequiresFullCommitId, IgnoresReplacementRefs
            ];
            foreach (var test in tests)
            {
                try { test(repo); }
                catch (Exception ex) { throw new Exception($"{test.Method.Name}: {ex.Message}", ex); }
            }

            var sha256 = new Fixture(temporary, "sha256", trustedWorkflows);
            string fullId = sha256.Candidate(sha256.Ci, sha256.Release);
            if (fullId.Length != 64) throw new Exception("Expected a SHA-256 fixture repository");
            sha256.Check(fullId);
            sha256.Check(fullId[..40], "full candidate commit ID");
            Console.WriteLine($"{tests.Length + 1} workflow policy tests passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
            temporary.Delete(recursive: true);
        }
    }

    private static string TrustedWorkflows([CallerFilePath] string source = "") =>
        Path.GetFullPath("../../.github/workflows", Path.GetDirectoryName(source)!);

    private static void AcceptsReviewedWorkflows(Fixture repo)
    {
        string candidate = repo.Candidate(repo.Ci, repo.Release);
        if (candidate.Length != 40) throw new Exception("Expected a SHA-1 fixture repository");
        repo.Check(candidate);
        repo.CheckFromRepository(candidate);
    }

    private static void RejectsNewHandlers(Fixture repo)
    {
        foreach (string trigger in new[] { "pull_request_target", "issue_comment", "label", "workflow_run", "workflow_call" })
        {
            var extra = new Entry("100644", "extra.yaml", repo.Blob($"on: {trigger}\njobs: {{}}\n"));
            repo.Check(repo.Candidate(repo.Ci, repo.Release, extra), "unreviewed workflow entry", "extra.yaml");
        }
    }

    private static void RejectsChangesToReviewedHandlers(Fixture repo)
    {
        (string Name, string Before, string After)[] changes = [
            ("ci.yml", "contents: read", "contents: write"),
            ("ci.yml", "contents: read", "id-token: write"),
            ("ci.yml", "ubuntu-latest", "self-hosted"),
            ("ci.yml", "make test-tools", "echo \"${{ github.event.pull_request.title }}\""),
            ("ci.yml", "cache-mode: none\n\n", ""),
            ("release.yml", "cache-mode: none\n\n", ""),
            ("release.yml", "    runs-on: macos-26", "    cache-mode: write\n    runs-on: macos-26"),
            ("release.yml", "run: make ci", "uses: actions/download-artifact@fixture"),
        ];
        foreach (var (name, before, after) in changes)
        {
            string original = Encoding.UTF8.GetString(repo.Workflows[name]);
            int position = original.IndexOf(before, StringComparison.Ordinal);
            if (position < 0) throw new Exception($"{name} fixture is missing '{before}'");
            string changed = original.Remove(position, before.Length).Insert(position, after);
            var entry = new Entry("100644", name, repo.Blob(changed));
            var other = name.Equals(repo.Ci.Name, StringComparison.Ordinal) ? repo.Release : repo.Ci;
            repo.Check(repo.Candidate(entry, other), "unreviewed workflow contents", name);
        }
    }

    private static void RejectsMissingAndNonRegularEntries(Fixture repo)
    {
        repo.Check(repo.Candidate(repo.Ci), "missing reviewed workflow", "release.yml");
        Entry[] invalid = [
            repo.Release with { Mode = "120000", Id = repo.Blob("ci.yml") },
            repo.Release with { Mode = "100755" },
            repo.Release with { Mode = "40000", Id = repo.Tree() },
            repo.Release with { Mode = "160000", Id = repo.Candidate(repo.Ci, repo.Release) },
            repo.Release with { Id = repo.Tree() }
        ];
        foreach (var entry in invalid)
            repo.Check(repo.Candidate(repo.Ci, entry), "unreviewed workflow entry", "release.yml");
    }

    private static void ChecksRawTreeNamesAndModes(Fixture repo)
    {
        foreach (string mode in new[] { "100664", "100600", "0100644" })
            repo.Check(repo.Candidate(repo.Ci with { Mode = mode }, repo.Release), "unreviewed workflow entry", "ci.yml");

        repo.Check(repo.Candidate(repo.Ci, repo.Ci, repo.Release), "unreviewed workflow entry", "ci.yml");
        // Latin-1 encoding writes 0xFF literally. The tab and LF are part of the name.
        var rawName = new Entry("100644", "extra\u00ff\t\n.yaml", repo.Blob("inert"));
        repo.Check(repo.Candidate(repo.Ci, repo.Release, rawName), "unreviewed workflow entry", "extra", "\\xff");
    }

    private static void ChecksRawContentsAndSize(Fixture repo)
    {
        string crlf = Encoding.UTF8.GetString(repo.Workflows["ci.yml"]).Replace("\n", "\r\n", StringComparison.Ordinal);
        repo.Check(repo.Candidate(repo.Ci with { Id = repo.Blob(crlf) }, repo.Release), "unreviewed workflow contents", "ci.yml");

        const int cap = 1024 * 1024;
        string atCap = repo.Blob(new byte[cap]);
        string overCap = repo.Blob(new byte[cap + 1]);
        string trace = Path.GetFullPath("blob-size.trace");
        string? originalTrace = Environment.GetEnvironmentVariable("GIT_TRACE");
        try
        {
            Environment.SetEnvironmentVariable("GIT_TRACE", trace);
            foreach (string blob in new[] { atCap, overCap })
                repo.Check(repo.Candidate(repo.Ci with { Id = blob }, repo.Release), "unreviewed workflow contents", "ci.yml");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_TRACE", originalTrace);
        }
        string calls = File.ReadAllText(trace);
        if (!calls.Contains($"cat-file blob {atCap}", StringComparison.Ordinal) ||
            !calls.Contains($"cat-file -s {overCap}", StringComparison.Ordinal) ||
            calls.Contains($"cat-file blob {overCap}", StringComparison.Ordinal))
            throw new Exception("Expected Git to read a blob at the size cap and consult only metadata above it");
    }

    private static void RequiresFullCommitId(Fixture repo)
    {
        string fullId = repo.Candidate(repo.Ci, repo.Release);
        repo.Git(null, "update-ref", "HEAD", fullId);
        foreach (string revision in new[] { "HEAD", fullId[..12], fullId.ToUpperInvariant(), fullId + "\n" })
            repo.Check(revision, "full candidate commit ID");
        repo.Check(new string('0', 40), "HOLD");
        repo.Check(repo.Ci.Id, "HOLD");
    }

    private static void IgnoresReplacementRefs(Fixture repo)
    {
        string original = repo.Candidate(repo.Ci);
        string replacement = repo.Candidate(repo.Ci, repo.Release);
        repo.Git(null, "update-ref", "refs/replace/" + original, replacement);
        repo.Check(original, "missing reviewed workflow", "release.yml");
        string changedBlob = repo.Blob("unreviewed workflow bytes");
        repo.Git(null, "update-ref", "refs/replace/" + changedBlob, repo.Ci.Id);
        repo.Check(repo.Candidate(repo.Ci with { Id = changedBlob }, repo.Release), "unreviewed workflow contents", "ci.yml");
    }

    private sealed record Entry(string Mode, string Name, string Id);

    // Construct candidate commits entirely as Git objects. No fixture is staged or checked out.
    private sealed class Fixture
    {
        private readonly string path;
        private readonly Entry[] otherFiles;
        internal Dictionary<string, byte[]> Workflows { get; } = new(StringComparer.Ordinal);
        internal Entry Ci { get; }
        internal Entry Release { get; }

        internal Fixture(DirectoryInfo temporary, string format, string trustedWorkflows)
        {
            path = temporary.CreateSubdirectory("candidate " + format).FullName;
            Git(null, "init", "-q", "--template=", "--object-format=" + format);
            foreach (var file in new DirectoryInfo(trustedWorkflows).EnumerateFileSystemInfos())
            {
                if (file is not FileInfo || file.LinkTarget != null
                    || !(file.Name.Equals("ci.yml", StringComparison.Ordinal) || file.Name.Equals("release.yml", StringComparison.Ordinal))
                    || (!OperatingSystem.IsWindows() && file.UnixFileMode.HasFlag(UnixFileMode.UserExecute)))
                    throw new Exception($"Unexpected checked-in workflow entry {file.Name}");
                Workflows.Add(file.Name, File.ReadAllBytes(file.FullName));
            }
            Ci = new Entry("100644", "ci.yml", Blob(Workflows["ci.yml"]));
            Release = new Entry("100644", "release.yml", Blob(Workflows["release.yml"]));

            // Deliberately invalid candidate settings make accidental SDK/MSBuild use observable.
            File.WriteAllText(Path.Combine(path, "global.json"), "{invalid SDK settings");
            File.WriteAllText(Path.Combine(path, "Directory.Build.props"), "<invalid");
            var checker = new Entry("100644", "check_workflow_policy.cs", Blob("// inert candidate copy"));
            otherFiles = [
                new("100644", "README.md", Blob("ordinary PR change")),
                new("100644", ".gitattributes", Blob("*.yml text eol=lf\n")),
                new("40000", "scripts", Tree(checker))
            ];
        }

        internal string Blob(string text) => Blob(Encoding.UTF8.GetBytes(text));
        internal string Blob(byte[] data) => Git(data, "hash-object", "-w", "--no-filters", "--stdin");

        internal string Tree(params Entry[] entries)
        {
            using var raw = new MemoryStream();
            foreach (var entry in entries.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                raw.Write(Encoding.Latin1.GetBytes($"{entry.Mode} {entry.Name}\0"));
                raw.Write(Convert.FromHexString(entry.Id));
            }
            return Git(raw.ToArray(), "hash-object", "-w", "-t", "tree", "--literally", "--stdin");
        }

        internal string Candidate(params Entry[] workflows)
        {
            string github = Tree(new Entry("40000", "workflows", Tree(workflows)));
            string root = Tree([new Entry("40000", ".github", github), .. otherFiles]);
            const string author = "Policy fixture <fixture@example.invalid> 1000000000 +0000";
            return Git(Encoding.ASCII.GetBytes($"tree {root}\nauthor {author}\ncommitter {author}\n\nInert fixture\n"),
                       "hash-object", "-w", "-t", "commit", "--stdin");
        }

        internal void Check(string revision, params string[] expectedErrors) =>
            CheckArguments(["--repo", path, revision], revision, expectedErrors);

        internal void CheckFromRepository(string revision)
        {
            string scratch = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(path);
                CheckArguments([revision], revision, []);
            }
            finally
            {
                Directory.SetCurrentDirectory(scratch);
            }
        }

        private static void CheckArguments(string[] args, string revision, string[] expectedErrors)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            int code = WorkflowPolicy.Run(args, output, error);
            if (expectedErrors.Length == 0)
            {
                if (code != 0 || error.ToString().Length != 0 ||
                    !output.ToString().TrimEnd().Equals($"{revision}: only reviewed Actions handlers present", StringComparison.Ordinal))
                    throw new Exception($"Expected approval of {revision}, got {code}: {error}{output}");
            }
            else if (code == 0 || output.ToString().Length != 0 || !error.ToString().StartsWith("HOLD:", StringComparison.Ordinal)
                     || expectedErrors.Any(message => !error.ToString().Contains(message, StringComparison.Ordinal)))
            {
                throw new Exception($"Expected hold containing [{string.Join(", ", expectedErrors)}], got {code}: {error}{output}");
            }
        }

        internal string Git(byte[]? input, params string[] args)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = path, UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string key in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.Ordinal)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(path, "no-global-config");
            start.Environment["GIT_ALLOW_PROTOCOL"] = "";
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("core.hooksPath=" + Path.Combine(path, "no-hooks"));
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Cannot start fixture Git");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try
            {
                Task.WhenAll(output, error, WriteInput(), process.WaitForExitAsync())
                    .WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                if (process.ExitCode != 0) throw new Exception($"git {args[0]} failed: {error.Result}");
                return output.Result.TrimEnd();
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }

            async Task WriteInput()
            {
                if (input != null) await process.StandardInput.BaseStream.WriteAsync(input);
                process.StandardInput.Close();
            }
        }
    }
}
