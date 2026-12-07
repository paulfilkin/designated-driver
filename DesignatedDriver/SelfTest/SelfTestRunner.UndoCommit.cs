using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>Fix a problem's Undo the last commit: when it is offered, and never for a merge commit (issue 172).</summary>
public static partial class SelfTestRunner
{
    private static void UndoCommitChecks(Action<bool, string> check)
    {
        static UndoState State(bool onMain = false, bool hasUpstream = true, int aheadOfUpstream = 1, int aheadOfMain = 1, bool hasLast = true, bool merging = false, bool lastIsMerge = false)
            => UndoCommit.State(onMain, hasUpstream, aheadOfUpstream, aheadOfMain, hasLast, merging, lastIsMerge);

        check(State() == UndoState.Offered && State(hasUpstream: false, aheadOfUpstream: 0) == UndoState.Offered && State(onMain: true, aheadOfUpstream: 0) == UndoState.Offered,
            "Undo: offered for a commit GitHub doesn't have, on a pushed branch, one never pushed, or main");
        check(State(lastIsMerge: true) == UndoState.MergeCommit && State(hasUpstream: false, aheadOfUpstream: 0, lastIsMerge: true) == UndoState.MergeCommit
            && State(onMain: true, lastIsMerge: true) == UndoState.MergeCommit,
            "Undo: not offered when the last commit is a merge");
        check(State(aheadOfUpstream: 0) == UndoState.Pushed && State(aheadOfUpstream: 0, lastIsMerge: true) == UndoState.Pushed && State(onMain: true, aheadOfMain: 0) == UndoState.Pushed,
            "Undo: a last commit already on GitHub says so, merge or not");
        check(State(hasLast: false) == UndoState.NoCommits && State(hasUpstream: false, aheadOfUpstream: 0, aheadOfMain: 0) == UndoState.NoCommits,
            "Undo: no commit at all, or none beyond main on a branch never pushed, is no commit to undo");
        check(State(merging: true) == UndoState.MergeInProgress && State(merging: true, lastIsMerge: true) == UndoState.MergeInProgress,
            "Undo: a merge in progress comes before the other reasons");

        check(UndoCommit.Note(UndoState.Offered, "Add a file", "main") == string.Format(Strings.Fix_UndoLast, "Add a file")
            && UndoCommit.Note(UndoState.Pushed, "Add a file", "main") == string.Format(Strings.Fix_UndoPushed, "Add a file")
            && UndoCommit.Note(UndoState.NoCommits, "", "trunk") == string.Format(Strings.Fix_UndoNoCommits, "trunk")
            && UndoCommit.Note(UndoState.MergeInProgress, "Add a file", "main") == Strings.Fix_UndoMerging,
            "Undo: the note for each state it already had is unchanged");
        var merge = UndoCommit.Note(UndoState.MergeCommit, "Merge remote-tracking branch 'origin/main' into fix/7-login", "main");
        check(merge == string.Format(Strings.Fix_UndoMergeCommit, "Merge remote-tracking branch 'origin/main' into fix/7-login")
            && merge.Contains("Merge remote-tracking branch 'origin/main' into fix/7-login", StringComparison.Ordinal) && merge != string.Format(Strings.Fix_UndoLast, "x"),
            "Undo: the note for a merge commit names it and says why it isn't undone");

        var recorder = new RecordingRunner { Respond = (exe, args) => RecordingRunner.Ok(exe, args, "93e8c19f0a\n") };
        bool isMerge = new GitService(recorder, () => Path.GetTempPath()).LastCommitIsMergeAsync(CancellationToken.None).GetAwaiter().GetResult();
        check(isMerge && recorder.Calls.Count == 1 && recorder.Calls[0].Executable == "git" && recorder.Calls[0].Arguments.SequenceEqual(["rev-parse", "--quiet", "--verify", "HEAD^2"]),
            "Undo: a merge commit is told by its second parent, git rev-parse --quiet --verify HEAD^2");

        var plain = new RecordingRunner { Respond = (exe, args) => RecordingRunner.Fail(exe, args, "") };
        check(!new GitService(plain, () => Path.GetTempPath()).LastCommitIsMergeAsync(CancellationToken.None).GetAwaiter().GetResult(),
            "Undo: a commit with one parent isn't a merge");
    }
}
