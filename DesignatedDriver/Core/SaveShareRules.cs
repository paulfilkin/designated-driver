namespace DesignatedDriver.Core;

/// <summary>
/// What Save and share allows on the branch it is on (issue 155). Commit is off on the default branch, since a
/// commit there can't be pushed: Push is off on it and the convention's pre-push hook refuses it. A line under the
/// button points to Fix a problem, whose card moves the changes to a new branch. Push says the same when the default
/// branch has commits GitHub lacks (issue 156). Pure, so the self-test covers it.
/// </summary>
public static class SaveShareRules
{
    /// <summary>Commit is on with changes to commit and an acceptable message, and never on the default branch.</summary>
    public static bool CanCommit(bool onMain, bool hasChanges, bool messageAcceptable) => !onMain && hasChanges && messageAcceptable;

    /// <summary>The line under Commit, with its link to Fix a problem, shows on the default branch when there are changes to move.</summary>
    public static bool ShowsCommitOnMain(bool onMain, bool hasChanges) => onMain && hasChanges;

    /// <summary>Push is on for a branch not on GitHub yet or with commits waiting, and never on the default branch.</summary>
    public static bool CanPush(bool onMain, bool hasUpstream, int aheadOfUpstream) => !onMain && (!hasUpstream || aheadOfUpstream > 0);

    /// <summary>
    /// The line under Push, with its link to Fix a problem, shows on the default branch when it has commits waiting
    /// that can't be pushed (issue 156); the disabled button's help text then carries the same reason.
    /// </summary>
    public static bool ShowsPushOnMain(bool onMain, int aheadOfUpstream) => onMain && aheadOfUpstream > 0;
}
