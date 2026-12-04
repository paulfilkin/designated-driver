using DesignatedDriver.Models;

namespace DesignatedDriver.Core;

/// <summary>
/// One of the user's other open pull requests, named on Review after a merge (issue 133): its branch, the files it
/// shares with the merged one (none when it shares none), and why its branch can't be updated here, if it can't.
/// </summary>
public sealed record AfterMergeRow(int PullRequest, string Branch, IReadOnlyList<string> Shared, BranchUpdateBlock Block)
{
    public bool SharesFiles => Shared.Count > 0;
}

/// <summary>
/// Which pull requests Review names after a merge (issue 133). Where the rules need branches up to date, each of the
/// user's other open pull requests needs main before it can merge, so all are named; those that share files with the
/// merged one come first, as the ones that may conflict. Other people's aren't named: Review offers Update the branch
/// and Ask the author on each. Pure, so the self-test covers it.
/// </summary>
public static class AfterMerge
{
    /// <summary>
    /// The user's open pull requests other than the merged one, those sharing files with it first, each group in
    /// number order, with the shared files sorted. A branch not in this clone, or checked out in another worktree,
    /// carries the reason it can't be updated here.
    /// </summary>
    public static List<AfterMergeRow> Named(int merged, IReadOnlyCollection<string> mergedFiles, IEnumerable<GhPullRequest> open,
        IReadOnlyDictionary<int, List<string>> filesOf, string login, IReadOnlySet<string> localBranches,
        IReadOnlySet<string> inOtherWorktrees, string defaultBranch)
    {
        var theirs = mergedFiles.ToHashSet(StringComparer.Ordinal);
        var rows = new List<AfterMergeRow>();
        foreach (var pr in open)
        {
            var branch = pr.HeadRefName;
            if (pr.Number == merged || !ReviewRules.IsOwn(pr, login) || branch.Length == 0 || branch == defaultBranch) continue;
            var files = filesOf.TryGetValue(pr.Number, out var f) ? f : [];
            var shared = files.Where(theirs.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var block = !localBranches.Contains(branch) ? BranchUpdateBlock.NotInClone
                      : inOtherWorktrees.Contains(branch) ? BranchUpdateBlock.InOtherWorktree
                      : BranchUpdateBlock.None;
            rows.Add(new AfterMergeRow(pr.Number, branch, shared, block));
        }
        return rows.OrderBy(r => r.SharesFiles ? 0 : 1).ThenBy(r => r.PullRequest).ToList();
    }

    /// <summary>The rows whose pull request is still open, for a Refresh after the merge.</summary>
    public static List<AfterMergeRow> StillOpen(IEnumerable<AfterMergeRow> rows, IEnumerable<GhPullRequest> open)
    {
        var numbers = open.Select(p => p.Number).ToHashSet();
        return rows.Where(r => numbers.Contains(r.PullRequest)).ToList();
    }
}
