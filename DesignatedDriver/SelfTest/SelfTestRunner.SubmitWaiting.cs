using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>What Submit says an open pull request is waiting for (issue 171).</summary>
public static partial class SelfTestRunner
{
    private static void SubmitWaitingChecks(Action<bool, string> check)
    {
        static List<SubmitWait> For(string decision = "REVIEW_REQUIRED", string state = "BLOCKED", int commits = 0, int files = 0)
            => SubmitWaiting.For(decision, state, commits, files);

        check(For().SequenceEqual([SubmitWait.Review]) && For(decision: "", state: "").SequenceEqual([SubmitWait.Review]) && For(state: "UNKNOWN").SequenceEqual([SubmitWait.Review]),
            "Submit waiting: with nothing for the author to do, and no approval, the pull request waits for review");
        check(For(decision: "APPROVED", state: "CLEAN").SequenceEqual([SubmitWait.Approved]),
            "Submit waiting: an approved pull request with nothing else to say waits to be merged");
        check(For(decision: "CHANGES_REQUESTED").SequenceEqual([SubmitWait.ChangesRequested]) && For(decision: "changes_requested").SequenceEqual([SubmitWait.ChangesRequested]),
            "Submit waiting: changes requested is said, whatever the case GitHub reports it in");
        check(For(state: "DIRTY").SequenceEqual([SubmitWait.Conflict]) && For(state: "BEHIND").SequenceEqual([SubmitWait.Behind]),
            "Submit waiting: a conflict and a branch behind main are each said");
        check(For(commits: 2).SequenceEqual([SubmitWait.NotPushed]) && For(files: 3).SequenceEqual([SubmitWait.NotPushed]) && For(commits: 1, files: 1).SequenceEqual([SubmitWait.NotPushed]),
            "Submit waiting: commits that aren't pushed and files that aren't committed share one line");
        check(For(decision: "CHANGES_REQUESTED", state: "DIRTY", commits: 1).SequenceEqual([SubmitWait.ChangesRequested, SubmitWait.Conflict, SubmitWait.NotPushed])
            && For(decision: "APPROVED", state: "BEHIND", files: 1).SequenceEqual([SubmitWait.Behind, SubmitWait.NotPushed]),
            "Submit waiting: every state that applies gets a line, in the order changes requested, main, not pushed");
        check(For(decision: "APPROVED", state: "BEHIND").SequenceEqual([SubmitWait.Behind]) && For(decision: "APPROVED", commits: 1).SequenceEqual([SubmitWait.NotPushed]),
            "Submit waiting: approved is only said when nothing is left for the author to do");

        check(SubmitWaiting.LinkFor(SubmitWait.Conflict) == SubmitWaitLink.FixProblem && SubmitWaiting.LinkFor(SubmitWait.Behind) == SubmitWaitLink.FixProblem
            && SubmitWaiting.LinkFor(SubmitWait.NotPushed) == SubmitWaitLink.SaveAndShare,
            "Submit waiting: a conflict or a branch behind links to Fix a problem, and work not pushed to Save and share");
        check(SubmitWaiting.LinkFor(SubmitWait.ChangesRequested) == SubmitWaitLink.None && SubmitWaiting.LinkFor(SubmitWait.Approved) == SubmitWaitLink.None
            && SubmitWaiting.LinkFor(SubmitWait.Review) == SubmitWaitLink.None,
            "Submit waiting: the other lines have no link");
        check(Enum.GetValues<SubmitWait>().All(w => SubmitWaiting.NeedsAuthor(w) == w is not (SubmitWait.Approved or SubmitWait.Review)),
            "Submit waiting: every state but approved and waiting for review is for the author to act on");

        check(SubmitWaiting.Text(SubmitWait.Conflict, "main", 0, 0) == string.Format(Strings.Submit_WaitConflict, "main")
            && SubmitWaiting.Text(SubmitWait.Behind, "trunk", 0, 0) == string.Format(Strings.Submit_WaitBehind, "trunk")
            && SubmitWaiting.Text(SubmitWait.Behind, "trunk", 0, 0).Contains("trunk", StringComparison.Ordinal),
            "Submit waiting: the conflict and behind lines name the default branch");
        check(SubmitWaiting.Text(SubmitWait.NotPushed, "main", 2, 0) == string.Format(Strings.Submit_WaitCommits, 2)
            && SubmitWaiting.Text(SubmitWait.NotPushed, "main", 0, 3) == string.Format(Strings.Submit_WaitFiles, 3)
            && SubmitWaiting.Text(SubmitWait.NotPushed, "main", 2, 3) == string.Format(Strings.Submit_WaitCommitsAndFiles, 2, 3),
            "Submit waiting: the line counts the commits, the files, or both");
        check(SubmitWaiting.Text(SubmitWait.ChangesRequested, "main", 0, 0) == Strings.Submit_WaitChangesRequested
            && SubmitWaiting.Text(SubmitWait.Approved, "main", 0, 0) == Strings.Submit_WaitApproved
            && SubmitWaiting.Text(SubmitWait.Review, "main", 0, 0) == Strings.Submit_WaitReview
            && !Strings.Submit_ChecksPassed.Contains("review", StringComparison.OrdinalIgnoreCase),
            "Submit waiting: the review lines are their own strings, and the checks' line no longer says what the pull request waits for");
    }
}
