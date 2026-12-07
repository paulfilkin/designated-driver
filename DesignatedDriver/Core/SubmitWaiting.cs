using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>What an open pull request is waiting for, as Submit says it (issue 171).</summary>
public enum SubmitWait
{
    /// <summary>A reviewer asked for changes.</summary>
    ChangesRequested,
    /// <summary>The branch conflicts with the default branch.</summary>
    Conflict,
    /// <summary>The branch is behind the default branch, and the rules ask for it to be up to date.</summary>
    Behind,
    /// <summary>Commits that aren't pushed, or changed files that aren't committed.</summary>
    NotPushed,
    /// <summary>Approved, and nothing above: it waits to be merged.</summary>
    Approved,
    /// <summary>Nothing above: it waits for review.</summary>
    Review,
}

/// <summary>Where a line about an open pull request sends the author.</summary>
public enum SubmitWaitLink { None, FixProblem, SaveAndShare }

/// <summary>
/// The lines Submit shows above the checks once a branch has an open pull request (issue 171). They come from what
/// the screen has already read: the pull request's review decision and merge state, and the branch's status. Each
/// state that is for the author to act on gets a line, in a fixed order; with none, one line says who the pull
/// request waits for. Pure, so the self-test covers it.
/// </summary>
public static class SubmitWaiting
{
    /// <summary>
    /// The states that apply, in the order they are shown. GitHub reports a conflict or a branch behind, never
    /// both; an unknown merge state says nothing.
    /// </summary>
    public static List<SubmitWait> For(string reviewDecision, string mergeStateStatus, int unpushedCommits, int changedFiles)
    {
        var waits = new List<SubmitWait>();
        var decision = reviewDecision.Trim().ToUpperInvariant();
        var state = mergeStateStatus.Trim().ToUpperInvariant();
        if (decision == "CHANGES_REQUESTED") waits.Add(SubmitWait.ChangesRequested);
        if (state == "DIRTY") waits.Add(SubmitWait.Conflict);
        else if (state == "BEHIND") waits.Add(SubmitWait.Behind);
        if (unpushedCommits > 0 || changedFiles > 0) waits.Add(SubmitWait.NotPushed);
        if (waits.Count == 0) waits.Add(decision == "APPROVED" ? SubmitWait.Approved : SubmitWait.Review);
        return waits;
    }

    /// <summary>True when the state is for the author to act on.</summary>
    public static bool NeedsAuthor(SubmitWait wait) => wait is not (SubmitWait.Approved or SubmitWait.Review);

    /// <summary>The screen that deals with the state: Fix a problem updates the branch, Save and share commits and pushes.</summary>
    public static SubmitWaitLink LinkFor(SubmitWait wait) => wait switch
    {
        SubmitWait.Conflict or SubmitWait.Behind => SubmitWaitLink.FixProblem,
        SubmitWait.NotPushed => SubmitWaitLink.SaveAndShare,
        _ => SubmitWaitLink.None,
    };

    /// <summary>The line for a state.</summary>
    public static string Text(SubmitWait wait, string defaultBranch, int unpushedCommits, int changedFiles) => wait switch
    {
        SubmitWait.ChangesRequested => Strings.Submit_WaitChangesRequested,
        SubmitWait.Conflict => string.Format(Strings.Submit_WaitConflict, defaultBranch),
        SubmitWait.Behind => string.Format(Strings.Submit_WaitBehind, defaultBranch),
        SubmitWait.NotPushed when unpushedCommits > 0 && changedFiles > 0 => string.Format(Strings.Submit_WaitCommitsAndFiles, unpushedCommits, changedFiles),
        SubmitWait.NotPushed when unpushedCommits > 0 => string.Format(Strings.Submit_WaitCommits, unpushedCommits),
        SubmitWait.NotPushed => string.Format(Strings.Submit_WaitFiles, changedFiles),
        SubmitWait.Approved => Strings.Submit_WaitApproved,
        _ => Strings.Submit_WaitReview,
    };
}
