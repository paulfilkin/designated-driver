using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Save and share's Commit and Push on the default branch (issues 155 and 156): both off there, each with a line that
/// says why and points to Fix a problem. Commit during a merge or with a file in conflict (issue 163): off on any
/// branch, with a line of its own.
/// </summary>
public static partial class SelfTestRunner
{
    private static void SaveShareRuleChecks(Action<bool, string> check)
    {
        check(SaveShareRules.CanCommit(onMain: false, merging: false, hasChanges: true, messageAcceptable: true),
            "Save and share: Commit is on for a branch with changes and an acceptable message");
        check(!SaveShareRules.CanCommit(onMain: true, merging: false, hasChanges: true, messageAcceptable: true),
            "Save and share: Commit is off on the default branch, even with changes and an acceptable message");
        check(!SaveShareRules.CanCommit(false, false, hasChanges: false, messageAcceptable: true) && !SaveShareRules.CanCommit(false, false, hasChanges: true, messageAcceptable: false),
            "Save and share: Commit is off with nothing to commit or a message that breaks the rules");
        check(SaveShareRules.ShowsCommitOnMain(onMain: true, merging: false, hasChanges: true) && !SaveShareRules.ShowsCommitOnMain(true, false, hasChanges: false) && !SaveShareRules.ShowsCommitOnMain(false, false, true),
            "Save and share: the line pointing to Fix a problem shows on the default branch when there are changes, and not otherwise");
        check(string.Format(Strings.Save_CommitOnMain, "trunk").Contains("trunk", StringComparison.Ordinal) && Strings.Save_CommitOnMain.Contains("Fix a problem", StringComparison.Ordinal),
            "Save and share: the line names the default branch and Fix a problem");

        check(SaveShareRules.ShowsCommitMerging(mergeInProgress: true, hasConflicts: true) && SaveShareRules.ShowsCommitMerging(mergeInProgress: true, hasConflicts: false)
            && SaveShareRules.ShowsCommitMerging(mergeInProgress: false, hasConflicts: true) && !SaveShareRules.ShowsCommitMerging(false, false),
            "Save and share: the merge's line shows during a merge, resolved or not, and with a file in conflict outside one, and not otherwise");
        check(!SaveShareRules.CanCommit(onMain: false, merging: true, hasChanges: true, messageAcceptable: true),
            "Save and share: Commit is off during a merge or with a file in conflict, even with changes and an acceptable message");
        check(!SaveShareRules.ShowsCommitOnMain(onMain: true, merging: true, hasChanges: true),
            "Save and share: on the default branch during a merge the line pointing to Fix a problem's move doesn't show");
        var merging = GitStatus.Parse("# branch.head feature/42-feedback-export\nu UU N... 100644 100644 100644 100644 1111111 2222222 3333333 app/Program.cs\n");
        check(merging.HasConflicts && SaveShareRules.ShowsCommitMerging(mergeInProgress: false, merging.HasConflicts)
            && !SaveShareRules.CanCommit(merging.Branch == "main", SaveShareRules.ShowsCommitMerging(false, merging.HasConflicts), !merging.IsClean, messageAcceptable: true),
            "Save and share: a git status with an unmerged file turns Commit off");
        check(string.Format(Strings.Save_CommitConflicts, 2).Contains('2') && Strings.Save_CommitConflicts.Contains("markers", StringComparison.Ordinal)
            && Strings.Save_CommitConflicts.Contains("Fix a problem", StringComparison.Ordinal) && Strings.Save_CommitMerging.Contains("Fix a problem", StringComparison.Ordinal)
            && Strings.Save_FinishInFixProblem.Contains("Fix a problem", StringComparison.Ordinal),
            "Save and share: the merge's line counts the files in conflict, names the markers and Fix a problem, and so does its link");

        check(SaveShareRules.CanPush(onMain: false, hasUpstream: false, aheadOfUpstream: 0, behindUpstream: 0) && SaveShareRules.CanPush(false, hasUpstream: true, aheadOfUpstream: 2, behindUpstream: 0),
            "Save and share: Push is on for a branch not on GitHub yet, or with commits waiting");
        check(!SaveShareRules.CanPush(false, hasUpstream: true, aheadOfUpstream: 0, behindUpstream: 0),
            "Save and share: Push is off for a branch that is up to date with GitHub");
        check(!SaveShareRules.CanPush(onMain: true, hasUpstream: true, aheadOfUpstream: 1, behindUpstream: 0) && !SaveShareRules.CanPush(onMain: true, hasUpstream: false, aheadOfUpstream: 0, behindUpstream: 0),
            "Save and share: Push is off on the default branch, even with commits waiting");
        check(SaveShareRules.ShowsPushOnMain(onMain: true, aheadOfUpstream: 1) && !SaveShareRules.ShowsPushOnMain(true, aheadOfUpstream: 0) && !SaveShareRules.ShowsPushOnMain(false, 3),
            "Save and share: Push says why it is off on the default branch when commits are waiting there, and not otherwise");
        check(string.Format(Strings.Save_PushOnMain, "trunk").Contains("trunk", StringComparison.Ordinal) && Strings.Save_PushOnMain.Contains("pull request", StringComparison.Ordinal)
            && Strings.Save_PushOnMain.Contains("Fix a problem", StringComparison.Ordinal),
            "Save and share: Push's reason names the default branch, pull requests and Fix a problem");
    }
}
