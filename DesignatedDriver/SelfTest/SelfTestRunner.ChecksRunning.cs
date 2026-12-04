using System.Windows;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Running checks (issue 117): which are named, the banner's text and what it announces, and the merge with bypass
/// waiting for them.
/// </summary>
public static partial class SelfTestRunner
{
    private static void ChecksRunningChecks(Action<bool, string> check)
    {
        static GhStatusCheck Run(string name, string status, string conclusion = "") => new() { TypeName = "CheckRun", Name = name, Status = status, Conclusion = conclusion };
        static GhStatusCheck Status(string context, string state) => new() { TypeName = "StatusContext", Context = context, State = state };
        static GhPullRequest Pr(string decision, string state, params GhStatusCheck[] checks) => new()
        {
            Number = 41, Title = "Test", HeadRefName = "feature/41-test", ReviewDecision = decision, MergeStateStatus = state,
            Author = new GhUser { Login = "contributor" }, StatusCheckRollup = [.. checks],
        };

        var running = Pr("REVIEW_REQUIRED", "BLOCKED",
            Run("Pull request hygiene", "COMPLETED", "SUCCESS"), Run("Build and test", "IN_PROGRESS"), Run("Analyse (csharp)", "QUEUED"),
            Status("ci/legacy", "PENDING"), Run("Build and test", "IN_PROGRESS"));
        check(ReviewRules.RunningChecks(running).SequenceEqual(["Build and test", "Analyse (csharp)", "ci/legacy"]) && ReviewRules.ChecksRunning(running),
            "Running checks: check runs and commit statuses still running are named, each once, finished ones left out");
        var failedWhileRunning = Pr("APPROVED", "BLOCKED", Run("Build and test", "COMPLETED", "FAILURE"), Run("Analyse (csharp)", "IN_PROGRESS"));
        check(ReviewRules.ChecksRunning(failedWhileRunning) && ReviewRules.RunningChecks(failedWhileRunning).SequenceEqual(["Analyse (csharp)"]),
            "Running checks: a failed check doesn't hide the ones still running");
        var finished = Pr("REVIEW_REQUIRED", "BLOCKED", Run("Build and test", "COMPLETED", "FAILURE"), Run("Analyse (csharp)", "COMPLETED", "SUCCESS"));
        check(!ReviewRules.ChecksRunning(finished) && ReviewRules.RunningChecks(finished).Count == 0 && !ReviewRules.ChecksRunning(Pr("APPROVED", "CLEAN")),
            "Running checks: none once they have all finished, or when there are none");

        check(ReviewRules.RunningText(["Build and test", "Analyse (csharp)"]) == "Checks are running: Build and test, Analyse (csharp)." && ReviewRules.RunningText([]) == Strings.Checks_Running,
            "Running checks: the banner names them, or says checks are running when none has a name");

        check(!ReviewRules.MayMerge(running, bypass: true) && ReviewRules.MayMerge(finished, bypass: true) && !ReviewRules.MayMerge(failedWhileRunning, bypass: true),
            "Running checks: merge with bypass waits while any check runs, and may go ahead once they finish, pass or fail");
        check(ReviewRules.OffersBypass(running, "paul") && !ReviewRules.MayMerge(running, bypass: false),
            "Running checks: the bypass card still shows while they run, held, and the ordinary merge waits as before");

        if (Application.Current is null)
        {
            check(true, "Running checks: no WPF application, so the banner checks were skipped");
            return;
        }
        var banner = new ChecksBanner();
        var appeared = banner.Update(41, true, ["Build and test"], "Review looks again every 20 seconds.");
        var again = banner.Update(41, true, ["Build and test"], "Review looks again every 20 seconds.");
        var shown = banner.Element.Visibility == Visibility.Visible;
        var done = banner.Update(41, false, [], "");
        check(appeared == "Checks are running: Build and test." && again == "" && shown && done == Strings.Checks_Finished && banner.Element.Visibility == Visibility.Collapsed,
            "Running checks: the banner is announced when it appears and when the checks finish, and not on every read between");
        banner.Update(41, true, ["Build and test"], "");
        check(banner.Update(42, false, [], "") == "" && banner.Update(43, true, [], "") == Strings.Checks_Running,
            "Running checks: picking another pull request announces no finish, and a new one's running checks are announced");
    }

    /// <summary>Required checks not started yet (issue 119): when a pull request with none waits for them, for how long, and what reads them.</summary>
    private static void ChecksNotStartedChecks(Action<bool, string> check)
    {
        var opened = new DateTime(2026, 12, 4, 1, 35, 0, DateTimeKind.Utc);
        var none = new GhPullRequest { Number = 118, CreatedAt = opened, ReviewDecision = "REVIEW_REQUIRED", MergeStateStatus = "BLOCKED", Author = new GhUser { Login = "paulfilkin" } };
        var some = new GhPullRequest { Number = 118, CreatedAt = opened, MergeStateStatus = "BLOCKED", StatusCheckRollup = [new GhStatusCheck { TypeName = "CheckRun", Name = "Build and test", Status = "IN_PROGRESS" }] };
        string[] required = ["Build and test"];

        check(ReviewRules.NoChecksWait(none, required, opened, opened.AddMinutes(4)) == ChecksWait.NotStarted && ReviewRules.ChecksNotStarted(none, required, opened, opened.AddMinutes(4)),
            "Checks not started: a pull request with none, where the rules require one, waits for them");
        check(ReviewRules.NoChecksWait(none, required, opened, opened.AddMinutes(10)) == ChecksWait.NoneAfterLimit && ReviewRules.NoChecksWait(none, required, default, opened) == ChecksWait.NoneAfterLimit,
            "Checks not started: after 10 minutes, or with no known start, it no longer waits");
        check(ReviewRules.NoChecksWait(none, [], opened, opened.AddMinutes(1)) == ChecksWait.None && ReviewRules.NoChecksWait(some, required, opened, opened.AddMinutes(1)) == ChecksWait.None
            && ReviewRules.NoChecksWait(new GhPullRequest { IsDraft = true, CreatedAt = opened }, required, opened, opened.AddMinutes(1)) == ChecksWait.None,
            "Checks not started: nothing to wait for where the rules require no check, checks have appeared, or it is a draft");
        check(ReviewRules.WaitingSince(opened, opened.AddMinutes(3)) == opened.AddMinutes(3) && ReviewRules.WaitingSince(opened, opened.AddHours(-5)) == opened && ReviewRules.WaitingSince(opened, null) == opened,
            "Checks not started: the wait counts from the later of the opening and the latest commit");
        check(!ReviewRules.MayMerge(none, bypass: true, ChecksWait.NotStarted) && ReviewRules.MayMerge(none, bypass: true, ChecksWait.NoneAfterLimit) && ReviewRules.MayMerge(none, bypass: true)
            && ReviewRules.HoldsBypass(none, ChecksWait.NotStarted) && !ReviewRules.HoldsBypass(none, ChecksWait.NoneAfterLimit),
            "Checks not started: merge with bypass waits for them, and is offered again once the limit has passed");

        // Reading what the rules require: the ruleset's checks without another call, else classic protection's.
        var repo = SampleRepository("example-org", "example-app");
        var ruled = new RecordingRunner();
        var rules = new List<GhBranchRule> { new() { Type = "required_status_checks", Parameters = new GhBranchRuleParameters { RequiredStatusChecks = [new GhRequiredCheck { Context = "Build and test" }] } } };
        var fromRules = GitHubFor(ruled, repo).RequiredChecksAsync(rules, repo.OwnerAndName, "main", CancellationToken.None).GetAwaiter().GetResult();
        var classic = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, Sample("branch-protection-checks.json")) };
        var fromClassic = GitHubFor(classic, repo).RequiredChecksAsync([], repo.OwnerAndName, "main", CancellationToken.None).GetAwaiter().GetResult();
        check(fromRules.SequenceEqual(["Build and test"]) && ruled.Calls.Count == 0 && fromClassic.Count > 0 && classic.Calls.Count == 1
            && classic.Calls[0].Is("api", "repos/example-org/example-app/branches/main/protection/required_status_checks"),
            "Checks not started: the required checks come from the rules, else from classic branch protection in one call");

        var dated = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "2026-12-04T01:33:20Z\n") };
        var latest = GitHubFor(dated, repo).LatestCommitDateAsync(118, CancellationToken.None).GetAwaiter().GetResult();
        var failed = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Fail(exe, a, "HTTP 502") };
        check(latest == new DateTime(2026, 12, 4, 1, 33, 20, DateTimeKind.Utc) && latest?.Kind == DateTimeKind.Utc
            && dated.Calls[0].Is("pr", "view", "118", "--json", "commits", "--jq", ".commits[-1].committedDate")
            && GitHubFor(failed, repo).LatestCommitDateAsync(118, CancellationToken.None).GetAwaiter().GetResult() is null,
            "Checks not started: the latest commit's date is read in UTC, and is unknown when the read fails");

        if (Application.Current is null)
        {
            check(true, "Checks not started: no WPF application, so the banner checks were skipped");
            return;
        }
        var banner = new ChecksBanner();
        var waiting = banner.Update(118, ChecksBannerState.NotStarted, [], "");
        var started = banner.Update(118, ChecksBannerState.Running, ["Build and test"], "");
        var finished = banner.Update(118, ChecksBannerState.Hidden, [], "");
        check(waiting == Strings.Checks_NotStarted && started == "Checks are running: Build and test." && finished == Strings.Checks_Finished,
            "Checks not started: the banner says so, then names the checks once they start, then says they finished");
        var limit = banner.Update(119, ChecksBannerState.NoneAfterLimit, [], "");
        check(limit == "No checks have started after 10 minutes." && banner.Update(119, ChecksBannerState.Hidden, [], "") == "",
            "Checks not started: after the limit the banner says none has started, and its going isn't announced as a finish");
    }
}
