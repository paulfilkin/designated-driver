using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// GitHub's rate limits in plain words (issue 146): which limit refused a command, the reset time, the message and when it is held back.
/// A limit met through gh api (issue 152): a failure that is said, in the window and by the switches.
/// The hourly text with some of the limit left (issue 153): a wait of a few minutes, not the hourly reset.
/// </summary>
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
        var graphql = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "0\n2026-12-04T10:28:00Z\n") };
        var atGraphQl = GitHubFor(graphql, repo).RateLimitStateAsync(true, CancellationToken.None).GetAwaiter().GetResult();
        var rest = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "4321\n1796293680\n") };
        var atRest = GitHubFor(rest, repo).RateLimitStateAsync(false, CancellationToken.None).GetAwaiter().GetResult();
        check(atGraphQl == new RateLimitState(0, reset) && graphql.Calls.Count == 1 && graphql.Calls[0].Is("api", "graphql") && graphql.Calls[0].Arguments.Contains("query={ rateLimit { remaining resetAt } }")
            && atRest == new RateLimitState(4321, DateTimeOffset.FromUnixTimeSeconds(1796293680).UtcDateTime) && rest.Calls.Count == 1 && rest.Calls[0].Is("api", "rate_limit"),
            "Rate limit: what is left and the reset are read from GraphQL's rateLimit for GraphQL and from rate_limit for REST, one call each");
        var failed = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Fail(exe, a, "HTTP 502") };
        check(GitHubFor(failed, repo).RateLimitStateAsync(true, CancellationToken.None).GetAwaiter().GetResult() == default(RateLimitState),
            "Rate limit: a reset that can't be read is none, so the message says within the hour");

        // The hourly text with some of the limit left (issue 153).
        check(RateLimit.StateFrom("2896\n2026-12-04T10:28:00Z\n") == new RateLimitState(2896, reset) && RateLimit.StateFrom("0\r\n1796293680\r\n").Remaining == 0
            && RateLimit.StateFrom("null\n2026-12-04T10:28:00Z") == new RateLimitState(null, reset) && RateLimit.StateFrom("2896\nnull") == new RateLimitState(2896, null)
            && RateLimit.StateFrom("") == default(RateLimitState) && RateLimit.StateFrom("2026-12-04T10:28:00Z") == default(RateLimitState) && RateLimit.StateFrom("-5\n1796293680").Remaining is null,
            "Rate limit: what is left and the reset are read from gh's two lines, each none when it isn't what was asked for");
        check(RateLimit.RefusedWithSomeLeft(RateLimitKind.HourlyGraphQl, 2896) && RateLimit.RefusedWithSomeLeft(RateLimitKind.HourlyRest, 1)
            && !RateLimit.RefusedWithSomeLeft(RateLimitKind.HourlyGraphQl, 0) && !RateLimit.RefusedWithSomeLeft(RateLimitKind.HourlyRest, null)
            && !RateLimit.RefusedWithSomeLeft(RateLimitKind.Secondary, 3195) && !RateLimit.RefusedWithSomeLeft(RateLimitKind.None, 5),
            "Rate limit: refused with some left is the hourly text with a count above nought, and not when nothing is left or the count isn't known");
        var resetLocal = new DateTime(2026, 12, 4, 11, 28, 0);
        check(RateLimit.Message(RateLimitKind.HourlyGraphQl, resetLocal, 2896) == Strings.RateLimit_SomeLeft && RateLimit.Message(RateLimitKind.HourlyRest, null, 12) == Strings.RateLimit_SomeLeft
            && RateLimit.Message(RateLimitKind.HourlyGraphQl, resetLocal, 0) == string.Format(Strings.RateLimit_Hourly, "11:28")
            && RateLimit.Message(RateLimitKind.HourlyGraphQl, resetLocal, null) == string.Format(Strings.RateLimit_Hourly, "11:28")
            && RateLimit.Message(RateLimitKind.Secondary, resetLocal, 3195) == Strings.RateLimit_Secondary,
            "Rate limit: with some left the message doesn't give the hourly reset; with nothing left, or the count not known, it does");
        check(!Strings.RateLimit_SomeLeft.Contains("{0}", StringComparison.Ordinal) && !Strings.RateLimit_SomeLeft.Contains("used up", StringComparison.Ordinal)
            && Strings.RateLimit_SomeLeft.Contains("requests left", StringComparison.Ordinal) && Strings.RateLimit_SomeLeft.Contains("Wait a few minutes and try again", StringComparison.Ordinal),
            "Rate limit: that message says requests are left and to wait a few minutes, with no time and no word that the limit is used up");
        check(RateLimit.QuietUntil(RateLimitKind.HourlyGraphQl, now, reset, 2896) == now + RateLimit.QuietFor && RateLimit.QuietUntil(RateLimitKind.HourlyRest, now, reset, 1) == now + RateLimit.QuietFor
            && RateLimit.QuietUntil(RateLimitKind.HourlyGraphQl, now, reset, 0) == reset && RateLimit.QuietUntil(RateLimitKind.HourlyGraphQl, now, reset, null) == reset,
            "Rate limit: with some left a refusal is held back for five minutes, not until the hourly reset");

        // A rate limit through gh api is a failure that is said, and no missing feature (issue 152).
        const string name = "example-org/example-app";
        const string restLimit = "gh: API rate limit exceeded for user ID 1. (HTTP 403)";
        const string secondaryLimit = "gh: You have exceeded a secondary rate limit. Please wait a few minutes before you try again. (HTTP 403)";
        const string upgrade = "gh: Upgrade to GitHub Pro or make this repository public to enable this feature. (HTTP 403)";
        var none = CancellationToken.None;
        check(GhApi.Classify(1, restLimit) == ApiStatus.Failed && GhApi.Classify(1, secondaryLimit) == ApiStatus.Failed && GhApi.Classify(1, upgrade) == ApiStatus.NotAvailable,
            "Rate limit: a 403 that names a rate limit is Failed, and a plan's 403 is still NotAvailable");

        static RateLimitKind Refused(Func<Task> call)
        {
            try { call().GetAwaiter().GetResult(); return RateLimitKind.None; }
            catch (CommandFailedException ex) { return RateLimit.Kind(ex.Message); }
        }
        static RecordingRunner Failing(string error) => new() { Respond = (exe, a) => RecordingRunner.Fail(exe, a, error) };
        check(Refused(() => GitHubFor(Failing(restLimit), repo).BranchRulesAsync(name, "main", none)) == RateLimitKind.HourlyRest
            && Refused(() => GitHubFor(Failing(restLimit), repo).RepositoryDetailsAsync(name, none)) == RateLimitKind.HourlyRest,
            "Rate limit: the branch rules probe and the repository read throw for a call the hourly limit refused, so the limit is said");
        check(Refused(() => GitHubFor(Failing(secondaryLimit), repo).WorkflowsAsync(name, none)) == RateLimitKind.Secondary
            && Refused(() => GitHubFor(Failing("gh: GraphQL: API rate limit already exceeded for user ID 1."), repo).IssueActivityAsync([1], none)) == RateLimitKind.HourlyGraphQl,
            "Rate limit: so does a gh api call the secondary limit refused, and one through gh api graphql");
        check(GitHubFor(Failing(upgrade), repo).BranchRulesAsync(name, "main", none).GetAwaiter().GetResult().Status == ApiStatus.NotAvailable
            && GitHubFor(Failing("gh: Not Found (HTTP 404)"), repo).BranchRulesAsync(name, "main", none).GetAwaiter().GetResult().Status == ApiStatus.NotFound
            && GitHubFor(Failing("error connecting to api.github.com"), repo).BranchRulesAsync(name, "main", none).GetAwaiter().GetResult().Status == ApiStatus.Failed,
            "Rate limit: a plan's 403, a 404 and another failure are sorted and returned as before, without throwing");
        const string heading = "## API rate limit exceeded\n";
        var readme = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, heading) };
        check(GitHubFor(readme, repo).FileContentAsync(name, "README.md", none).GetAwaiter().GetResult() == heading,
            "Rate limit: a call that succeeded isn't read for a limit, whatever its output says");

        // The switches, which run outside the window.
        var said = new StringWriter();
        var refusedCall = RecordingRunner.Fail("gh", ["api", $"repos/{name}"], restLimit);
        int stopped = App.FromCommandLine(() => throw new CommandFailedException(refusedCall), said).GetAwaiter().GetResult();
        // On the thread pool, as the switches run it: the self-test's own thread is blocked while it waits.
        int later = Task.Run(() => App.FromCommandLine(async () => { await Task.Yield(); throw new CommandFailedException(RecordingRunner.Fail("gh", ["api", "graphql"], secondaryLimit)); }, said)).GetAwaiter().GetResult();
        check(stopped == 4 && later == App.RateLimitExitCode && said.ToString() == Strings.RateLimit_HourlyNoTime + Environment.NewLine + Strings.RateLimit_Secondary + Environment.NewLine,
            "Rate limit: a switch a limit stopped prints the limit's message and exits with 4");
        bool otherThrown = false;
        try { App.FromCommandLine(() => throw new CommandFailedException(RecordingRunner.Fail("git", ["status"], "fatal: not a git repository")), said).GetAwaiter().GetResult(); }
        catch (CommandFailedException) { otherThrown = true; }
        check(otherThrown && App.FromCommandLine(() => Task.FromResult(2), said).GetAwaiter().GetResult() == 2,
            "Rate limit: a switch gives its own exit code otherwise, and another failed command isn't taken for a limit");
    }
}
