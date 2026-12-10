#!/usr/bin/env dotnet
#:property PublishAot=false

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class ReleaseHandoff
{
    private const string CanonicalRepositoryId = "1486960816";
    private const string IsoDate = @"[0-9]{4}(?:-[0-9]{2}-[0-9]{2}|[0-9]{4}|-W[0-9]{2}(?:-[1-7])?|W[0-9]{2}[1-7]?)";
    private const string IsoClock = @"[0-9]{2}(?:(?::[0-9]{2}){1,2}|(?:[0-9]{2}){1,2})?(?:[.,][0-9]+)?";
    private static readonly Regex ZonedTimestamp = new(
        @"\A(?<date>" + IsoDate + @")[Tt ](?<time>" + IsoClock + @")(?<zone>Z|[+-]" + IsoClock + @")\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static int Main(string[] args) =>
        Run(Console.OpenStandardInput(), Console.Error, Environment.GetEnvironmentVariable,
            () => DateTimeOffset.UtcNow);

    internal static int Run(Stream input, TextWriter errors, Func<string, string?> getVariable,
        Func<DateTimeOffset> utcNow)
    {
        string Required(string key) => getVariable(key) ?? throw new FormatException($"'{key}'");

        try
        {
            using var metadata = JsonDocument.Parse(input);
            var artifact = metadata.RootElement;
            var artifactId = PositiveId(Required("ARTIFACT_ID"));
            var name = Required("ARTIFACT_NAME");
            var producerDigest = Required("ARTIFACT_DIGEST");
            var runId = PositiveId(Required("GITHUB_RUN_ID"));
            var headSha = Required("GITHUB_SHA");
            var repositoryId = PositiveId(Required("GITHUB_REPOSITORY_ID"));

            if (!string.Equals(repositoryId, CanonicalRepositoryId, StringComparison.Ordinal))
                throw new FormatException("release requires the canonical repository");
            if (artifact.ValueKind != JsonValueKind.Object)
                throw new FormatException("expected an artifact metadata object");
            var run = Field(artifact, "workflow_run");
            if (run.ValueKind != JsonValueKind.Object)
                throw new FormatException("artifact is missing workflow run metadata");

            MatchId(artifact, "id", artifactId);
            MatchString(artifact, "name", name);
            MatchId(run, "id", runId);
            MatchString(run, "head_sha", headSha);
            MatchId(run, "repository_id", repositoryId);
            MatchId(run, "head_repository_id", repositoryId);

            var reportedDigest = StringField(artifact, "digest");
            if (!string.Equals(Digest(reportedDigest), Digest(producerDigest), StringComparison.Ordinal))
                throw new FormatException("artifact digest mismatch");
            if (Field(artifact, "expired").ValueKind != JsonValueKind.False)
                throw new FormatException("artifact is expired or missing expiry status");
            var expiration = Field(artifact, "expires_at");
            if (expiration.ValueKind != JsonValueKind.String)
                throw new FormatException("artifact is missing its expiration time");
            if (!ExpiresInFuture(expiration.GetString()!, utcNow()))
                throw new FormatException("artifact expiration must be in the future");
            return 0;
        }
        catch (Exception error) when (error is JsonException or FormatException or IOException or InvalidOperationException)
        {
            errors.WriteLine($"Release handoff rejected: {error.Message}");
            return 1;
        }
    }

    private static string PositiveId(string value)
    {
        if (value.Length == 0 || value[0] == '0' || !value.All(char.IsAsciiDigit))
            throw new FormatException("expected a positive numeric ID");
        return value;
    }

    private static bool ExpiresInFuture(string timestamp, DateTimeOffset now)
    {
        var match = ZonedTimestamp.Match(timestamp);
        if (!match.Success)
            return false;

        if (CalendarDay(match.Groups["date"].Value) is not { } day ||
            Clock(match.Groups["time"].Value) is not { } time)
            return false;

        string zone = match.Groups["zone"].Value;
        long offsetTicks = 0;
        if (!string.Equals(zone, "Z", StringComparison.Ordinal))
        {
            if (Clock(zone[1..]) is not { } offset)
                return false;
            offsetTicks = zone[0] == '+' ? offset.Ticks : -offset.Ticks;
            // Older producers treat subsecond-only offsets as UTC. Honor the earlier expiry.
            if (offsetTicks is < 0 and > -TimeSpan.TicksPerSecond)
                offsetTicks = 0;
        }
        return day.ToDateTime(time).Ticks - offsetTicks > now.UtcTicks;
    }

    private static DateOnly? CalendarDay(string value)
    {
        string basic = value.Replace("-", "", StringComparison.Ordinal);
        if (basic[4] != 'W')
            return DateOnly.TryParseExact(basic, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var date) ? date : null;

        int year = int.Parse(basic.AsSpan(0, 4), CultureInfo.InvariantCulture);
        int week = int.Parse(basic.AsSpan(5, 2), CultureInfo.InvariantCulture);
        int weekday = basic.Length == 7 ? 1 : basic[7] - '0';
        if (year == 0 || week == 0 || week > ISOWeek.GetWeeksInYear(year))
            return null;
        int monday = ISOWeek.ToDateOnly(year, week, DayOfWeek.Monday).DayNumber;
        int dayNumber = monday + weekday - 1;
        return dayNumber <= DateOnly.MaxValue.DayNumber ? DateOnly.FromDayNumber(dayNumber) : null;
    }

    private static TimeOnly? Clock(string value)
    {
        var parts = value.Split(['.', ','], 2);
        string digits = parts[0].Replace(":", "", StringComparison.Ordinal);
        string fraction = parts.Length == 2 ? parts[1] : "";
        if (fraction.Length > 0 && digits.Length != 6)
            return null;
        // The metadata comparison uses microseconds, including for fractional UTC offsets.
        string micros = fraction[..Math.Min(6, fraction.Length)].PadRight(6, '0');
        return TimeOnly.TryParseExact(digits.PadRight(6, '0') + micros, "HHmmssffffff",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock) ? clock : null;
    }

    private static string Digest(string? value)
    {
        const string prefix = "sha256:";
        if (value?.StartsWith(prefix, StringComparison.Ordinal) == true)
            value = value[prefix.Length..];
        if (value is not { Length: 64 } || !value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'))
            throw new FormatException("expected a lowercase SHA-256 digest");
        return value;
    }

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) ? value : default;

    private static string? StringField(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static void MatchId(JsonElement obj, string key, string expected)
    {
        // Compare integer tokens directly so quoted, fractional and exponent forms cannot match.
        var actual = Field(obj, key);
        if (actual.ValueKind != JsonValueKind.Number ||
            !string.Equals(actual.GetRawText(), expected, StringComparison.Ordinal))
            throw new FormatException($"artifact metadata mismatch for {key}");
    }

    private static void MatchString(JsonElement obj, string key, string expected)
    {
        if (!string.Equals(StringField(obj, key), expected, StringComparison.Ordinal))
            throw new FormatException($"artifact metadata mismatch for {key}");
    }
}
