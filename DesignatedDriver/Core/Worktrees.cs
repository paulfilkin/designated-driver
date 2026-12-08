using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>
/// One entry of git worktree list --porcelain: its folder, the branch checked out there (empty when detached or
/// bare), whether it is the repository's main folder (always the first entry), locked, or prunable (its folder no
/// longer exists).
/// </summary>
public sealed record Worktree(string Path, string Branch, bool IsMain, bool Locked, bool Prunable);

/// <summary>Why Tidy up can't remove the worktree a branch is checked out in, so can't delete the branch (issue 206).</summary>
public enum WorktreeHold { None, Main, Locked, Link, Unreadable, Changes }

/// <summary>
/// The worktrees of a repository, for Tidy up (issues 98, 166 and 206). A branch checked out in another worktree
/// can't be switched to or updated here, and Git won't delete it while the worktree holds it. Delete removes such a
/// worktree first when that is safe: not the main folder, not locked, not a link, and with nothing changed or
/// untracked. Pure, so the self-test covers it.
/// </summary>
public static class Worktrees
{
    /// <summary>
    /// Each entry is a block of lines: "worktree &lt;path&gt;", then "HEAD", then "branch refs/heads/&lt;name&gt;",
    /// "detached" or "bare", then "locked" and "prunable" when they apply, each with an optional reason.
    /// </summary>
    public static List<Worktree> Parse(string porcelain)
    {
        var list = new List<Worktree>();
        string? path = null;
        string branch = "";
        bool locked = false, prunable = false;
        void Flush()
        {
            if (path is not null) list.Add(new Worktree(path, branch, list.Count == 0, locked, prunable));
            path = null; branch = ""; locked = false; prunable = false;
        }
        foreach (var raw in porcelain.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                Flush();
                path = line["worktree ".Length..].Replace('/', System.IO.Path.DirectorySeparatorChar);
            }
            else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal)) branch = line["branch refs/heads/".Length..];
            else if (line == "locked" || line.StartsWith("locked ", StringComparison.Ordinal)) locked = true;
            else if (line == "prunable" || line.StartsWith("prunable ", StringComparison.Ordinal)) prunable = true;
        }
        Flush();
        return list;
    }

    /// <summary>The same folder, whichever way its slashes go and whatever its case, as Windows sees it.</summary>
    public static bool SameFolder(string a, string b)
    {
        static string Normal(string path) => path.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        return Normal(a) == Normal(b);
    }

    /// <summary>The worktrees other than this folder that have a branch checked out, by branch.</summary>
    public static Dictionary<string, Worktree> OtherByBranch(IEnumerable<Worktree> worktrees, string thisFolder)
    {
        var byBranch = new Dictionary<string, Worktree>(StringComparer.Ordinal);
        foreach (var w in worktrees)
            if (w.Branch.Length > 0 && !SameFolder(w.Path, thisFolder)) byBranch.TryAdd(w.Branch, w);
        return byBranch;
    }

    /// <summary>
    /// Whether the worktree can be removed. A prunable one has no folder left, so nothing in it can be lost and
    /// git worktree prune clears it. Changes are counted with untracked files; null means they couldn't be read.
    /// </summary>
    public static WorktreeHold Hold(Worktree w, bool isLink, int? changes)
        => w.IsMain ? WorktreeHold.Main
         : w.Locked ? WorktreeHold.Locked
         : w.Prunable ? WorktreeHold.None
         : isLink ? WorktreeHold.Link
         : changes is not int n ? WorktreeHold.Unreadable
         : n > 0 ? WorktreeHold.Changes
         : WorktreeHold.None;

    /// <summary>
    /// The note under a branch checked out in another worktree: switch to it there, then what Delete does with the
    /// worktree or why it can't.
    /// </summary>
    public static string Note(Worktree w, WorktreeHold hold, int changes)
    {
        if (w.Prunable && hold == WorktreeHold.None) return string.Format(Strings.Tidy_WorktreeGone, w.Branch, w.Path);
        var second = hold == WorktreeHold.None ? string.Format(Strings.Tidy_WorktreeRemoves, w.Path) : Reason(w, hold, changes);
        return string.Format(Strings.Tidy_SwitchInWorktree, w.Branch) + " " + second;
    }

    /// <summary>Why the branch can't be deleted, alone, for the message after Delete.</summary>
    public static string Reason(Worktree w, WorktreeHold hold, int changes) => hold switch
    {
        WorktreeHold.Main => string.Format(Strings.Tidy_WorktreeMain, w.Path),
        WorktreeHold.Locked => string.Format(Strings.Tidy_WorktreeLocked, w.Path),
        WorktreeHold.Link => string.Format(Strings.Tidy_WorktreeLink, w.Path),
        WorktreeHold.Unreadable => string.Format(Strings.Tidy_WorktreeUnread, w.Path),
        WorktreeHold.Changes => string.Format(Strings.Tidy_WorktreeChanges, w.Path, changes),
        _ => "",
    };
}
