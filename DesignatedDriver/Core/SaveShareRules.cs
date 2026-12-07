namespace DesignatedDriver.Core;

/// <summary>
/// What Save and share allows on the branch it is on (issue 155). Commit is off on the default branch, since a
/// commit there can't be pushed: Push is off on it and the convention's pre-push hook refuses it. A line under the
/// button points to Fix a problem, whose card moves the changes to a new branch. Push says the same when the default
/// branch has commits GitHub lacks (issue 156). Commit is also off during a merge or with a file in conflict, on any
/// branch (issue 163): it stages everything, which marks a conflicted file resolved and commits its markers. Push
/// is off while GitHub's copy of the branch has commits it lacks, and a pull is offered (issue 165). Pure, so the
/// self-test covers it.
/// </summary>
public static class SaveShareRules
{
    /// <summary>
    /// Commit is on with changes to commit and an acceptable message, never on the default branch, and never during a
    /// merge or with a file in conflict (merging, from ShowsCommitMerging).
    /// </summary>
    public static bool CanCommit(bool onMain, bool merging, bool hasChanges, bool messageAcceptable) => !onMain && !merging && hasChanges && messageAcceptable;

    /// <summary>
    /// The line under Commit, with its link to Fix a problem, shows on the default branch when there are changes to
    /// move. Not during a merge or with a file in conflict: Fix a problem's move is off then, and the merge's line shows.
    /// </summary>
    public static bool ShowsCommitOnMain(bool onMain, bool merging, bool hasChanges) => onMain && !merging && hasChanges;

    /// <summary>
    /// The line under Commit that sends the user to Fix a problem's Conflict card shows during a merge, resolved or
    /// not, and with any file in conflict outside one (issue 163). Commit is off whenever it shows.
    /// </summary>
    public static bool ShowsCommitMerging(bool mergeInProgress, bool hasConflicts) => mergeInProgress || hasConflicts;

    /// <summary>
    /// Push is on for a branch not on GitHub yet or with commits waiting, never on the default branch, and never while
    /// GitHub's copy of the branch has commits it lacks (issue 165): Git would refuse the push.
    /// </summary>
    public static bool CanPush(bool onMain, bool hasUpstream, int aheadOfUpstream, int behindUpstream)
        => !onMain && (!hasUpstream || (aheadOfUpstream > 0 && !UpstreamSync.HoldsPush(behindUpstream)));

    /// <summary>
    /// Push with what issue 167 adds. An upstream that is gone is no upstream: the branch is pushed again as a first
    /// push, not reported as pushed. And on a branch whose pull request is merged Push is off, with or without
    /// commits made since: it would only bring the branch back on GitHub.
    /// </summary>
    public static bool CanPush(bool onMain, bool hasUpstream, bool upstreamGone, int aheadOfUpstream, int behindUpstream, MergedWork work)
        => !MergedBranch.HoldsPush(work) && CanPush(onMain, hasUpstream && !upstreamGone, aheadOfUpstream, behindUpstream);

    /// <summary>
    /// The line under Push that counts the commits GitHub has and the branch lacks, with Pull from GitHub, shows on a
    /// branch other than the default that is behind its upstream (issue 165). The default branch is pulled from Tidy up.
    /// </summary>
    public static bool ShowsPull(bool onMain, bool hasUpstream, int behindUpstream) => !onMain && hasUpstream && UpstreamSync.HoldsPush(behindUpstream);

    /// <summary>
    /// Pull from GitHub is on when its line shows, with nothing uncommitted and no merge in progress: the pull is a
    /// merge, and a conflict in it mustn't mix with uncommitted work.
    /// </summary>
    public static bool CanPull(bool showsPull, bool clean, bool merging) => showsPull && clean && !merging;

    /// <summary>
    /// The line under Push, with its link to Fix a problem, shows on the default branch when it has commits waiting
    /// that can't be pushed (issue 156); the disabled button's help text then carries the same reason.
    /// </summary>
    public static bool ShowsPushOnMain(bool onMain, int aheadOfUpstream) => onMain && aheadOfUpstream > 0;

    /// <summary>
    /// What Push's line on the default branch sends the user to do (issue 178): Fix a problem's move, or, during a
    /// merge or with a file in conflict (merging, from ShowsCommitMerging), the merge first, since the move is off
    /// until it is finished or abandoned. Nothing when the line doesn't show.
    /// </summary>
    public static PushOnMainStep PushOnMain(bool onMain, int aheadOfUpstream, bool merging)
        => !ShowsPushOnMain(onMain, aheadOfUpstream) ? PushOnMainStep.None : merging ? PushOnMainStep.MergeFirst : PushOnMainStep.Move;
}

/// <summary>The step Push's line on the default branch names: none, Fix a problem's move, or the merge to finish or abandon first.</summary>
public enum PushOnMainStep { None, Move, MergeFirst }
