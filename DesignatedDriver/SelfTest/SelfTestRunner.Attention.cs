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

        // The count pass, with the pull request list failing: the other three are still read.
        var repo = SampleRepository("example-org", "example-app");
        repo.OpenQuestionsLabel = "needs decision";
        var settings = new Settings { Current = repo.OwnerAndName, Repositories = [repo] };
        CommandResult? Respond(string exe, IReadOnlyList<string> a)
        {
            if (exe == "gh" && a.Contains("mentions:@me")) return RecordingRunner.Ok(exe, a, "[{\"number\":2}]");
            if (exe == "gh" && a is ["issue", "list", ..]) return RecordingRunner.Ok(exe, a, "[{\"number\":1,\"labels\":[{\"name\":\"needs decision\"}]},{\"number\":2},{\"number\":3}]");
            if (exe == "gh" && a.Contains("merged")) return RecordingRunner.Ok(exe, a, "[{\"headRefName\":\"feature/1-old\"}]");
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
    }
}
