using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>Whether Fix a problem's Undo the last commit is offered, and why not when it isn't.</summary>
public enum UndoState
{
    /// <summary>The last commit is the user's own and GitHub doesn't have it.</summary>
    Offered,
    /// <summary>There is no commit to undo.</summary>
    NoCommits,
    /// <summary>A merge is in progress, to finish or abandon first.</summary>
    MergeInProgress,
    /// <summary>The last commit is already on GitHub.</summary>
    Pushed,
    /// <summary>The last commit is a merge: undoing it would leave what it brought in as the user's own changes (issue 172).</summary>
    MergeCommit,
}

/// <summary>
/// The rule for Fix a problem's Undo the last commit, which runs git reset --soft HEAD~1. It is offered only for a
/// commit GitHub doesn't have yet, and never for a merge commit: the reset would leave everything the merge brought
/// in from the default branch staged as if it were the user's own work (issue 172). Pure, so the self-test covers it.
/// </summary>
public static class UndoCommit
{
    /// <summary>
    /// True when the branch has commits GitHub doesn't have: ahead of its upstream, or, on the default branch or a
    /// branch that was never pushed, ahead of origin's default branch.
    /// </summary>
    public static bool HasOwnCommits(bool onDefaultBranch, bool hasUpstream, int aheadOfUpstream, int aheadOfDefault)
        => onDefaultBranch ? aheadOfDefault > 0 : (hasUpstream ? aheadOfUpstream > 0 : aheadOfDefault > 0);

    public static UndoState State(bool onDefaultBranch, bool hasUpstream, int aheadOfUpstream, int aheadOfDefault, bool hasLastCommit, bool mergeInProgress, bool lastIsMerge)
    {
        if (!hasLastCommit) return UndoState.NoCommits;
        if (mergeInProgress) return UndoState.MergeInProgress;
        if (!HasOwnCommits(onDefaultBranch, hasUpstream, aheadOfUpstream, aheadOfDefault))
            return !onDefaultBranch && !hasUpstream ? UndoState.NoCommits : UndoState.Pushed;
        return lastIsMerge ? UndoState.MergeCommit : UndoState.Offered;
    }

    /// <summary>The line under the card's introduction: the commit that would be undone, or why none is.</summary>
    public static string Note(UndoState state, string lastCommit, string defaultBranch) => state switch
    {
        UndoState.Offered => string.Format(Strings.Fix_UndoLast, lastCommit),
        UndoState.NoCommits => string.Format(Strings.Fix_UndoNoCommits, defaultBranch),
        UndoState.MergeInProgress => Strings.Fix_UndoMerging,
        UndoState.MergeCommit => string.Format(Strings.Fix_UndoMergeCommit, lastCommit),
        _ => string.Format(Strings.Fix_UndoPushed, lastCommit),
    };
}
