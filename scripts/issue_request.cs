#!/usr/bin/env dotnet
#:property PublishAot=false

using System.Globalization;
using System.Text.RegularExpressions;

internal static class IssueRequest
{
    internal readonly record struct Issue(string Repository, long Number);
    internal sealed record OperatorScope(Issue Root, bool Tracker = false);

    private const string Repository = "tebeco/TeBeCoTerm";
    private const string Usage = "usage: issue_request.cs [-h] (--leaf LEAF | --tracker TRACKER) " +
        "[--native-edge PARENT:CHILD] [--approved-edge PARENT:CHILD] path [path ...]";
    private static readonly string[] Options = ["--help", "--leaf", "--tracker", "--native-edge", "--approved-edge"];
    private static readonly Regex CanonicalNumber = new(@"\A[1-9][0-9]{0,15}\z", RegexOptions.CultureInvariant);
    private static readonly Regex NegativeNumber = new(@"\A-(?:\d+|\d*\.\d+)\z", RegexOptions.CultureInvariant);

    // The caller verifies operator scope, issue roles, canonical repositories and edge evidence.
    internal static bool AllowsLeaf(
        OperatorScope? scope, IReadOnlyList<Issue> path,
        IReadOnlySet<(Issue, Issue)>? nativeEdges = null,
        IReadOnlySet<(Issue, Issue)>? approvedEdges = null)
    {
        if (scope is null || path.Count == 0 || path[0] != scope.Root)
            return false;
        if (!scope.Tracker)
            return path.Count == 1;
        if (path.Count < 2)
            return false;

        var seen = new HashSet<Issue> { scope.Root };
        for (int i = 1; i < path.Count; i++)
        {
            Issue child = path[i];
            var edge = (path[i - 1], child);
            if (!string.Equals(child.Repository, scope.Root.Repository, StringComparison.Ordinal) || !seen.Add(child))
                return false;
            if (nativeEdges?.Contains(edge) != true && approvedEdges?.Contains(edge) != true)
                return false;
        }
        return true;
    }

    private static Issue ParseIssue(string value, string argument)
    {
        if (!CanonicalNumber.IsMatch(value))
            throw new FormatException($"argument {argument}: expected a canonical issue number");
        return new Issue(Repository, long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture));
    }

    private static (Issue, Issue) ParseEdge(string value, string argument)
    {
        int separator = value.IndexOf(':');
        if (separator < 0)
            throw new FormatException($"argument {argument}: expected PARENT:CHILD");
        return (ParseIssue(value[..separator], argument), ParseIssue(value[(separator + 1)..], argument));
    }

    private static bool LooksLikeOption(string token) =>
        token.Length > 1 && token[0] == '-' && !NegativeNumber.IsMatch(token);

    internal static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        OperatorScope? scope = null;
        var path = new List<Issue>();
        var unrecognized = new List<string>();
        var nativeEdges = new HashSet<(Issue, Issue)>();
        var approvedEdges = new HashSet<(Issue, Issue)>();
        bool positionalOnly = false;
        bool pathEnded = false;

        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string token = args[i];
                if (!positionalOnly && token == "--")
                {
                    if (pathEnded)
                        unrecognized.Add(token);
                    positionalOnly = true;
                    continue;
                }
                if (positionalOnly || !LooksLikeOption(token))
                {
                    if (pathEnded)
                        unrecognized.Add(token);
                    else
                        path.Add(ParseIssue(token, "path"));
                    continue;
                }

                pathEnded = path.Count > 0;
                int equals = token.IndexOf('=');
                string name = equals < 0 ? token : token[..equals];
                // argparse accepts unambiguous long-option prefixes.
                string? option = name == "-h" ? "--help" : Options.FirstOrDefault(
                    candidate => name.Length > 2 && name.StartsWith("--", StringComparison.Ordinal) &&
                                 candidate.StartsWith(name, StringComparison.Ordinal));
                if (option is null)
                {
                    unrecognized.Add(token);
                    continue;
                }
                if (option == "--help")
                {
                    if (equals >= 0)
                        throw new FormatException("argument --help takes no value");
                    output.WriteLine(Usage);
                    output.WriteLine("Pure scope check for a local issue-agent leaf handoff.");
                    output.WriteLine("  --leaf LEAF        verified operator's requested leaf");
                    output.WriteLine("  --tracker TRACKER  verified operator's requested tracker");
                    output.WriteLine("  path               root through current leaf");
                    return 0;
                }

                if (equals < 0 && (i + 1 == args.Length || LooksLikeOption(args[i + 1])))
                    throw new FormatException($"argument {option}: expected one argument");
                string value = equals < 0 ? args[++i] : token[(equals + 1)..];
                if (option is "--leaf" or "--tracker")
                {
                    bool tracker = option == "--tracker";
                    var root = ParseIssue(value, option);
                    if (scope is not null && scope.Tracker != tracker)
                        throw new FormatException($"argument {option}: not allowed with argument " +
                            (tracker ? "--leaf" : "--tracker"));
                    scope = new OperatorScope(root, tracker);
                }
                else
                {
                    var edges = option == "--native-edge" ? nativeEdges : approvedEdges;
                    edges.Add(ParseEdge(value, option));
                }
            }
            if (path.Count == 0)
                throw new FormatException("the following arguments are required: path");
            if (scope is null)
                throw new FormatException("one of the arguments --leaf --tracker is required");
            if (unrecognized.Count > 0)
                throw new FormatException($"unrecognized arguments: {string.Join(" ", unrecognized)}");
        }
        catch (FormatException exception)
        {
            error.WriteLine(Usage);
            error.WriteLine($"issue_request.cs: error: {exception.Message}");
            return 2;
        }

        if (AllowsLeaf(scope, path, nativeEdges, approvedEdges))
            return 0;
        error.WriteLine("HOLD: proposed leaf is outside the verified operator scope");
        return 1;
    }
}
