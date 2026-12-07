using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Save and share's Commit and Push on the default branch (issues 155 and 156): both off there, each with a line that
/// says why and points to Fix a problem.
/// </summary>
public static partial class SelfTestRunner
{
    private static void SaveShareRuleChecks(Action<bool, string> check)
    {
        check(SaveShareRules.CanCommit(onMain: false, hasChanges: true, messageAcceptable: true),
            "Save and share: Commit is on for a branch with changes and an acceptable message");
        check(!SaveShareRules.CanCommit(onMain: true, hasChanges: true, messageAcceptable: true),
            "Save and share: Commit is off on the default branch, even with changes and an acceptable message");
        check(!SaveShareRules.CanCommit(false, hasChanges: false, messageAcceptable: true) && !SaveShareRules.CanCommit(false, hasChanges: true, messageAcceptable: false),
            "Save and share: Commit is off with nothing to commit or a message that breaks the rules");
        check(SaveShareRules.ShowsCommitOnMain(onMain: true, hasChanges: true) && !SaveShareRules.ShowsCommitOnMain(true, hasChanges: false) && !SaveShareRules.ShowsCommitOnMain(false, true),
            "Save and share: the line pointing to Fix a problem shows on the default branch when there are changes, and not otherwise");
        check(string.Format(Strings.Save_CommitOnMain, "trunk").Contains("trunk", StringComparison.Ordinal) && Strings.Save_CommitOnMain.Contains("Fix a problem", StringComparison.Ordinal),
            "Save and share: the line names the default branch and Fix a problem");

        check(SaveShareRules.CanPush(onMain: false, hasUpstream: false, aheadOfUpstream: 0) && SaveShareRules.CanPush(false, hasUpstream: true, aheadOfUpstream: 2),
            "Save and share: Push is on for a branch not on GitHub yet, or with commits waiting");
        check(!SaveShareRules.CanPush(false, hasUpstream: true, aheadOfUpstream: 0),
            "Save and share: Push is off for a branch that is up to date with GitHub");
        check(!SaveShareRules.CanPush(onMain: true, hasUpstream: true, aheadOfUpstream: 1) && !SaveShareRules.CanPush(onMain: true, hasUpstream: false, aheadOfUpstream: 0),
            "Save and share: Push is off on the default branch, even with commits waiting");
        check(SaveShareRules.ShowsPushOnMain(onMain: true, aheadOfUpstream: 1) && !SaveShareRules.ShowsPushOnMain(true, aheadOfUpstream: 0) && !SaveShareRules.ShowsPushOnMain(false, 3),
            "Save and share: Push says why it is off on the default branch when commits are waiting there, and not otherwise");
        check(string.Format(Strings.Save_PushOnMain, "trunk").Contains("trunk", StringComparison.Ordinal) && Strings.Save_PushOnMain.Contains("pull request", StringComparison.Ordinal)
            && Strings.Save_PushOnMain.Contains("Fix a problem", StringComparison.Ordinal),
            "Save and share: Push's reason names the default branch, pull requests and Fix a problem");
    }
}
