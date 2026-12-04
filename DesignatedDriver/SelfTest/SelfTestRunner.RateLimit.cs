using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>GitHub's rate limits in plain words (issue 146): which limit refused a command, the reset time, the message and when it is held back.</summary>
public static partial class SelfTestRunner
{
    private static void RateLimitChecks(Action<bool, string> check)
    {
        check(RateLimit.Kind("GraphQL: API rate limit already exceeded for user ID 1234.") == RateLimitKind.HourlyGraphQl
            && RateLimit.Kind("GraphQL: API rate limit exceeded for user ID 1234.") == RateLimitKind.HourlyGraphQl,
            "Rate limit: GraphQL's hourly limit is recognised, with or without \"already\"");
        check(RateLimit.Kind("HTTP 403: API rate limit exceeded for user ID 1234. (https://api.github.com/graphql)") == RateLimitKind.HourlyRest,
            "Rate limit: REST's hourly limit is recognised from its HTTP 403 text");
        check(RateLimit.Kind("HTTP 403: You have exceeded a secondary rate limit. Please wait a few minutes before you try again.") == RateLimitKind.Secondary
            && RateLimit.Kind("graphql: you have exceeded a SECONDARY RATE LIMIT") == RateLimitKind.Secondary,
            "Rate limit: the secondary limit is recognised first, without regard to case");
        check(RateLimit.Kind("HTTP 403: Resource not accessible by integration") == RateLimitKind.None && RateLimit.Kind("") == RateLimitKind.None
            && RateLimit.Kind("GraphQL: Could not resolve to a Repository with the name 'example-org/example-app'.") == RateLimitKind.None,
            "Rate limit: another failure, a 403 included, is no limit");

        var reset = new DateTime(2026, 12, 4, 10, 28, 0, DateTimeKind.Utc);
        check(RateLimit.ResetFrom("2026-12-04T10:28:00Z\n") == reset && RateLimit.ResetFrom("1796293680") == DateTimeOffset.FromUnixTimeSeconds(1796293680).UtcDateTime
            && RateLimit.ResetFrom("") is null && RateLimit.ResetFrom("null") is null && RateLimit.ResetFrom("0") is null,
            "Rate limit: the reset is read from GraphQL's resetAt or REST's seconds, and nothing else");

        check(RateLimit.Message(RateLimitKind.HourlyGraphQl, new DateTime(2026, 12, 4, 11, 28, 0)) == string.Format(Strings.RateLimit_Hourly, "11:28")
            && RateLimit.Message(RateLimitKind.HourlyRest, null) == Strings.RateLimit_HourlyNoTime
            && RateLimit.Message(RateLimitKind.Secondary, reset) == Strings.RateLimit_Secondary,
            "Rate limit: the message gives the local reset time, within the hour when not known, and the secondary limit's wait");
        check(!Strings.RateLimit_Hourly.Contains("gh pr", StringComparison.Ordinal) && Strings.RateLimit_Hourly.Contains("{0}", StringComparison.Ordinal),
            "Rate limit: the hourly message has the time and no command line");

        var now = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        check(RateLimit.QuietUntil(RateLimitKind.HourlyGraphQl, now, reset) == reset && RateLimit.QuietUntil(RateLimitKind.HourlyRest, now, null) == now + RateLimit.QuietFor
            && RateLimit.QuietUntil(RateLimitKind.HourlyGraphQl, now, now.AddMinutes(-1)) == now + RateLimit.QuietFor && RateLimit.QuietUntil(RateLimitKind.Secondary, now, reset) == now + RateLimit.QuietFor,
            "Rate limit: held back until the reset, or for five minutes after the secondary limit or with no reset known");
        check(RateLimit.ShowsMessage(WorkKind.Action, now, reset) && !RateLimit.ShowsMessage(WorkKind.Reload, now, reset) && !RateLimit.ShowsMessage(WorkKind.Pick, now, reset)
            && RateLimit.ShowsMessage(WorkKind.Pick, reset, reset) && RateLimit.ShowsMessage(WorkKind.Reload, now, default),
            "Rate limit: an action always shows the message; a reload or a pick only once the quiet time is over");

        // The reset reads.
        var repo = SampleRepository("example-org", "example-app");
        var graphql = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "2026-12-04T10:28:00Z\n") };
        var atGraphQl = GitHubFor(graphql, repo).RateLimitResetAsync(true, CancellationToken.None).GetAwaiter().GetResult();
        var rest = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "1796293680\n") };
        var atRest = GitHubFor(rest, repo).RateLimitResetAsync(false, CancellationToken.None).GetAwaiter().GetResult();
        check(atGraphQl == reset && graphql.Calls.Count == 1 && graphql.Calls[0].Is("api", "graphql") && graphql.Calls[0].Arguments.Contains("query={ rateLimit { resetAt } }")
            && atRest == DateTimeOffset.FromUnixTimeSeconds(1796293680).UtcDateTime && rest.Calls.Count == 1 && rest.Calls[0].Is("api", "rate_limit"),
            "Rate limit: the reset is read from GraphQL's rateLimit for GraphQL and from rate_limit for REST, one call each");
        var failed = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Fail(exe, a, "HTTP 502") };
        check(GitHubFor(failed, repo).RateLimitResetAsync(true, CancellationToken.None).GetAwaiter().GetResult() is null,
            "Rate limit: a reset that can't be read is none, so the message says within the hour");
    }
}
