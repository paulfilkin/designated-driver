using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Tidy up's Delete for a branch checked out in another worktree (issue 206): reading git worktree list, which
/// worktrees can be removed and why not, the notes, the commands in order with a branch Git refuses not stopping the
/// rest, and with real Git a clean worktree removed with its branch and one with changes, a locked one and the main
/// folder left alone.
/// </summary>
public static partial class SelfTestRunner
{
    private static void WorktreeChecks(Action<bool, string> check)
    {
        char sep = Path.DirectorySeparatorChar;
        const string porcelain = "worktree C:/work/app\nHEAD 1111111\nbranch refs/heads/main\n\n"
            + "worktree C:/work/trees/done\nHEAD 2222222\nbranch refs/heads/feature/1-done\n\n"
            + "worktree C:/work/trees/kept\nHEAD 3333333\nbranch refs/heads/feature/2-kept\nlocked reason given\n\n"
            + "worktree C:/work/trees/gone\nHEAD 4444444\nbranch refs/heads/feature/3-gone\nprunable gitdir file points to non-existent location\n\n"
            + "worktree C:/work/trees/loose\nHEAD 5555555\ndetached\n";
        var parsed = Worktrees.Parse(porcelain);
        check(parsed.Count == 5 && parsed[0] is { Branch: "main", IsMain: true, Locked: false, Prunable: false } && parsed[0].Path == $"C:{sep}work{sep}app"
            && parsed[1] is { Branch: "feature/1-done", IsMain: false, Locked: false, Prunable: false }
            && parsed[2] is { Branch: "feature/2-kept", Locked: true } && parsed[3] is { Branch: "feature/3-gone", Prunable: true } && parsed[4].Branch.Length == 0
            && Worktrees.Parse("").Count == 0 && Worktrees.Parse(porcelain.Replace("\n", "\r\n")).Count == 5,
            "Worktrees: git worktree list is read for each folder and branch, the first as the main folder, with locked and prunable ones marked and a detached one without a branch");

        var others = Worktrees.OtherByBranch(parsed, @"c:\Work\Trees\Done\");
        check(others.Keys.Order(StringComparer.Ordinal).SequenceEqual(["feature/2-kept", "feature/3-gone", "main"])
            && Worktrees.OtherByBranch(parsed, "C:/work/app").ContainsKey("feature/1-done") && !Worktrees.OtherByBranch(parsed, "C:/work/app").ContainsKey("main"),
            "Worktrees: the other worktrees are keyed by branch, leaving out this folder whatever its case and slashes, and a detached one");

        var main = parsed[0]; var done = parsed[1]; var kept = parsed[2]; var gone = parsed[3];
        check(Worktrees.Hold(done, isLink: false, changes: 0) == WorktreeHold.None
            && Worktrees.Hold(done, isLink: false, changes: 2) == WorktreeHold.Changes
            && Worktrees.Hold(done, isLink: false, changes: null) == WorktreeHold.Unreadable
            && Worktrees.Hold(done, isLink: true, changes: 0) == WorktreeHold.Link
            && Worktrees.Hold(kept, isLink: false, changes: 0) == WorktreeHold.Locked
            && Worktrees.Hold(main, isLink: false, changes: 0) == WorktreeHold.Main
            && Worktrees.Hold(gone, isLink: false, changes: null) == WorktreeHold.None,
            "Worktrees: only a clean worktree that isn't the main folder, locked or a link can be removed; one whose folder is gone can always be cleared");

        var removes = Worktrees.Note(done, WorktreeHold.None, 0);
        var changed = Worktrees.Note(done, WorktreeHold.Changes, 2);
        check(removes.StartsWith(string.Format(Strings.Tidy_SwitchInWorktree, "feature/1-done"), StringComparison.Ordinal) && removes.Contains(done.Path, StringComparison.Ordinal) && removes.Contains("removes that worktree first", StringComparison.Ordinal)
            && changed.Contains(done.Path, StringComparison.Ordinal) && changed.Contains("2 file(s)", StringComparison.Ordinal) && changed.Contains("can't be deleted here", StringComparison.Ordinal)
            && Worktrees.Note(gone, WorktreeHold.None, 0).Contains("no longer exists", StringComparison.Ordinal) && !Worktrees.Note(gone, WorktreeHold.None, 0).Contains("switch to it there", StringComparison.Ordinal)
            && Worktrees.Note(kept, WorktreeHold.Locked, 0).Contains("locked", StringComparison.Ordinal) && Worktrees.Note(main, WorktreeHold.Main, 0).Contains("main folder", StringComparison.Ordinal)
            && Worktrees.Reason(done, WorktreeHold.None, 0).Length == 0 && Worktrees.Reason(done, WorktreeHold.Link, 0).Contains("link", StringComparison.Ordinal),
            "Worktrees: the note names the folder and says Delete removes the worktree, or why the branch can't be deleted here");

        check(string.Format(Strings.Tidy_DeletedSome, 2, 3) == "Deleted 2 of 3 local branch(es) and pruned."
            && string.Format(Strings.Tidy_DeletedWorktrees, 2, 1) == "Deleted 2 local branch(es), removed 1 worktree(s) and pruned."
            && BranchDeleter.Describe(new BranchDeleteResult("feature/9-x", BranchDeleteOutcome.Failed, "error: refused\n")) == "feature/9-x wasn't deleted: error: refused"
            && string.Format(Strings.Tidy_ConfirmDeleteWorktrees, done.Path).EndsWith(done.Path, StringComparison.Ordinal),
            "Worktrees: the messages count the branches deleted and the worktrees removed, and name a branch that wasn't deleted with the reason");

        // The commands: prune, read, a status per worktree, then for each branch the worktree removed before the
        // branch is deleted; a held branch runs nothing, and one Git refuses doesn't stop the next.
        const string twoTrees = "worktree C:/work/app\nHEAD 1\nbranch refs/heads/main\n\nworktree C:/work/trees/a\nHEAD 2\nbranch refs/heads/feature/1-a\n\nworktree C:/work/trees/b\nHEAD 3\nbranch refs/heads/feature/2-b\n";
        int statuses = 0;
        var recorder = new RecordingRunner
        {
            Respond = (exe, a) => a switch
            {
                ["worktree", "list", ..] => RecordingRunner.Ok(exe, a, twoTrees),
                ["status", ..] => RecordingRunner.Ok(exe, a, ++statuses == 2 ? "? notes.txt\n" : ""),
                ["branch", "-D", "feature/3-c"] => RecordingRunner.Fail(exe, a, "error: branch 'feature/3-c' not found"),
                _ => null,
            },
        };
        var results = new BranchDeleter(new GitService(recorder, () => "C:/work/app")).DeleteAsync(["feature/1-a", "feature/2-b", "feature/3-c", "feature/4-d"], "C:/work/app", CancellationToken.None).GetAwaiter().GetResult();
        var lines = recorder.Calls.Select(c => string.Join(' ', c.Arguments)).ToList();
        check(lines.SequenceEqual(["worktree prune", "worktree list --porcelain", "status --porcelain=v2 --untracked-files=normal", "status --porcelain=v2 --untracked-files=normal",
                $"worktree remove C:{sep}work{sep}trees{sep}a", "branch -D feature/1-a", "branch -D feature/3-c", "branch -D feature/4-d"])
            && results.Select(r => r.Outcome).SequenceEqual([BranchDeleteOutcome.Deleted, BranchDeleteOutcome.Held, BranchDeleteOutcome.Failed, BranchDeleteOutcome.Deleted])
            && results[0].Worktree == $"C:{sep}work{sep}trees{sep}a" && results[3].Worktree.Length == 0
            && results[1].Message.Contains("1 file(s)", StringComparison.Ordinal) && results[2].Message.Contains("not found", StringComparison.Ordinal),
            "Worktrees: Delete prunes, reads the worktrees at the press, removes a clean one before its branch, holds one with changes, and goes on past a branch Git refuses");

        RealGitWorktreeCheck(check);
    }

    /// <summary>
    /// With real Git: a merged branch in a clean worktree (with only ignored files) is deleted along with it; one in a
    /// worktree with an untracked file is held and Git itself would refuse it; a locked one is held; one whose folder
    /// was deleted is cleared; and from a linked worktree, the main folder's branch is held.
    /// </summary>
    private static void RealGitWorktreeCheck(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-worktree-" + Guid.NewGuid().ToString("N")[..8]);
        var work = Path.Combine(root, "work");
        Directory.CreateDirectory(work);
        try
        {
            var git = new GitService(new CommandRunner(), () => work);
            void Must(string folder, params string[] args)
            {
                var r = git.RunInAsync(folder, CancellationToken.None, args).GetAwaiter().GetResult();
                if (!r.Succeeded) throw new InvalidOperationException($"git {string.Join(' ', args)}: {r.Message}");
            }
            Must(work, "init", "--quiet", "-b", "main");
            foreach (var (key, value) in new[] { ("user.name", "Self test"), ("user.email", "self-test@example.com"), ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("core.hooksPath", ".no-hooks") })
                Must(work, "config", key, value);
            File.WriteAllText(Path.Combine(work, ".gitignore"), "bin/\n");
            File.WriteAllText(Path.Combine(work, "doc.md"), "Base.\n");
            Must(work, "add", "."); Must(work, "commit", "--quiet", "-m", "Base");
            string Tree(string name) => Path.Combine(root, name);
            foreach (var (branch, folder) in new[] { ("feature/1-done", "done"), ("feature/2-busy", "busy"), ("feature/3-kept", "kept"), ("feature/4-gone", "gone"), ("feature/5-here", "here") })
                Must(work, "worktree", "add", "--quiet", "-b", branch, Tree(folder), "main");

            // Build output is ignored, so it doesn't hold a worktree back; an untracked file does.
            Directory.CreateDirectory(Path.Combine(Tree("done"), "bin"));
            File.WriteAllText(Path.Combine(Tree("done"), "bin", "app.dll"), "built");
            File.WriteAllText(Path.Combine(Tree("busy"), "notes.txt"), "Not added yet.\n");
            Must(work, "worktree", "lock", Tree("kept"));
            Directory.Delete(Tree("gone"), recursive: true);

            var deleter = new BranchDeleter(git);
            var read = deleter.ReadAsync(work, CancellationToken.None).GetAwaiter().GetResult();
            check(read["feature/1-done"].Hold == WorktreeHold.None && read["feature/2-busy"] is { Hold: WorktreeHold.Changes, Changes: 1 }
                && read["feature/3-kept"].Hold == WorktreeHold.Locked && read["feature/4-gone"] is { Hold: WorktreeHold.None, Worktree.Prunable: true }
                && read["feature/5-here"].Hold == WorktreeHold.None && !read.ContainsKey("main"),
                "Worktrees, with real Git: a clean worktree with only ignored files can be removed, one with an untracked file and a locked one can't, and one whose folder is gone is marked prunable");

            var fromHere = deleter.ReadAsync(Tree("here"), CancellationToken.None).GetAwaiter().GetResult();
            check(fromHere["main"].Hold == WorktreeHold.Main && !fromHere.ContainsKey("feature/5-here"),
                "Worktrees, with real Git: seen from a linked worktree, the branch in the repository's main folder is held");

            var results = deleter.DeleteAsync(["feature/1-done", "feature/2-busy", "feature/3-kept", "feature/4-gone"], work, CancellationToken.None).GetAwaiter().GetResult();
            var left = git.LocalBranchesAsync(CancellationToken.None).GetAwaiter().GetResult();
            check(results.Select(r => r.Outcome).SequenceEqual([BranchDeleteOutcome.Deleted, BranchDeleteOutcome.Held, BranchDeleteOutcome.Held, BranchDeleteOutcome.Deleted])
                && !Directory.Exists(Tree("done")) && !left.Contains("feature/1-done") && !left.Contains("feature/4-gone")
                && File.Exists(Path.Combine(Tree("busy"), "notes.txt")) && left.Contains("feature/2-busy") && Directory.Exists(Tree("kept")) && left.Contains("feature/3-kept"),
                "Worktrees, with real Git: Delete removes a clean worktree and its branch, clears one whose folder is gone, and leaves one with changes and a locked one as they were");

            bool refused = false;
            try { git.RemoveWorktreeAsync(Tree("busy"), CancellationToken.None).GetAwaiter().GetResult(); }
            catch (CommandFailedException) { refused = true; }
            check(refused && File.Exists(Path.Combine(Tree("busy"), "notes.txt")),
                "Worktrees, with real Git: git worktree remove without --force refuses a worktree with an untracked file, whatever the app read");
        }
        finally
        {
            // The temporary repositories hold read-only object files, which Directory.Delete refuses until they are made writable.
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
