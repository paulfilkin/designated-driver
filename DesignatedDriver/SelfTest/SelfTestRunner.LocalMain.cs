using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Commits on the local default branch that origin's lacks (issue 164): Start work is held, Tidy up doesn't pull, and
/// Fix a problem's summary counts them. The count itself runs with real Git in the Move from main checks.
/// </summary>
public static partial class SelfTestRunner
{
    private static void LocalMainChecks(Action<bool, string> check)
    {
        check(LocalMain.HoldsStart(1) && LocalMain.HoldsStart(3) && !LocalMain.HoldsStart(0),
            "Local main: Start work is held while local main has commits GitHub lacks, and not otherwise");

        check(LocalMain.TidyAction(onMain: false, ahead: 0) == TidyMainAction.SwitchAndPull && LocalMain.TidyAction(onMain: true, ahead: 0) == TidyMainAction.Pull,
            "Local main: with no commits of its own, Tidy up switches to main and pulls, or just pulls on main");
        check(LocalMain.TidyAction(onMain: true, ahead: 2) == TidyMainAction.Off,
            "Local main: on main with commits GitHub lacks, Tidy up's pull is off");
        check(LocalMain.TidyAction(onMain: false, ahead: 2) == TidyMainAction.SwitchOnly,
            "Local main: from another branch, Tidy up switches to main without pulling when main has commits GitHub lacks");
        check(LocalMain.TidyLinksToFix(onMain: true, ahead: 1) && !LocalMain.TidyLinksToFix(onMain: false, ahead: 1) && !LocalMain.TidyLinksToFix(true, 0),
            "Local main: Tidy up links to Fix a problem only on main, where the move applies");
        check(LocalMain.ShowsInSummary(onMain: true, ahead: 1) && !LocalMain.ShowsInSummary(onMain: false, ahead: 4) && !LocalMain.ShowsInSummary(true, 0),
            "Local main: Fix a problem's summary counts the commits on main, and not on another branch or with none");

        var recorder = new RecordingRunner();
        var git = new GitService(recorder, () => Path.GetTempPath());
        int none = git.DefaultBranchAheadAsync("trunk", CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 1 && recorder.Calls[0].Arguments.SequenceEqual(["rev-list", "--count", "origin/trunk..refs/heads/trunk"]) && none == 0,
            "Local main: the count is git rev-list of the local default branch against origin's, and nought when it can't be read");

        check(string.Format(Strings.StartWork_MainAhead, "trunk", 2).Contains("trunk", StringComparison.Ordinal) && string.Format(Strings.StartWork_MainAhead, "trunk", 2).Contains('2')
            && string.Format(Strings.StartWork_MainAheadOnMain, "trunk").Contains("Fix a problem", StringComparison.Ordinal)
            && string.Format(Strings.StartWork_MainAheadElsewhere, "fix/9-dates", "trunk").Contains("Tidy up", StringComparison.Ordinal)
            && string.Format(Strings.StartWork_StillAhead, "trunk", 2).Contains("trunk", StringComparison.Ordinal),
            "Local main: Start work's notice names the default branch and the count, and where to go: Fix a problem on main, Tidy up first from another branch");
        check(string.Format(Strings.Tidy_MainAhead, "trunk", 2).Contains("Fix a problem", StringComparison.Ordinal) && string.Format(Strings.Tidy_MainAhead, "trunk", 2).Contains("trunk", StringComparison.Ordinal)
            && string.Format(Strings.Tidy_MainAheadElsewhere, "fix/9-dates", "trunk", 2).Contains("doesn't pull", StringComparison.Ordinal)
            && string.Format(Strings.Tidy_SwitchOnly, "trunk") == "Switch to trunk" && string.Format(Strings.Tidy_SwitchOnlyHelp, "trunk").Contains("git switch trunk", StringComparison.Ordinal)
            && string.Format(Strings.Tidy_SwitchedOnly, "trunk", 2).Contains("nothing pulled", StringComparison.Ordinal),
            "Local main: Tidy up says why the pull is off, and that its button only switches from another branch");
        check(string.Format(Strings.Fix_MainAhead, 2, "trunk") == "2 commit(s) on trunk that origin/trunk doesn't have.",
            "Local main: Fix a problem's line counts the commits and names the default branch");
    }
}
