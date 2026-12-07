namespace DesignatedDriver.Core;

/// <summary>
/// What Save and share allows on the branch it is on (issue 155). Commit is off on the default branch, since a
/// commit there can't be pushed: Push is off on it and the convention's pre-push hook refuses it. A line under the
/// button points to Fix a problem, whose card moves the changes to a new branch. Pure, so the self-test covers it.
/// </summary>
public static class SaveShareRules
{
    /// <summary>Commit is on with changes to commit and an acceptable message, and never on the default branch.</summary>
    public static bool CanCommit(bool onMain, bool hasChanges, bool messageAcceptable) => !onMain && hasChanges && messageAcceptable;

    /// <summary>The line under Commit, with its link to Fix a problem, shows on the default branch when there are changes to move.</summary>
    public static bool ShowsCommitOnMain(bool onMain, bool hasChanges) => onMain && hasChanges;
}
