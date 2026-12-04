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

    /// <summary>The message for a refused command: the hourly limit with its local reset time, or within the hour when not known; the secondary limit's wait.</summary>
    public static string Message(RateLimitKind kind, DateTime? resetLocal) => kind switch
    {
        RateLimitKind.Secondary => Strings.RateLimit_Secondary,
        _ when resetLocal is { } at => string.Format(Strings.RateLimit_Hourly, at.ToString("HH:mm", CultureInfo.InvariantCulture)),
        _ => Strings.RateLimit_HourlyNoTime,
    };

    /// <summary>Until when a reload or a pick refused again shows only a note: the reset time, else <see cref="QuietFor"/> from now.</summary>
    public static DateTime QuietUntil(RateLimitKind kind, DateTime nowUtc, DateTime? resetUtc)
        => kind != RateLimitKind.Secondary && resetUtc is { } reset && reset > nowUtc ? reset : nowUtc + QuietFor;

    /// <summary>An action the user started always shows the message; a reload or a pick only once the quiet time is over.</summary>
    public static bool ShowsMessage(WorkKind work, DateTime nowUtc, DateTime quietUntilUtc)
        => work == WorkKind.Action || nowUtc >= quietUntilUtc;
}
