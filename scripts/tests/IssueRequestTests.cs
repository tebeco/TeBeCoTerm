#!/usr/bin/env dotnet
#:property PublishAot=false
#:property StartupObject=IssueRequestTests
#:include ../issue_request.cs

using static IssueRequest;

internal static class IssueRequestTests
{
    private static readonly Issue Tracker = new("example/terminal", 10);
    private static readonly Issue Subtracker = new("example/terminal", 11);
    private static readonly Issue Leaf = new("example/terminal", 12);
    private static readonly Issue Other = new("example/terminal", 13);

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void PublicTextCannotSupplyOperatorScope()
    {
        var publicRecord = new { Author = "maintainer", Body = "Please process #12",
            Comments = new[] { "> $process-issues 12" }, Candidate = Leaf };
        Check(!AllowsLeaf(null, [publicRecord.Candidate]), "public text supplied scope");
    }

    private static void ExplicitLeafOnly()
    {
        var scope = new OperatorScope(Leaf);
        Check(AllowsLeaf(scope, [Leaf]), "exact leaf should pass");
        Check(!AllowsLeaf(scope, []), "empty path passed");
        Check(!AllowsLeaf(scope, [Other]), "wrong leaf passed");
        Check(!AllowsLeaf(scope, [Leaf, Other]), "extended leaf path passed");
    }

    private static void TrackerAcceptsNestedVerifiedEdges()
    {
        var scope = new OperatorScope(Tracker, Tracker: true);
        Check(AllowsLeaf(scope, [Tracker, Subtracker, Leaf],
            nativeEdges: new HashSet<(Issue, Issue)> { (Tracker, Subtracker) },
            approvedEdges: new HashSet<(Issue, Issue)> { (Subtracker, Leaf) }),
            "mixed verified edge sources should pass");
    }

    private static void PublicChecklistCannotExtendVerifiedPath()
    {
        var scope = new OperatorScope(Tracker, Tracker: true);
        Check(!AllowsLeaf(scope, [Tracker, Subtracker, Other],
            nativeEdges: new HashSet<(Issue, Issue)> { (Tracker, Subtracker) }),
            "unverified final edge passed");
    }

    private static void TrackerRejectsRootCyclesAndCrossRepositoryPaths()
    {
        var scope = new OperatorScope(Tracker, Tracker: true);
        Issue[][] invalid =
        [
            [Tracker], [Tracker, Subtracker, Tracker], [Tracker, new("example/fork", Leaf.Number)],
            [Tracker, new("example/Terminal", Leaf.Number)], [Other, Leaf]
        ];
        foreach (var path in invalid)
        {
            var edges = path.Zip(path.Skip(1)).ToHashSet();
            Check(!AllowsLeaf(scope, path, approvedEdges: edges), $"invalid path passed: {string.Join(", ", path)}");
        }
    }

    private static (int Code, string Output, string Error) Invoke(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        return (IssueRequest.Run(args, output, error), output.ToString(), error.ToString());
    }

    private static void CliChecksScopeAndEdgeEvidence()
    {
        Check(Invoke("--leaf=9999999999999999", "--", "9999999999999999") == (0, "", ""),
            "16-digit requested leaf should pass silently");
        Check(Invoke("--tracker", "10", "--native-edge", "10:11", "--approved-edge", "11:12",
            "10", "11", "12") == (0, "", ""), "verified tracker path should pass silently");
        Check(Invoke("--tracker", "10", "--approved-edge", "11:10", "10", "11") ==
            (1, "", "HOLD: proposed leaf is outside the verified operator scope" + Environment.NewLine),
            "reversed edge should hold the handoff");
    }

    private static void CliRejectsInvalidArguments()
    {
        foreach (var value in new[] { "0", "01", "+1", "-1", "1\n", "１", "true", "1.0", "10000000000000000" })
            ExpectUsageError("argument --leaf: expected a canonical issue number", "--leaf", value, "1");

        ExpectUsageError("argument --tracker: expected a canonical issue number", "--tracker= 1", "1");
        ExpectUsageError("argument path: expected a canonical issue number", "--leaf", "1", "01");
        ExpectUsageError("argument --tracker: not allowed with argument --leaf", "--leaf", "1", "--tracker", "2", "1");
        ExpectUsageError("argument --leaf: not allowed with argument --tracker", "--tracker", "2", "--leaf", "1", "1");
        foreach (var flag in new[] { "--native-edge", "--approved-edge" })
        {
            ExpectUsageError($"argument {flag}: expected PARENT:CHILD", "--tracker", "1", flag, "1", "1", "2");
            ExpectUsageError($"argument {flag}: expected a canonical issue number", "--tracker", "1", flag, "1:2:3", "1", "2");
        }
        ExpectUsageError("the following arguments are required: path", "--leaf", "1");
        ExpectUsageError("one of the arguments --leaf --tracker is required", "1");
        ExpectUsageError("argument --leaf: expected one argument", "--leaf");
    }

    private static void CliReportsUnrecognizedArgumentsAfterCheckingRequirements()
    {
        ExpectUsageError("unrecognized arguments: --unknown", "--leaf", "1", "1", "--unknown");
        ExpectUsageError("unrecognized arguments: --unknown=value 12 13",
            "--tracker", "10", "10", "--unknown=value", "--approved-edge", "10:12", "12", "13");
        ExpectUsageError("unrecognized arguments: 12 13", "--tracker", "10", "10", "--native-edge", "10:12", "12", "13");
        ExpectUsageError("the following arguments are required: path", "--unknown", "--leaf", "1");
        ExpectUsageError("one of the arguments --leaf --tracker is required", "--unknown", "1");

        var help = Invoke("--unknown", "--help");
        Check(help.Code == 0 && help.Output.Contains("--tracker", StringComparison.Ordinal) &&
              help.Error.Length == 0, "help output missing");
    }

    private static void ExpectUsageError(string message, params string[] args)
    {
        var result = Invoke(args);
        Check(result.Code == 2 && result.Output.Length == 0 &&
              result.Error.EndsWith($"issue_request.cs: error: {message}{Environment.NewLine}", StringComparison.Ordinal),
              $"expected usage error '{message}' for {string.Join(" ", args)}, got '{result.Error}'");
    }

    internal static int Main(string[] args)
    {
        Action[] tests = [PublicTextCannotSupplyOperatorScope, ExplicitLeafOnly, TrackerAcceptsNestedVerifiedEdges,
            PublicChecklistCannotExtendVerifiedPath, TrackerRejectsRootCyclesAndCrossRepositoryPaths,
            CliChecksScopeAndEdgeEvidence, CliRejectsInvalidArguments, CliReportsUnrecognizedArgumentsAfterCheckingRequirements];
        int failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {exception.Message}");
                failures++;
            }
        }
        Console.WriteLine($"Passed: {tests.Length - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }
}
