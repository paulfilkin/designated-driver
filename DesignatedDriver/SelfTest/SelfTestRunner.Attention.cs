using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The navigation's badges (issue 114): what each count includes, how a count is shown and read out, and the count
/// pass reading each count on its own.
/// </summary>
public static partial class SelfTestRunner
{
    private static void AttentionChecks(Action<bool, string> check)
    {
        static GhPullRequest Pr(int n, string author, string decision = "", bool draft = false)
            => new() { Number = n, Author = new GhUser { Login = author }, ReviewDecision = decision, IsDraft = draft };
        var open = new[]
        {
            Pr(1, "alice", "REVIEW_REQUIRED"),
            Pr(2, "bob"),                                // no review rules: still waits on a reviewer
            Pr(3, "Paulfilkin", "REVIEW_REQUIRED"),      // the user's own, in another case
            Pr(4, "alice", "APPROVED"),
            Pr(5, "alice", "CHANGES_REQUESTED"),
            Pr(6, "alice", "REVIEW_REQUIRED", draft: true),
        };
        check(Attention.Review(open, "paulfilkin", Role.Write) == 2 && Attention.Review(open, "paulfilkin", Role.Maintain) == 2 && Attention.Review(open, "", Role.Write) == 3,
            "Badges: Review counts others' open pull requests waiting on a reviewer, not drafts, approved or changes requested");
        check(Attention.Review(open, "paulfilkin", Role.Admin) == 3 && Attention.Review(open, "paulfilkin", Role.Unknown) == 3,
            "Badges: Review counts your own open pull requests too when you're an admin or the role wasn't read (issue 130)");

        var pushed = GitStatus.Parse("# branch.head feature/9-x\n# branch.upstream origin/feature/9-x\n# branch.ab +2 -1\n1 .M N... 100644 100644 100644 a b src/a.cs\n? new.txt\n");
        var unpushed = GitStatus.Parse("# branch.head feature/9-x\n? new.txt\n");
        check(Attention.SaveAndShare(pushed, 99) == 4 && Attention.SaveAndShare(unpushed, 3) == 4 && Attention.SaveAndShare(GitStatus.Parse("# branch.head main\n# branch.upstream origin/main\n# branch.ab +0 -0\n"), 0) == 0,
            "Badges: Save and share counts uncommitted files plus unpushed commits, those ahead of main on a branch not pushed yet");

        var rows = new List<BranchUpdateRow> { new("feature/7-y", 7, 3, BranchUpdateBlock.None, false), new("feature/8-z", 8, null, BranchUpdateBlock.NotInClone, false) };
        var merged = new HashSet<string>(["feature/1-old", "feature/2-old", "feature/9-x", "main"], StringComparer.Ordinal);
        check(Attention.TidyUp(["main", "feature/1-old", "feature/2-old", "feature/9-x", "feature/7-y"], merged, "feature/9-x", "main", rows) == 4,
            "Badges: Tidy up counts merged branches it would delete, not the current or default one, plus branches behind main");

        check(Attention.BadgeText(0) == "" && Attention.BadgeText(-1) == "" && Attention.BadgeText(7) == "7" && Attention.BadgeText(99) == "99" && Attention.BadgeText(100) == "99+",
            "Badges: nothing at nought, the count up to 99, then 99+");
        check(Attention.NavName("Triage", 0) == "Triage" && Attention.NavName("Triage", 1) == "Triage, 1 needs attention" && Attention.NavName("Review", 3) == "Review, 3 need attention",
            "Badges: the item's accessible name carries the count, and is its title alone at nought");
        check(Attention.Screens.SequenceEqual([Screen.Triage, Screen.SaveAndShare, Screen.Review, Screen.TidyUp]), "Badges: Triage, Save and share, Review and Tidy up carry one");

        // On demand (issue 126): coming back after a while reads the counts again, and a rise is announced.
        check(!Attention.RecountsOnReturn(TimeSpan.Zero) && !Attention.RecountsOnReturn(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1))
            && Attention.RecountsOnReturn(TimeSpan.FromMinutes(5)) && Attention.RecountsOnReturn(TimeSpan.FromHours(3)),
            "Badges on demand: coming back after five minutes or more reads the counts again, and sooner doesn't");
        var shownBefore = new Dictionary<Screen, int> { [Screen.Triage] = 2, [Screen.SaveAndShare] = 3, [Screen.TidyUp] = 1 };
        var readNow = new Dictionary<Screen, int> { [Screen.Triage] = 4, [Screen.SaveAndShare] = 3, [Screen.Review] = 2, [Screen.TidyUp] = 0 };
        check(Attention.Risen(shownBefore, readNow).SequenceEqual([Screen.Triage]),
            "Badges on demand: only a count that went up is announced, not the same, a lower one, or one with none before");
        check(Attention.Risen(new Dictionary<Screen, int>(), readNow).Count == 0 && Attention.Risen(shownBefore, new Dictionary<Screen, int>()).Count == 0,
            "Badges on demand: the first pass after Load announces nothing, and nor does a pass that read nothing");
        var bothUp = new Dictionary<Screen, int> { [Screen.Triage] = 3, [Screen.TidyUp] = 2, [Screen.SaveAndShare] = 5 };
        check(Attention.Risen(shownBefore, bothUp).SequenceEqual([Screen.Triage, Screen.SaveAndShare, Screen.TidyUp]),
            "Badges on demand: several rises are announced in the navigation's order");

        // The count pass, with the pull request list failing: the other three are still read.
        var repo = SampleRepository("example-org", "example-app");
        repo.OpenQuestionsLabel = "needs decision";
        var settings = new Settings { Current = repo.OwnerAndName, Repositories = [repo] };
        CommandResult? Respond(string exe, IReadOnlyList<string> a)
        {
            if (exe == "gh" && a.Contains("mentions:@me")) return RecordingRunner.Ok(exe, a, "[{\"number\":2}]");
            if (exe == "gh" && a is ["issue", "list", ..]) return RecordingRunner.Ok(exe, a, "[{\"number\":1,\"labels\":[{\"name\":\"needs decision\"}]},{\"number\":2},{\"number\":3}]");
            // The merged pull request's head is the local branch's tip, so Tidy up counts it as one to delete (issue 167).
            if (exe == "gh" && a.Contains("merged")) return RecordingRunner.Ok(exe, a, "[{\"number\":1,\"headRefName\":\"feature/1-old\",\"headRefOid\":\"1111111111111111111111111111111111111111\"}]");
            if (exe == "git" && a is ["for-each-ref", ..]) return RecordingRunner.Ok(exe, a, "main\t3333333333333333333333333333333333333333\nfeature/1-old\t1111111111111111111111111111111111111111\nfeature/9-x\t2222222222222222222222222222222222222222\n");
            if (exe == "gh" && a.Contains("--author")) return RecordingRunner.Ok(exe, a, "[]");
            if (exe == "gh" && a is ["pr", "list", ..]) return RecordingRunner.Fail(exe, a, "HTTP 502");
            if (exe == "git" && a is ["status", ..]) return RecordingRunner.Ok(exe, a, "# branch.head feature/9-x\n# branch.upstream origin/feature/9-x\n# branch.ab +1 -0\n? new.txt\n");
            if (exe == "git" && a is ["branch", ..]) return RecordingRunner.Ok(exe, a, "main\nfeature/1-old\nfeature/9-x\n");
            return null;
        }
        var runner = new RecordingRunner { Respond = Respond };
        var counts = new AttentionCounter(new Workspace(settings, runner)).CountAsync(withReview: true, CancellationToken.None).GetAwaiter().GetResult();
        check(counts.GetValueOrDefault(Screen.Triage) == 2 && counts.GetValueOrDefault(Screen.SaveAndShare) == 2 && counts.GetValueOrDefault(Screen.TidyUp) == 1 && !counts.ContainsKey(Screen.Review),
            "Badges: the count pass reads each count on its own, and one that fails leaves only its own badge empty");
        var noReview = new RecordingRunner { Respond = Respond };
        new AttentionCounter(new Workspace(settings, noReview)).CountAsync(withReview: false, CancellationToken.None).GetAwaiter().GetResult();
        check(!noReview.Calls.Any(c => c.Executable == "gh" && c.Is("pr", "list", "--state", "open")),
            "Badges: Review's count isn't read for a user who doesn't see Review");

        var ahead = new RecordingRunner { Respond = (exe, a) => a is ["rev-list", ..] ? RecordingRunner.Ok(exe, a, "3\t5\n") : null };
        var git = new Workspace(settings, ahead).Git;
        check(AttentionCounter.AheadWithoutUpstreamAsync(git, unpushed, "main", CancellationToken.None).GetAwaiter().GetResult() == 3
            && AttentionCounter.AheadWithoutUpstreamAsync(git, pushed, "main", CancellationToken.None).GetAwaiter().GetResult() == 0
            && ahead.Calls.Count == 1 && ahead.Calls[0].Is("rev-list", "--left-right", "--count", "HEAD...origin/main"),
            "Badges: a branch not pushed yet counts its commits ahead of origin's main; one with an upstream reads nothing more");

        // One count read again after an action on another screen (issue 174).
        check(Attention.RecountsAfter(CountedAction.Merged) == Screen.TidyUp && Attention.RecountsAfter(CountedAction.PullRequestOpened) == Screen.Review
            && Attention.RecountsAfter(CountedAction.Moved) == Screen.SaveAndShare && Attention.RecountsAfter(CountedAction.Discarded) == Screen.SaveAndShare
            && Attention.RecountsAfter(CountedAction.Undone) == Screen.SaveAndShare,
            "Recount: a merge reads Tidy up's count again, a new pull request Review's, and a move, a throw-away or an undo Save and share's");
        check(Enum.GetValues<CountedAction>().All(a => Attention.Screens.Contains(Attention.RecountsAfter(a)) && Attention.RecountsAfter(a) != Screen.Triage),
            "Recount: every action's count is on a badge, and none is Triage's, the one that reads the board");

        static bool ReadsBoardOrIssues(RecordingRunner r) => r.Calls.Any(c => c.Executable == "gh" && (c.Is("project") || c.Is("issue") || c.Is("api")));
        static int? One(Settings s, RecordingRunner r, Screen screen) => new AttentionCounter(new Workspace(s, r)).CountOneAsync(screen, CancellationToken.None).GetAwaiter().GetResult();
        var tidy = new RecordingRunner { Respond = Respond };
        check(One(settings, tidy, Screen.TidyUp) == 1 && !ReadsBoardOrIssues(tidy) && tidy.Calls.Any(c => c.Executable == "gh" && c.Is("pr", "list", "--state", "merged"))
            && !tidy.Calls.Any(c => c.Executable == "gh" && c.Is("pr", "list", "--state", "open")),
            "Recount: Tidy up's count alone is read with its own commands, and neither the board nor the issues");
        var save = new RecordingRunner { Respond = Respond };
        check(One(settings, save, Screen.SaveAndShare) == 2 && save.Calls.Count > 0 && save.Calls.All(c => c.Executable == "git"),
            "Recount: Save and share's count alone is read from Git, with no call to GitHub");
        var review = new RecordingRunner { Respond = (exe, a) => exe == "gh" && a is ["pr", "list", ..] ? RecordingRunner.Ok(exe, a, "[{\"number\":5,\"author\":{\"login\":\"someone\"},\"reviewDecision\":\"REVIEW_REQUIRED\"}]") : null };
        check(One(settings, review, Screen.Review) == 1 && review.Calls.Count == 1 && review.Calls[0].Executable == "gh" && review.Calls[0].Is("pr", "list", "--state", "open"),
            "Recount: Review's count alone is one read of the open pull requests");
        var failing = new RecordingRunner { Respond = Respond };
        var none = new RecordingRunner();
        check(One(settings, failing, Screen.Review) is null && One(settings, none, Screen.Status) is null && none.Calls.Count == 0,
            "Recount: a count that can't be read, or a screen with no badge, gives nothing, and the badge is left as it was");
    }
}
