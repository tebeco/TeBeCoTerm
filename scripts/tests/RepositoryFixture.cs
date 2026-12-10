// The .NET 10 Source Link task rejects SHA-256 Git commit IDs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

internal sealed record RepositoryProcessResult(int ExitCode, string Stdout, string Stderr)
{
    public string SuccessOutput()
    {
        if (ExitCode != 0)
            throw new InvalidOperationException($"Process exited with {ExitCode}.\n{Stderr}");
        return Stdout.Trim();
    }
}

internal sealed class RepositoryFixture : IDisposable
{
    public static string RepositoryRoot { get; } = FindRoot();
    public string Root { get; } = Directory.CreateTempSubdirectory("repository-fixture-").FullName;

    private static string FindRoot([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../.."));

    public void Dispose() => Directory.Delete(Root, recursive: true);

    public string Git(params string[] args) => Run("git", args, null).SuccessOutput();

    public RepositoryProcessResult Script(string filename, params string[] args) =>
        Script(filename, null, args);

    public RepositoryProcessResult Script(
        string filename, IReadOnlyDictionary<string, string>? environment, params string[] args) =>
        Run(Path.Combine(RepositoryRoot, "scripts", filename), args, environment);

    public RepositoryProcessResult BashScript(
        string filename, IReadOnlyDictionary<string, string> environment, params string[] args) =>
        Run("bash", [Path.Combine(RepositoryRoot, "scripts", filename), .. args], environment);

    private RepositoryProcessResult Run(
        string executable, string[] arguments, IReadOnlyDictionary<string, string>? environment)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        start.Environment.Clear();
        start.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH");
        start.Environment["HOME"] = Root;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "file";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Root);
        if (environment is not null)
            foreach (var (key, value) in environment)
                start.Environment[key] = value;

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Cannot start {executable}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            Task.WhenAll(stdout, stderr, process.WaitForExitAsync())
                .WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            throw new TimeoutException($"Timed out running {executable} {string.Join(" ", arguments)}");
        }
        return new(process.ExitCode, stdout.Result, stderr.Result);
    }

    public static int RunTests(params Action[] tests)
    {
        int failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Method.Name}\n{error}");
            }
        }
        Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
        return failures == 0 ? 0 : 1;
    }
}
