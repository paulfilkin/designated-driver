using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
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
        bool merging = false;
        recorder.Respond = (exe, a) =>
        {
            if (a.Count > 1 && a[0] == "switch") { on = a[1]; return null; }
            if (a.Count > 1 && a[0] == "merge" && a[1] == "origin/main" && on == "feature/b") { merging = true; return RecordingRunner.Fail(exe, a, "CONFLICT (content): Merge conflict in app.cs"); }
            if (a.Count > 1 && a[0] == "merge" && a[1] == "--abort") { merging = false; return null; }
            if (a.Count > 0 && a[0] == "rev-parse" && a.Contains("MERGE_HEAD")) return merging ? null : RecordingRunner.Fail(exe, a, "");
            if (a.Count > 0 && a[0] == "push" && on == "feature/c") return RecordingRunner.Fail(exe, a, "rejected: non-fast-forward");
            return null;
        };
        var git = new GitService(recorder, () => Path.GetTempPath());
        var results = new BranchUpdater(git).UpdateAsync(["feature/a", "feature/b", "feature/c"], "main", CancellationToken.None).GetAwaiter().GetResult();
        var commands = recorder.Calls.Select(c => string.Join(" ", c.Arguments)).ToList();
        check(results.Select(r => r.Outcome).SequenceEqual([BranchUpdateOutcome.Updated, BranchUpdateOutcome.Conflict, BranchUpdateOutcome.Failed])
            && results[2].Message.Contains("non-fast-forward", StringComparison.Ordinal),
            "Update branches: each branch is reported as updated, in conflict or failed, and the others carry on");
        // Each branch starts with the checkout read again (issue 210), then is counted against its own copy on GitHub
        // (issue 165); these three are level with theirs.
        static string Count(string branch) => $"rev-list --left-right --count refs/heads/{branch}...refs/remotes/origin/{branch}";
        const string Status = "status --porcelain=v2 --branch";
        const string Merging = "rev-parse --quiet --verify MERGE_HEAD";
        check(commands.SequenceEqual([
                Status, Merging, Count("feature/a"), "switch feature/a", "merge origin/main", "push -u origin feature/a",
                Status, Merging, Count("feature/b"), "switch feature/b", "merge origin/main", Merging, Status, Status, "merge --abort",
                Status, Merging, Count("feature/c"), "switch feature/c", "merge origin/main", "push -u origin feature/c",
                "switch main"])
            && !commands.Any(c => c.Contains("rebase", StringComparison.Ordinal) || c.Contains("--force", StringComparison.Ordinal)),
            "Update branches: count, switch, merge origin/main and push for each; a conflict is described, then undone with merge --abort; it ends on main and never rebases or force-pushes");

        // Another tool working in the checkout (issue 210): a merge under way stops the run before the branch, and
        // nothing is switched, not even back to main.
        // The recorder answers every command as succeeded, so MERGE_HEAD is found.
        var busyRecorder = new RecordingRunner();
        var busy = new BranchUpdater(new GitService(busyRecorder, () => Path.GetTempPath())).UpdateAsync(["feature/a", "feature/b"], "main", CancellationToken.None).GetAwaiter().GetResult();
        check(busy is [{ Branch: "feature/a", Outcome: BranchUpdateOutcome.Busy }]
            && busyRecorder.Calls.Select(c => string.Join(" ", c.Arguments)).SequenceEqual([Status, Merging])
            && BranchUpdater.Describe(busy[0], "main") == string.Format(Strings.Tidy_UpdateBusy, "feature/a"),
            "Update branches: a merge under way in the checkout stops the update before the first branch, and nothing is switched");
        var dirty = new RecordingRunner { Respond = (exe, a) => a is ["status", ..] ? RecordingRunner.Ok(exe, a, "# branch.head feature/x\n1 .M N... 100644 100644 100644 abc abc app.cs\n") : RecordingRunner.Fail(exe, a, "") };
        var dirtyResults = new BranchUpdater(new GitService(dirty, () => Path.GetTempPath())).UpdateAsync(["feature/a"], "main", CancellationToken.None).GetAwaiter().GetResult();
        check(dirtyResults is [{ Outcome: BranchUpdateOutcome.Busy }] && !dirty.Calls.Any(c => c.Arguments.Count > 0 && c.Arguments[0] == "switch"),
            "Update branches: uncommitted changes in the checkout stop the update too, with nothing switched");

        // The words after a conflict (issue 210): the branch and its pull request, each file with what each side did,
        // then the two ways to resolve it.
        var conflict = new BranchUpdateResult("feature/b", BranchUpdateOutcome.Conflict, Conflicts: [new ConflictFile("doc.md", "main changed these lines; your branch removed these lines.")]);
        var said = BranchUpdater.Describe(conflict, "main", 12).Split('\n');
        check(said.Length == 3 && said[0] == string.Format(Strings.Tidy_UpdateConflictPr, "feature/b", "main", 12) && said[0].Contains("#12", StringComparison.Ordinal)
            && said[1] == string.Format(Strings.Tidy_UpdateConflictFile, "doc.md", "main changed these lines; your branch removed these lines.")
            && said[2] == string.Format(Strings.Tidy_UpdateConflictNext, "main")
            && BranchUpdater.Describe(conflict with { Conflicts = null }, "main").Split('\n') is [var first, var next] && first == string.Format(Strings.Tidy_UpdateConflict, "feature/b", "main") && next == said[2],
            "Update branches: a conflict names the branch, its pull request where known and each file with what each side did, then how to resolve it");
    }
}
