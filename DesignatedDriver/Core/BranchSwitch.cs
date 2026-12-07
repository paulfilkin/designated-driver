using DesignatedDriver.Models;

namespace DesignatedDriver.Core;

/// <summary>Why a branch on Tidy up's Local branches card can't be switched to (issue 166).</summary>
public enum BranchSwitchBlock { None, Current, InOtherWorktree, Uncommitted }

/// <summary>One of the user's open pull requests whose branch isn't in this clone (issue 166).</summary>
public sealed record MissingBranch(string Branch, int PullRequest);

/// <summary>
/// Going back to a branch that already exists, from Tidy up's Local branches card (issue 166). A local branch is
/// switched to with git switch; the branch of one of the user's open pull requests that isn't in the clone is fetched
/// and checked out tracking origin's copy. Both are off with uncommitted changes, so the switch carries nothing along
/// and loses nothing, and there is no pull: Save and share counts what the branch's copy on GitHub has (issue 165).
/// Pure, so the self-test covers it.
/// </summary>
public static class BranchSwitch
{
    /// <summary>
    /// The current branch has no link. A branch checked out in another worktree can't be switched to here whatever
    /// the working tree holds, so that reason comes before uncommitted changes.
    /// </summary>
    public static BranchSwitchBlock Block(bool isCurrent, bool clean, bool inOtherWorktree)
        => isCurrent ? BranchSwitchBlock.Current
         : inOtherWorktree ? BranchSwitchBlock.InOtherWorktree
         : clean ? BranchSwitchBlock.None : BranchSwitchBlock.Uncommitted;

    /// <summary>Every row but the current branch's has the link; it is on only when nothing blocks the switch.</summary>
    public static bool ShowsLink(BranchSwitchBlock block) => block != BranchSwitchBlock.Current;

    public static bool CanSwitch(BranchSwitchBlock block) => block == BranchSwitchBlock.None;

    /// <summary>A branch that isn't in the clone is made from origin's copy, with uncommitted changes held back as for a switch.</summary>
    public static bool CanFetchAndSwitch(bool clean) => clean;

    /// <summary>
    /// The user's open pull requests whose branch isn't in this clone, in number order. One from a fork is left out:
    /// origin has no such branch to fetch. So is one whose head is the default branch.
    /// </summary>
    public static List<MissingBranch> NotInClone(IEnumerable<GhPullRequest> myOpen, IReadOnlySet<string> localBranches, string defaultBranch)
        => myOpen.Where(p => p.HeadRefName.Length > 0 && p.HeadRefName != defaultBranch && !p.IsCrossRepository && !localBranches.Contains(p.HeadRefName))
            .OrderBy(p => p.Number)
            .Select(p => new MissingBranch(p.HeadRefName, p.Number))
            .DistinctBy(m => m.Branch)
            .ToList();
}
