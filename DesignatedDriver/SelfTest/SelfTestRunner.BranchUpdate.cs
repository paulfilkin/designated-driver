using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Tidy up's "Update your other branches" (issue 98): which of the user's pull requests are listed and which can be
/// ticked, the branches checked out in other worktrees, and the commands that merge main in, push, undo a conflict
/// and end on main.
/// </summary>
public static partial class SelfTestRunner
{
    private static void BranchUpdateChecks(Action<bool, string> check)
    {
        static GhPullRequest Pr(int n, string branch, string state = "BEHIND", string decision = "REVIEW_REQUIRED")
            => new() { Number = n, HeadRefName = branch, MergeStateStatus = state, ReviewDecision = decision, Author = new GhUser { Login = "paul" } };

        var mine = new[]
        {
            Pr(5, "feature/5-a"), Pr(7, "feature/7-b", "CLEAN"), Pr(6, "fix/6-c"), Pr(8, "feature/8-d"),
            Pr(9, "feature/9-e", "CLEAN"), Pr(4, "feature/4-f", decision: "APPROVED"), Pr(3, "main"),
        };
        var local = new HashSet<string>(["feature/5-a", "feature/7-b", "feature/8-d", "feature/4-f"], StringComparer.Ordinal);
        var elsewhere = new HashSet<string>(["feature/8-d"], StringComparer.Ordinal);
        var behind = new Dictionary<string, int> { ["feature/5-a"] = 3, ["feature/7-b"] = 0, ["feature/8-d"] = 2, ["feature/4-f"] = 1 };
        var dismisses = new UpdateCost(Known: true, LastPushApproval: false, DismissesApprovals: true);
        var rows = BranchUpdate.Rows(mine, local, elsewhere, behind, "main", dismisses);
        check(rows.Select(r => r.PullRequest).SequenceEqual([4, 5, 6, 8]),
            "Update branches: your pull requests behind main are listed in number order; up-to-date ones and one from main itself are not");
        check(rows.Single(r => r.PullRequest == 5) is { Behind: 3, Tickable: true } && rows.Single(r => r.PullRequest == 6) is { Behind: null, Block: BranchUpdateBlock.NotInClone, Tickable: false }
            && rows.Single(r => r.PullRequest == 8) is { Behind: 2, Block: BranchUpdateBlock.InOtherWorktree, Tickable: false },
            "Update branches: a branch not in this clone, or checked out in another worktree, is listed but can't be ticked, with the reason");
        check(rows.Single(r => r.PullRequest == 4).MayDismissApproval && !rows.Single(r => r.PullRequest == 5).MayDismissApproval
            && !BranchUpdate.Rows(mine, local, elsewhere, behind, "main", new UpdateCost(true, false, false)).Single(r => r.PullRequest == 4).MayDismissApproval
            && BranchUpdate.Rows(mine, local, elsewhere, behind, "main", new UpdateCost(false, false, false)).Single(r => r.PullRequest == 4).MayDismissApproval,
            "Update branches: an approved pull request is flagged where the rules dismiss approvals or can't be read, and not where they don't");

        const string porcelain = "worktree C:/work/app\nHEAD 1111111\nbranch refs/heads/main\n\nworktree C:/work/app/.claude/worktrees/x\nHEAD 2222222\nbranch refs/heads/feature/8-d\n\nworktree C:/work/other\nHEAD 3333333\ndetached\n";
        check(BranchUpdate.OtherWorktreeBranches(porcelain, @"C:\Work\App\").SetEquals(["feature/8-d"]) && BranchUpdate.OtherWorktreeBranches("", @"C:\work\app").Count == 0,
            "Update branches: the branches checked out in other worktrees are read from git worktree list, leaving out this folder's and detached ones");

        // The updater: one clean branch, one that conflicts, one whose push is refused; it ends on main.
        var recorder = new RecordingRunner();
        string on = "main";
        recorder.Respond = (exe, a) =>
        {
            if (a.Count > 1 && a[0] == "switch") { on = a[1]; return null; }
            if (a.Count > 1 && a[0] == "merge" && a[1] == "origin/main" && on == "feature/b") return RecordingRunner.Fail(exe, a, "CONFLICT (content): Merge conflict in app.cs");
            if (a.Count > 0 && a[0] == "rev-parse" && a.Contains("MERGE_HEAD")) return on == "feature/b" ? null : RecordingRunner.Fail(exe, a, "");
            if (a.Count > 0 && a[0] == "push" && on == "feature/c") return RecordingRunner.Fail(exe, a, "rejected: non-fast-forward");
            return null;
        };
        var git = new GitService(recorder, () => Path.GetTempPath());
        var results = new BranchUpdater(git).UpdateAsync(["feature/a", "feature/b", "feature/c"], "main", CancellationToken.None).GetAwaiter().GetResult();
        var commands = recorder.Calls.Select(c => string.Join(" ", c.Arguments)).ToList();
        check(results.Select(r => r.Outcome).SequenceEqual([BranchUpdateOutcome.Updated, BranchUpdateOutcome.Conflict, BranchUpdateOutcome.Failed])
            && results[2].Message.Contains("non-fast-forward", StringComparison.Ordinal),
            "Update branches: each branch is reported as updated, in conflict or failed, and the others carry on");
        // Each branch is counted against its own copy on GitHub first (issue 165); these three are level with theirs.
        static string Count(string branch) => $"rev-list --left-right --count refs/heads/{branch}...refs/remotes/origin/{branch}";
        check(commands.SequenceEqual([
                Count("feature/a"), "switch feature/a", "merge origin/main", "push -u origin feature/a",
                Count("feature/b"), "switch feature/b", "merge origin/main", "rev-parse --quiet --verify MERGE_HEAD", "status --porcelain=v2 --branch", "merge --abort",
                Count("feature/c"), "switch feature/c", "merge origin/main", "push -u origin feature/c",
                "switch main"])
            && !commands.Any(c => c.Contains("rebase", StringComparison.Ordinal) || c.Contains("--force", StringComparison.Ordinal)),
            "Update branches: count, switch, merge origin/main and push for each; a conflict is undone with merge --abort; it ends on main and never rebases or force-pushes");
    }
}
