#!/usr/bin/env dotnet
#:property PublishAot=false

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

internal static class WorkflowPolicy
{
    // SHA-256 of raw workflow bytes, independent of the Git object format.
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
        ["ci.yml"] = "2bc47c039bd6e674403053e1cb64db40700b92a91baf31a2247ee33a3b899ba5",
        ["release.yml"] = "188595866a2bec8a6d8442962864f70f29df5d4c30efc094b4bfb3142e889409",
    };

    private const int MaxBlobBytes = 1024 * 1024;
    private const string Usage = "Usage: check_workflow_policy.cs [--repo <path>] <commit>";

    internal static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string? commit = null;
        string? repo = null;
        bool positionalOnly = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!positionalOnly && (arg.Equals("-h", StringComparison.Ordinal) || arg.Equals("--help", StringComparison.Ordinal)))
            {
                output.WriteLine(Usage);
                return 0;
            }
            if (!positionalOnly && arg.Equals("--", StringComparison.Ordinal))
                positionalOnly = true;
            else if (!positionalOnly && arg.Equals("--repo", StringComparison.Ordinal) &&
                     repo is null && i + 1 < args.Length && args[i + 1].Length > 0)
                repo = args[++i];
            else if (commit is null && (positionalOnly || !arg.StartsWith("-", StringComparison.Ordinal)))
                commit = arg;
            else
            {
                error.WriteLine(Usage);
                return 2;
            }
        }

        if (commit is null)
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var errors = Check(repo ?? Directory.GetCurrentDirectory(), commit);
            if (errors.Count > 0)
            {
                error.WriteLine("HOLD: " + string.Join("\n", errors));
                return 1;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Win32Exception
            or UnauthorizedAccessException or TimeoutException or ArgumentException)
        {
            error.WriteLine("HOLD: " + ex.Message);
            return 1;
        }

        output.WriteLine($"{commit}: only reviewed Actions handlers present");
        return 0;
    }

    private static List<string> Check(string repo, string commit)
    {
        if (commit.Length is not (40 or 64) || !commit.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("supply the full candidate commit ID");

        // A 40-character prefix in a SHA-256 repository is still an abbreviation.
        if (!string.Equals(GitText(repo, "rev-parse", "--verify", commit + "^{commit}"), commit,
                StringComparison.Ordinal))
            throw new InvalidDataException("supply the full candidate commit ID");

        string directory = commit + ":.github/workflows";
        if (!GitText(repo, "cat-file", "-t", directory).Equals("tree", StringComparison.Ordinal))
            throw new InvalidDataException("expected a workflow directory");

        // Raw tree records are <octal mode> SP <filename bytes> NUL <binary object ID>.
        // A tree containing just the reviewed names is far smaller than the read limit.
        ReadOnlySpan<byte> tree = Git(repo, MaxBlobBytes, "cat-file", "tree", directory);
        int oidBytes = commit.Length / 2;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var errors = new List<string>();
        while (!tree.IsEmpty)
        {
            int space = tree.IndexOf((byte)' ');
            int nul = tree.IndexOf((byte)0);
            if (space <= 0 || nul <= space + 1 || tree.Length - nul - 1 < oidBytes)
                throw new InvalidDataException("malformed workflow tree entry");

            bool regular = tree[..space].SequenceEqual("100644"u8);
            // Latin-1 maps bytes one-to-one, including filenames that are invalid UTF-8.
            string name = Encoding.Latin1.GetString(tree[(space + 1)..nul]);
            string oid = Convert.ToHexStringLower(tree.Slice(nul + 1, oidBytes));
            tree = tree[(nul + 1 + oidBytes)..];

            if (!seen.Add(name) || !Reviewed.TryGetValue(name, out string? digest) || !regular
                || !GitText(repo, "cat-file", "-t", oid).Equals("blob", StringComparison.Ordinal))
            {
                errors.Add("unreviewed workflow entry: " + QuoteName(name));
                continue;
            }

            string sizeText = GitText(repo, "cat-file", "-s", oid);
            if (!long.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out long size))
                throw new InvalidDataException("invalid Git blob size");
            if (size <= MaxBlobBytes)
            {
                byte[] blob = Git(repo, (int)size, "cat-file", "blob", oid);
                if (blob.Length == size && string.Equals(Convert.ToHexStringLower(SHA256.HashData(blob)),
                        digest, StringComparison.Ordinal))
                    continue;
            }
            errors.Add("unreviewed workflow contents: " + QuoteName(name));
        }

        foreach (string name in Reviewed.Keys.Except(seen, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            errors.Add("missing reviewed workflow: " + QuoteName(name));
        return errors;
    }

    private static string QuoteName(string name)
    {
        var quoted = new StringBuilder("b'");
        foreach (char c in name)
        {
            if (c is '\'' or '\\')
                quoted.Append('\\').Append(c);
            else if (c is >= ' ' and <= '~')
                quoted.Append(c);
            else
                quoted.Append("\\x").Append(((byte)c).ToString("x2", CultureInfo.InvariantCulture));
        }
        return quoted.Append('\'').ToString();
    }

    private static string GitText(string repo, params string[] args) =>
        Encoding.ASCII.GetString(Git(repo, 128, args)).TrimEnd('\r', '\n');

    private static byte[] Git(string repo, int limit, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repo,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "";
        start.ArgumentList.Add("--no-replace-objects");
        foreach (string arg in args)
            start.ArgumentList.Add(arg);

        using var git = Process.Start(start) ?? throw new IOException("could not start Git");
        try
        {
            return ReadResult().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        finally
        {
            if (!git.HasExited)
                git.Kill(entireProcessTree: true);
        }

        async Task<byte[]> ReadResult()
        {
            // Drain both pipes. Only our own diagnostics are printed for candidate data.
            var stderr = git.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var data = new MemoryStream();
            byte[] buffer = new byte[8192];
            int count;
            while ((count = await git.StandardOutput.BaseStream.ReadAsync(buffer)) > 0)
            {
                if (data.Length + count > limit)
                    throw new InvalidDataException("Git object exceeds the read limit");
                data.Write(buffer, 0, count);
            }
            await Task.WhenAll(stderr, git.WaitForExitAsync());
            if (git.ExitCode != 0)
                throw new IOException($"git {args[0]} failed (exit {git.ExitCode})");
            return data.ToArray();
        }
    }
}
