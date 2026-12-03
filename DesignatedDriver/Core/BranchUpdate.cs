using DesignatedDriver.Models;

namespace DesignatedDriver.Core;

/// <summary>Why a branch on Tidy up's update card can't be ticked (issue 98).</summary>
public enum BranchUpdateBlock { None, NotInClone, InOtherWorktree }

/// <summary>
/// One of the user's open pull requests whose branch is behind main: how far behind (null when the branch isn't in
/// this clone, so it can't be counted), whether it can be updated here and why not, and whether the push may dismiss
/// an approval it already has.
/// </summary>
public sealed record BranchUpdateRow(string Branch, int PullRequest, int? Behind, BranchUpdateBlock Block, bool MayDismissApproval)
{
    public bool Tickable => Block == BranchUpdateBlock.None;
}

/// <summary>
/// Tidy up's "Update your other branches" card (issue 98): the user's own open pull requests whose branch is behind
/// main, in number order. A branch in this clone is listed when it is behind origin/main; one that isn't in the
/// clone is listed when GitHub says the pull request is behind or in conflict, greyed out. A branch checked out in
/// another worktree is greyed out too, since it can't be switched to here. Pure, so the self-test covers it.
/// </summary>
public static class BranchUpdate
{
    public static List<BranchUpdateRow> Rows(IEnumerable<GhPullRequest> myOpen, IReadOnlySet<string> localBranches, IReadOnlySet<string> inOtherWorktrees,
        IReadOnlyDictionary<string, int> behind, string defaultBranch, UpdateCost cost)
    {
        var rows = new List<BranchUpdateRow>();
        foreach (var pr in myOpen.OrderBy(p => p.Number))
        {
            var branch = pr.HeadRefName;
            if (branch.Length == 0 || branch == defaultBranch) continue;
            bool approved = pr.ReviewDecision.Equals("APPROVED", StringComparison.OrdinalIgnoreCase);
            bool mayDismiss = approved && (!cost.Known || cost.DismissesApprovals || cost.LastPushApproval);
            if (localBranches.Contains(branch))
            {
                int count = behind.TryGetValue(branch, out var n) ? n : 0;
                if (count <= 0) continue;
                var block = inOtherWorktrees.Contains(branch) ? BranchUpdateBlock.InOtherWorktree : BranchUpdateBlock.None;
                rows.Add(new BranchUpdateRow(branch, pr.Number, count, block, mayDismiss));
            }
            else if (pr.MergeStateStatus.ToUpperInvariant() is "BEHIND" or "DIRTY")
            {
                rows.Add(new BranchUpdateRow(branch, pr.Number, null, BranchUpdateBlock.NotInClone, mayDismiss));
            }
        }
        return rows;
    }

    /// <summary>
    /// The branches checked out in worktrees other than this folder, from git worktree list --porcelain: each
    /// worktree is a "worktree &lt;path&gt;" line followed by a "branch refs/heads/&lt;name&gt;" line unless detached.
    /// </summary>
    public static HashSet<string> OtherWorktreeBranches(string porcelain, string thisFolder)
    {
        static string Normal(string path) => path.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        var here = Normal(thisFolder);
        var branches = new HashSet<string>(StringComparer.Ordinal);
        string? path = null;
        foreach (var raw in porcelain.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) path = line["worktree ".Length..];
            else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal) && path is not null && Normal(path) != here)
                branches.Add(line["branch refs/heads/".Length..]);
        }
        return branches;
    }
}
