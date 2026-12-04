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
}
