using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>The link each workflow screen shows to the step that follows (issue 173).</summary>
public static partial class SelfTestRunner
{
    private static void NextStepChecks(Action<bool, string> check)
    {
        check(NextStep.After(WorkflowStep.Pushed, Role.Write) == Screen.Submit && NextStep.After(WorkflowStep.Pushed, Role.Read) == Screen.Submit,
            "Next step: a push is followed by Submit, whatever the role");
        check(NextStep.After(WorkflowStep.ChecksPassed, Role.Admin) == Screen.Review && NextStep.After(WorkflowStep.ChecksPassed, Role.Write) == Screen.Review
            && NextStep.After(WorkflowStep.ChecksPassed, Role.Read) is null && NextStep.After(WorkflowStep.ChecksPassed, Role.Triage) is null,
            "Next step: passed checks are followed by Review, and by nothing for a role that doesn't see Review");
        check(NextStep.After(WorkflowStep.ChecksPassed, Role.Unknown) == Screen.Review == ScreenCatalogue.ScreensFor(Role.Unknown).Contains(Screen.Review),
            "Next step: a role that couldn't be read gets the link exactly when the navigation shows Review");
        check(NextStep.After(WorkflowStep.Merged, Role.Admin) == Screen.TidyUp && NextStep.After(WorkflowStep.Merged, Role.Admin, hasFolder: false) is null,
            "Next step: a merge is followed by Tidy up, where the repository has a folder on this computer");
        check(NextStep.After(WorkflowStep.TidiedUp, Role.Read) == Screen.StartWork && NextStep.After(WorkflowStep.MovedFromMain, Role.Read) == Screen.SaveAndShare,
            "Next step: Tidy up is followed by Start work, and a move from main by Save and share");
        check(NextStep.After(WorkflowStep.MergeFinished, Role.Write) == Screen.SaveAndShare && NextStep.After(WorkflowStep.MergeFinished, Role.Write, mergeStartedOnSubmit: true) == Screen.Submit,
            "Next step: a finished merge is followed by Submit when Submit started it, and by Save and share otherwise");
        check(Enum.GetValues<WorkflowStep>().All(s => NextStep.After(s, Role.Admin, hasFolder: true) is { } screen && ScreenCatalogue.ScreensFor(Role.Admin).Contains(screen)),
            "Next step: every step has a screen to follow it for an admin, and the navigation shows it");

        static bool Saved(bool onMain = false, bool live = true, int ahead = 0, int behind = 0, bool clean = true, bool merging = false, bool merged = false)
            => NextStep.SaveAndShareDone(onMain, live, ahead, behind, clean, merging, merged);
        check(Saved(), "Next step: Save and share is done with everything on the branch on GitHub");
        check(!Saved(onMain: true) && !Saved(live: false) && !Saved(ahead: 1) && !Saved(behind: 1) && !Saved(clean: false) && !Saved(merging: true) && !Saved(merged: true),
            "Next step: not on main, never pushed, with commits to push or pull, files to commit, a merge in progress, or a pull request already merged");

        check(NextStep.SubmitDone(true, "pass") && !NextStep.SubmitDone(false, "pass") && !NextStep.SubmitDone(true, "fail") && !NextStep.SubmitDone(true, "pending") && !NextStep.SubmitDone(false, "none"),
            "Next step: Submit is done when the checks have finished and none failed");

        static bool Tidied(bool onMain = true, int behind = 0, int ahead = 0, bool clean = true, int toTidy = 0)
            => NextStep.TidyUpDone(onMain, behind, ahead, clean, toTidy);
        check(Tidied() && !Tidied(onMain: false) && !Tidied(behind: 2) && !Tidied(ahead: 1) && !Tidied(clean: false) && !Tidied(toTidy: 1),
            "Next step: Tidy up is done on main, pulled, with nothing uncommitted and nothing to delete or update");

        var key = NextStep.MergeKey("PaulFilkin/Designated-Driver", "fix/7-login");
        check(NextStep.StartedOnSubmit(key, "paulfilkin/designated-driver", "fix/7-login") && !NextStep.StartedOnSubmit(key, "paulfilkin/designated-driver", "fix/8-other")
            && !NextStep.StartedOnSubmit(key, "paulfilkin/other", "fix/7-login") && !NextStep.StartedOnSubmit("", "paulfilkin/designated-driver", "fix/7-login")
            && !NextStep.StartedOnSubmit(NextStep.MergeKey("a/b", ""), "a/b", ""),
            "Next step: a merge is Submit's only on the repository and branch Submit recorded");

        check(NextStep.Label(Screen.Submit) == "Go to " + Strings.Nav_Submit && NextStep.Label(Screen.TidyUp) == "Go to " + Strings.Nav_TidyUp
            && NextStep.Label(Screen.SaveAndShare) == Strings.StartWork_GoToSaveAndShare && NextStep.Label(Screen.StartWork) == Strings.Work_GoToStartWork,
            "Next step: each link is named Go to and the screen's name, as the links that already exist are");
        check(NextStep.Text(WorkflowStep.Merged, Screen.TidyUp, "trunk", 41) == string.Format(Strings.Next_Merged, 41, "trunk")
            && NextStep.Text(WorkflowStep.Merged, Screen.TidyUp, "trunk", 41).Contains("#41", StringComparison.Ordinal)
            && NextStep.Text(WorkflowStep.TidiedUp, Screen.StartWork, "trunk").Contains("trunk", StringComparison.Ordinal),
            "Next step: the merge's sentence names the pull request, and Tidy up's the default branch");
        check(NextStep.Text(WorkflowStep.MergeFinished, Screen.Submit, "main") == Strings.Next_MergeFinishedSubmit
            && NextStep.Text(WorkflowStep.MergeFinished, Screen.SaveAndShare, "main") == Strings.Next_MergeFinished
            && Enum.GetValues<WorkflowStep>().Select(s => NextStep.Text(s, Screen.Submit, "main", 1)).Distinct().Count() == Enum.GetValues<WorkflowStep>().Length,
            "Next step: a finished merge's sentence follows where its link goes, and every step has its own sentence");
    }
}
