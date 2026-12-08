using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Services;

/// <summary>
/// A worktree with a branch checked out, read for Tidy up: whether it can be removed, and how many files are changed
/// or untracked in it (issue 206).
/// </summary>
public sealed record WorktreeState(Worktree Worktree, WorktreeHold Hold, int Changes);

/// <summary>What became of one branch when Tidy up deleted the ticked ones (issue 206).</summary>
public enum BranchDeleteOutcome { Deleted, Held, Failed }

/// <summary>What became of one branch; Worktree is the folder removed first, when there was one.</summary>
public sealed record BranchDeleteResult(string Branch, BranchDeleteOutcome Outcome, string Message = "", string Worktree = "");

/// <summary>
/// Deletes Tidy up's ticked branches (issue 206). A branch checked out in another worktree has that worktree removed
/// first, when it can be: Git won't delete a branch a worktree holds. The worktrees are read again here, at the
/// press, so a file changed since the screen loaded holds its branch back. A branch Git refuses is reported and the
/// next goes ahead.
/// </summary>
public sealed class BranchDeleter(GitService git)
{
    /// <summary>
    /// The worktrees other than this folder that have a branch checked out, by branch, with whether each can be
    /// removed. Nothing is read from a prunable worktree's folder, since it no longer exists.
    /// </summary>
    public async Task<Dictionary<string, WorktreeState>> ReadAsync(string thisFolder, CancellationToken ct)
    {
        var states = new Dictionary<string, WorktreeState>(StringComparer.Ordinal);
        var others = Worktrees.OtherByBranch(Worktrees.Parse(await git.WorktreeListAsync(ct).ConfigureAwait(false)), thisFolder);
        foreach (var (branch, w) in others)
        {
            bool isLink = false;
            int? changes = 0;
            if (!w.IsMain && !w.Locked && !w.Prunable)
            {
                isLink = IsLink(w.Path);
                if (!isLink) changes = await git.ChangedCountInAsync(w.Path, ct).ConfigureAwait(false);
            }
            states[branch] = new WorktreeState(w, Worktrees.Hold(w, isLink, changes), changes ?? 0);
        }
        return states;
    }

    /// <summary>A junction or symbolic link: removing through it would delete the folder it points to.</summary>
    private static bool IsLink(string path)
    {
        // A reparse point covers both; a folder that doesn't exist isn't one, and git status then says it can't be read.
        try
        {
            var info = new DirectoryInfo(path);
            return info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    public async Task<List<BranchDeleteResult>> DeleteAsync(IReadOnlyList<string> branches, string thisFolder, CancellationToken ct)
    {
        // Worktrees whose folder is gone are forgotten first, which frees their branches.
        await git.PruneWorktreesAsync(ct).ConfigureAwait(false);
        var states = await ReadAsync(thisFolder, ct).ConfigureAwait(false);
        var results = new List<BranchDeleteResult>();
        foreach (var branch in branches)
        {
            ct.ThrowIfCancellationRequested();
            string removed = "";
            try
            {
                if (states.TryGetValue(branch, out var state))
                {
                    if (state.Hold != WorktreeHold.None)
                    {
                        results.Add(new BranchDeleteResult(branch, BranchDeleteOutcome.Held, Worktrees.Reason(state.Worktree, state.Hold, state.Changes)));
                        continue;
                    }
                    await git.RemoveWorktreeAsync(state.Worktree.Path, ct).ConfigureAwait(false);
                    removed = state.Worktree.Path;
                }
                await git.DeleteBranchAsync(branch, ct).ConfigureAwait(false);
                results.Add(new BranchDeleteResult(branch, BranchDeleteOutcome.Deleted, Worktree: removed));
            }
            catch (CommandFailedException ex)
            {
                results.Add(new BranchDeleteResult(branch, BranchDeleteOutcome.Failed, ex.Message, removed));
            }
        }
        return results;
    }

    /// <summary>A branch that wasn't deleted, and why, for the message after Delete.</summary>
    public static string Describe(BranchDeleteResult r) => string.Format(Strings.Tidy_DeleteFailed, r.Branch, r.Message.Trim());
}
