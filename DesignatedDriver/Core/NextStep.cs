using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>A step of the workflow that a screen sees done, and that another screen follows (issue 173).</summary>
public enum WorkflowStep
{
    /// <summary>Save and share: everything on the branch is on GitHub.</summary>
    Pushed,
    /// <summary>Submit: the pull request's checks have finished and passed.</summary>
    ChecksPassed,
    /// <summary>Review: a pull request was merged there.</summary>
    Merged,
    /// <summary>Tidy up: on the default branch, pulled, with nothing to delete or update.</summary>
    TidiedUp,
    /// <summary>Fix a problem: changes or commits were moved from the default branch to a new one.</summary>
    MovedFromMain,
    /// <summary>Fix a problem: a merge was finished and pushed.</summary>
    MergeFinished,
}

/// <summary>
/// The link each workflow screen shows to the step that follows, once its own is done (issue 173): which screen it
/// opens, when the step counts as done, and what the notice says. A link is not shown for a screen the user's role
/// doesn't see. Pure, so the self-test covers it.
/// </summary>
public static class NextStep
{
    /// <summary>
    /// The screen that follows a step, or null when there is none to link to: Review for a role that can't review,
    /// Tidy up for a repository with no folder on this computer. A finished merge leads back to Submit when Submit's
    /// update from the default branch started it, and to Save and share otherwise.
    /// </summary>
    public static Screen? After(WorkflowStep step, Role role, bool hasFolder = true, bool mergeStartedOnSubmit = false) => step switch
    {
        WorkflowStep.Pushed => Screen.Submit,
        WorkflowStep.ChecksPassed => ScreenCatalogue.ScreensFor(role).Contains(Screen.Review) ? Screen.Review : null,
        WorkflowStep.Merged => hasFolder ? Screen.TidyUp : null,
        WorkflowStep.TidiedUp => Screen.StartWork,
        WorkflowStep.MovedFromMain => Screen.SaveAndShare,
        WorkflowStep.MergeFinished => mergeStartedOnSubmit ? Screen.Submit : Screen.SaveAndShare,
        _ => null,
    };

    /// <summary>The link's text and accessible name: "Go to" and the screen's name as the navigation has it.</summary>
    public static string Label(Screen screen) => string.Format(Strings.Next_GoTo, ScreenCatalogue.Title(screen));

    /// <summary>
    /// Save and share's step is done when everything on the branch is on GitHub: a branch other than the default,
    /// with a copy on GitHub, nothing uncommitted, nothing to push or pull, no merge in progress, and a pull request
    /// that isn't merged already (Tidy up follows that, and the screen says so itself).
    /// </summary>
    public static bool SaveAndShareDone(bool onDefaultBranch, bool hasLiveUpstream, int aheadOfUpstream, int behindUpstream, bool clean, bool merging, bool pullRequestMerged)
        => !onDefaultBranch && hasLiveUpstream && aheadOfUpstream == 0 && behindUpstream == 0 && clean && !merging && !pullRequestMerged;

    /// <summary>Submit's step is done when the pull request has checks, all finished, and none failed.</summary>
    public static bool SubmitDone(bool finished, string overall) => finished && overall == "pass";

    /// <summary>
    /// Tidy up's step is done on the default branch with nothing to pull, no commits GitHub lacks, nothing
    /// uncommitted, and nothing its badge counts: no merged branch to delete and no branch to update.
    /// </summary>
    public static bool TidyUpDone(bool onDefaultBranch, int behindUpstream, int aheadOfGitHub, bool clean, int toTidy)
        => onDefaultBranch && behindUpstream == 0 && aheadOfGitHub == 0 && clean && toTidy == 0;

    /// <summary>What Submit records when its update stops on a conflict: the repository and the branch being merged into.</summary>
    public static string MergeKey(string ownerAndName, string branch) => ownerAndName.ToLowerInvariant() + "\n" + branch;

    /// <summary>True when the merge being finished on this repository and branch is the one Submit started.</summary>
    public static bool StartedOnSubmit(string recorded, string ownerAndName, string branch)
        => recorded.Length > 0 && branch.Length > 0 && recorded == MergeKey(ownerAndName, branch);

    /// <summary>The notice's sentence: what is done, and what the next screen does. The number is the merged pull request's.</summary>
    public static string Text(WorkflowStep step, Screen target, string defaultBranch, int pullRequest = 0) => step switch
    {
        WorkflowStep.Pushed => Strings.Next_Pushed,
        WorkflowStep.ChecksPassed => Strings.Next_ChecksPassed,
        WorkflowStep.Merged => string.Format(Strings.Next_Merged, pullRequest, defaultBranch),
        WorkflowStep.TidiedUp => string.Format(Strings.Next_TidiedUp, defaultBranch),
        WorkflowStep.MovedFromMain => Strings.Next_Moved,
        _ => target == Screen.Submit ? Strings.Next_MergeFinishedSubmit : Strings.Next_MergeFinished,
    };
}
