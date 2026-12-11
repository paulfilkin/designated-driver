using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Review's Update the branch from main on someone else's pull request (issue 96): Ask the author is offered there,
/// the update asks first and says what it costs under the default branch's rules, and the user's own pull
/// requests update as before.
/// </summary>
public static partial class SelfTestRunner
{
    /// <summary>gh api repos/example-org/example-app/rules/branches/main, cut to the two rules the tool reads.</summary>
    private static string BranchRules(bool lastPush, bool dismiss) => $$$"""
        [
          {"type":"pull_request","ruleset_source_type":"Repository","ruleset_source":"example-org/example-app","ruleset_id":7,
           "parameters":{"allowed_merge_methods":["squash"],"dismiss_stale_reviews_on_push":{{{(dismiss ? "true" : "false")}}},"require_code_owner_review":true,
                         "require_last_push_approval":{{{(lastPush ? "true" : "false")}}},"required_approving_review_count":1,"required_review_thread_resolution":true}},
          {"type":"required_status_checks","ruleset_id":7,
           "parameters":{"strict_required_status_checks_policy":false,"required_status_checks":[{"context":"Build and test"}]}}
        ]
        """;

    private static void UpdateBranchChecks(Action<bool, string> check)
    {
        static GhPullRequest Pr(string state, string? author) => new()
        {
            Number = 41, Title = "Test", HeadRefName = "feature/41-test", ReviewDecision = "APPROVED", MergeStateStatus = state,
            Author = author is null ? null : new GhUser { Login = author },
        };

        check(ReviewRules.OffersAskAuthor(Pr("BEHIND", "contributor"), "paul") && !ReviewRules.OffersAskAuthor(Pr("BEHIND", "paul"), "Paul")
            && !ReviewRules.OffersAskAuthor(Pr("CLEAN", "contributor"), "paul") && !ReviewRules.OffersAskAuthor(Pr("BEHIND", null), "paul"),
            "Update branch: Ask the author is offered on someone else's pull request behind main, not on your own, one that is up to date, or one with no author");
        check(ReviewRules.ConfirmsUpdateBranch(Pr("BEHIND", "contributor"), "paul") && !ReviewRules.ConfirmsUpdateBranch(Pr("BEHIND", "paul"), "paul")
            && ReviewRules.OffersUpdateBranch(Pr("BEHIND", "contributor")) && ReviewRules.OffersUpdateBranch(Pr("BEHIND", "paul")),
            "Update branch: offered on any pull request behind main, and confirmed first only on someone else's");

        var both = GhJson.ParseRestList<GhBranchRule>(BranchRules(lastPush: true, dismiss: true));
        var dismissOnly = GhJson.ParseRestList<GhBranchRule>(BranchRules(lastPush: false, dismiss: true));
        var neither = GhJson.ParseRestList<GhBranchRule>(BranchRules(lastPush: false, dismiss: false));
        var checksOnly = neither.Where(r => r.Type != "pull_request").ToList();
        check(both.First(r => r.Type == "pull_request").Parameters is { RequireLastPushApproval: true, DismissStaleReviewsOnPush: true }
            && both.SelectMany(r => r.RequiredChecks).SequenceEqual(["Build and test"]),
            "Update branch: a pull_request rule's last-push approval and stale-review dismissal are read, and the required checks still are");
        check(ReviewRules.CostOfUpdate(both) == new UpdateCost(true, true, true) && ReviewRules.CostOfUpdate(dismissOnly) == new UpdateCost(true, false, true)
            && ReviewRules.CostOfUpdate(neither) == new UpdateCost(true, false, false),
            "Update branch: the cost follows the rules: last-push approval, stale-review dismissal, or neither");
        check(!ReviewRules.CostOfUpdate(checksOnly).Known && !ReviewRules.CostOfUpdate(null).Known && !ReviewRules.CostOfUpdate([]).Known,
            "Update branch: with no pull_request rule, or rules that couldn't be read, the cost isn't known");

        var lastPushText = ReviewConfirm.CostText(new UpdateCost(true, true, true), "main");
        check(lastPushText.Contains(Strings.Review_UpdateCostLastPush, StringComparison.Ordinal) && lastPushText.Contains(Strings.Review_UpdateCostDismiss, StringComparison.Ordinal)
            && ReviewConfirm.CostText(new UpdateCost(true, false, true), "main") == Strings.Review_UpdateCostDismiss
            && ReviewConfirm.CostText(new UpdateCost(true, false, false), "main") == Strings.Review_UpdateCostNone
            && ReviewConfirm.CostText(new UpdateCost(false, false, false), "trunk") == string.Format(Strings.Review_UpdateCostUnknown, "trunk"),
            "Update branch: the confirmation says each cost that applies, that there is none, or that it isn't known");

        check(ReviewRules.AskAuthorComment("contributor", "main") == "@contributor, this branch is behind main. Please merge main into it so it can be reviewed and merged.\n",
            "Ask the author: the comment names the author and the branch to merge in");

        // A pull request in conflict (issue 210): someone else's points to its author, the user's own to where it is resolved.
        var dirty = Pr("DIRTY", "contributor");
        check(ReviewRules.OffersAskAuthor(dirty, "paul") && !ReviewRules.OffersAskAuthor(Pr("DIRTY", "paul"), "paul") && !ReviewRules.OffersUpdateBranch(dirty)
            && ReviewRules.AskAuthorComment("contributor", "main", conflicts: true) == "@contributor, this branch conflicts with main. Please merge main into it and resolve the conflicts so it can be reviewed and merged.\n",
            "Conflicts: someone else's pull request in conflict offers Ask the author, whose comment says it conflicts, and no update; your own doesn't");
        check(ReviewRules.ConflictRouteFor(Pr("DIRTY", "paul"), "paul", hasFolder: true, "feature/41-test") == ConflictRoute.FixProblem
            && ReviewRules.ConflictRouteFor(Pr("DIRTY", "paul"), "paul", hasFolder: true, "main") == ConflictRoute.TidyUp
            && ReviewRules.ConflictRouteFor(Pr("DIRTY", "paul"), "paul", hasFolder: false, "") == ConflictRoute.None
            && ReviewRules.ConflictRouteFor(dirty, "paul", hasFolder: true, "feature/41-test") == ConflictRoute.None
            && ReviewRules.ConflictRouteFor(Pr("BEHIND", "paul"), "paul", hasFolder: true, "feature/41-test") == ConflictRoute.None,
            "Conflicts: your own pull request in conflict links to Fix a problem when its branch is checked out, to Tidy up otherwise, and nowhere without a folder, for someone else's or when it doesn't conflict");
        check(string.Format(Strings.Review_Why_ConflictsOwn, "main").Contains(Strings.Fix_ConflictCard, StringComparison.Ordinal) && string.Format(Strings.Review_Why_ConflictsOwn, "main").Contains("Auto-fix", StringComparison.Ordinal)
            && string.Format(Strings.Review_Why_ConflictsOthers, "main").Contains(Strings.Review_AskAuthor, StringComparison.Ordinal) && string.Format(Strings.Review_Why_ConflictsOthers, "trunk").Contains("trunk", StringComparison.Ordinal),
            "Conflicts: the why line names the Conflict card and Auto-fix on your own, and Ask the author on someone else's");

        var recorder = new RecordingRunner();
        var gh = GitHubFor(recorder, SampleRepository("example-org", "example-app"));
        gh.CommentOnPullRequestAsync(41, ReviewRules.AskAuthorComment("contributor", "main"), CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 1 && recorder.Calls[0].Executable == "gh" && recorder.Calls[0].Is("pr", "comment", "41", "--body-file")
            && recorder.Calls[0].Arguments.SkipWhile(a => a != "-R").Skip(1).FirstOrDefault() == "example-org/example-app",
            "Ask the author: the comment goes through gh pr comment with a body file, in the repository named");
    }
}
