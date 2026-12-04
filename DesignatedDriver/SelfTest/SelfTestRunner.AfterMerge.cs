using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.SelfTest;

/// <summary>Review after a merge (issue 133): which of the user's pull requests it names, in what order, and why one can't be updated here.</summary>
public static partial class SelfTestRunner
{
    private static void AfterMergeChecks(Action<bool, string> check)
    {
        static GhPullRequest Pr(int n, string author, string branch) => new() { Number = n, Author = new GhUser { Login = author }, HeadRefName = branch };
        var open = new[]
        {
            Pr(12, "paulfilkin", "feature/12-no-shared"),
            Pr(14, "Paulfilkin", "feature/14-shares"),          // the user's own, in another case
            Pr(11, "paulfilkin", "feature/11-shares"),
            Pr(13, "alice", "feature/13-alice-shares"),         // someone else's: never named
            Pr(15, "paulfilkin", "feature/15-elsewhere"),
            Pr(16, "paulfilkin", "feature/16-not-here"),
            Pr(17, "paulfilkin", "main"),                       // from the default branch: nothing to update
        };
        var filesOf = new Dictionary<int, List<string>>
        {
            [11] = ["Docs/TDD.md", "src/B.cs"],
            [12] = ["src/C.cs"],
            [13] = ["Docs/TDD.md"],
            [14] = ["src/A.cs", "Docs/TDD.md", "src/A.cs"],
            [15] = [],
        };
        var local = new HashSet<string>(["feature/11-shares", "feature/12-no-shared", "feature/14-shares", "feature/15-elsewhere", "main"], StringComparer.Ordinal);
        var elsewhere = new HashSet<string>(["feature/15-elsewhere"], StringComparer.Ordinal);
        var rows = AfterMerge.Named(10, ["src/A.cs", "Docs/TDD.md"], open, filesOf, "paulfilkin", local, elsewhere, "main");

        check(rows.Select(r => r.PullRequest).SequenceEqual([11, 14, 12, 15, 16]),
            "After a merge: all your other open pull requests are named, those sharing files with the merged one first, each group in number order");
        check(!rows.Any(r => r.PullRequest is 13 or 10 or 17),
            "After a merge: someone else's pull request, the merged one and one from the default branch aren't named");
        check(rows[0].Shared.SequenceEqual(["Docs/TDD.md"]) && rows[1].Shared.SequenceEqual(["Docs/TDD.md", "src/A.cs"]) && !rows[2].SharesFiles && !rows[4].SharesFiles,
            "After a merge: each names the files it shares with the merged one, sorted and once each; a pull request whose files weren't read shares none");
        check(rows.Single(r => r.PullRequest == 15).Block == BranchUpdateBlock.InOtherWorktree && rows.Single(r => r.PullRequest == 16).Block == BranchUpdateBlock.NotInClone
            && rows.Where(r => r.PullRequest is 11 or 12 or 14).All(r => r.Block == BranchUpdateBlock.None),
            "After a merge: a branch not in this clone or checked out in another worktree carries the reason it can't be updated here");
        check(AfterMerge.Named(10, ["src/A.cs"], [Pr(13, "alice", "feature/13-x")], filesOf, "paulfilkin", local, elsewhere, "main").Count == 0
            && AfterMerge.Named(10, ["src/A.cs"], open, filesOf, "", local, elsewhere, "main").Count == 0,
            "After a merge: nothing is named when you have no other open pull request, or when who you are isn't known");
        check(AfterMerge.StillOpen(rows, open.Where(p => p.Number != 14)).Select(r => r.PullRequest).SequenceEqual([11, 12, 15, 16]),
            "After a merge: a Refresh drops pull requests that are no longer open and keeps the order");
    }
}
