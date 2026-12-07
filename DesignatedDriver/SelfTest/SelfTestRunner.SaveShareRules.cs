using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>Save and share's Commit on the default branch (issue 155): off there, with a line that points to Fix a problem.</summary>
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
    }
}
