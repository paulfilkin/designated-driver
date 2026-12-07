using System.Globalization;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>Which of GitHub's limits refused a command, if any.</summary>
public enum RateLimitKind
{
    None,
    /// <summary>GraphQL's hourly points are used up.</summary>
    HourlyGraphQl,
    /// <summary>REST's hourly requests are used up.</summary>
    HourlyRest,
    /// <summary>Too many requests in a short time, whatever is left of the hour.</summary>
    Secondary,
}

/// <summary>What GitHub reports for an hourly limit: how much of it is left and when it resets, in UTC. Null where it couldn't be read.</summary>
public readonly record struct RateLimitState(int? Remaining, DateTime? ResetUtc);

/// <summary>
/// GitHub's rate limits in plain words (issue 146): which limit refused a command, from gh's text; when it resets;
/// the message the window shows; and when that message is held back for a reload or a pick. Pure, so the self-test
/// covers it.
/// </summary>
public static class RateLimit
{
    /// <summary>How long the message is held back for a reload or a pick after the secondary limit, or when the reset isn't known.</summary>
    public static readonly TimeSpan QuietFor = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The limit named in gh's text, without regard to case. The secondary limit is checked first, since its text
    /// also says "rate limit"; GitHub's GraphQL errors start "GraphQL:".
    /// </summary>
    public static RateLimitKind Kind(string message)
    {
        if (message.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase)) return RateLimitKind.Secondary;
        if (!message.Contains("API rate limit", StringComparison.OrdinalIgnoreCase) || !message.Contains("exceeded", StringComparison.OrdinalIgnoreCase)) return RateLimitKind.None;
        return message.Contains("GraphQL:", StringComparison.OrdinalIgnoreCase) ? RateLimitKind.HourlyGraphQl : RateLimitKind.HourlyRest;
    }

    /// <summary>
    /// The reset time, in UTC, from what gh printed: GraphQL's resetAt (2026-12-04T10:28:00Z) or REST's reset in
    /// seconds since 1970. Null when it is neither.
    /// </summary>
    public static DateTime? ResetFrom(string output)
    {
        var text = output.Trim().Trim('"');
        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && text.Contains('T')
            ? at.UtcDateTime
            : null;
    }

    /// <summary>
    /// What is left of an hourly limit and when it resets, from the two lines gh printed (issue 153): the count, then
    /// GraphQL's resetAt or REST's reset. Each is null when its line is missing or isn't what was asked for.
    /// </summary>
    public static RateLimitState StateFrom(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != 2) return default;
        int? remaining = int.TryParse(lines[0].Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var left) ? left : null;
        return new RateLimitState(remaining, ResetFrom(lines[1]));
    }

    /// <summary>
    /// True when the text named an hourly limit but GitHub's own count has some of it left (issue 153): the hour's
    /// allowance isn't used up, so the message doesn't say so or give the hourly reset as the time to wait.
    /// </summary>
    public static bool RefusedWithSomeLeft(RateLimitKind kind, int? remaining)
        => kind is RateLimitKind.HourlyGraphQl or RateLimitKind.HourlyRest && remaining > 0;

    /// <summary>
    /// The message for a refused command: the hourly limit with its local reset time, or within the hour when not
    /// known; a wait of a few minutes when the hourly limit was named with some of it left; the secondary limit's wait.
    /// </summary>
    public static string Message(RateLimitKind kind, DateTime? resetLocal, int? remaining = null) => kind switch
    {
        RateLimitKind.Secondary => Strings.RateLimit_Secondary,
        _ when RefusedWithSomeLeft(kind, remaining) => Strings.RateLimit_SomeLeft,
        _ when resetLocal is { } at => string.Format(Strings.RateLimit_Hourly, at.ToString("HH:mm", CultureInfo.InvariantCulture)),
        _ => Strings.RateLimit_HourlyNoTime,
    };

    /// <summary>
    /// Until when a reload or a pick refused again shows only a note: the reset time, else <see cref="QuietFor"/>
    /// from now, as also when the hourly limit was named with some of it left.
    /// </summary>
    public static DateTime QuietUntil(RateLimitKind kind, DateTime nowUtc, DateTime? resetUtc, int? remaining = null)
        => kind != RateLimitKind.Secondary && !RefusedWithSomeLeft(kind, remaining) && resetUtc is { } reset && reset > nowUtc ? reset : nowUtc + QuietFor;

    /// <summary>An action the user started always shows the message; a reload or a pick only once the quiet time is over.</summary>
    public static bool ShowsMessage(WorkKind work, DateTime nowUtc, DateTime quietUntilUtc)
        => work == WorkKind.Action || nowUtc >= quietUntilUtc;
}
