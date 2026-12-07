using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Fix a problem's "Changes made on main" card (issue 157): when it applies, what it lists and confirms, the commands
/// behind it, and the move with real Git against a local bare repository, where a commit made on main and an
/// uncommitted change both reach the new branch and main goes back to match origin/main.
/// </summary>
public static partial class SelfTestRunner
{
    private static void MoveFromMainChecks(Action<bool, string> check)
    {
        check(MoveFromMain.State(onMain: false, merging: false, hasConflicts: false, hasChanges: true, ahead: 2) == MoveState.NotOnMain,
            "Move from main: on another branch the card doesn't apply");
        check(MoveFromMain.State(true, merging: true, hasConflicts: false, hasChanges: true, ahead: 1) == MoveState.Merging
            && MoveFromMain.State(true, merging: false, hasConflicts: true, hasChanges: true, ahead: 0) == MoveState.Merging,
            "Move from main: during a merge or with files in conflict the card doesn't apply");
        check(MoveFromMain.State(true, false, false, hasChanges: false, ahead: 0) == MoveState.NothingToMove,
            "Move from main: on main with no changes and no unpushed commits there is nothing to move");
        check(MoveFromMain.State(true, false, false, hasChanges: true, ahead: 0) == MoveState.Applies
            && MoveFromMain.State(true, false, false, hasChanges: false, ahead: 1) == MoveState.Applies
            && MoveFromMain.State(true, false, false, hasChanges: true, ahead: 3) == MoveState.Applies,
            "Move from main: the card applies on main with uncommitted changes, commits origin/main lacks, or both");
        check(!MoveFromMain.ResetsMain(0) && MoveFromMain.ResetsMain(1),
            "Move from main: main goes back to origin/main only when commits move");

        List<string> two = ["Add the export", "Fix the export's dates"];
        var what = MoveFromMain.What(3, two, "main");
        check(what.Contains("3 changed file(s)", StringComparison.Ordinal) && what.Contains("2 commit(s) that origin/main", StringComparison.Ordinal)
            && what.Contains("• Add the export\n• Fix the export's dates", StringComparison.Ordinal),
            "Move from main: the card lists the changed files and each commit that moves, oldest first");
        var many = Enumerable.Range(1, 12).Select(n => $"Commit {n}").ToList();
        var listed = MoveFromMain.Listed(many);
        check(listed.Contains("• Commit 10", StringComparison.Ordinal) && !listed.Contains("Commit 11", StringComparison.Ordinal) && listed.EndsWith("and 2 more", StringComparison.Ordinal),
            "Move from main: more than ten commits are listed as the first ten and a count of the rest");

        var both = MoveFromMain.Confirm("fix/9-dates", 3, two, "main");
        check(both.Contains("fix/9-dates", StringComparison.Ordinal) && both.Contains("• Add the export", StringComparison.Ordinal) && both.Contains("• Fix the export's dates", StringComparison.Ordinal)
            && both.Contains("origin/main", StringComparison.Ordinal) && both.Contains("3 changed file(s)", StringComparison.Ordinal),
            "Move from main: the confirmation names the branch, each commit, the changed files, and main going back to origin/main");
        var filesOnly = MoveFromMain.Confirm("fix/9-dates", 3, [], "main");
        check(filesOnly.Contains("3 changed file(s)", StringComparison.Ordinal) && !filesOnly.Contains("origin/main", StringComparison.Ordinal),
            "Move from main: with only uncommitted changes the confirmation doesn't mention putting main back");
        check(MoveFromMain.Done("fix/9-dates", 2, "main").Contains("origin/main", StringComparison.Ordinal) && !MoveFromMain.Done("fix/9-dates", 0, "main").Contains("origin/main", StringComparison.Ordinal),
            "Move from main: the announcement says main matches origin/main again only when commits moved");

        var recorder = new RecordingRunner();
        var git = new GitService(recorder, () => Path.GetTempPath());
        git.MoveToNewBranchAsync("fix/9-dates", "main", resetDefault: true, CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 2 && recorder.Calls[0].Arguments.SequenceEqual(["switch", "-c", "fix/9-dates"]) && recorder.Calls[1].Arguments.SequenceEqual(["branch", "-f", "main", "origin/main"]),
            "Move from main: git switch -c makes the branch, then git branch -f puts main back to origin/main");
        recorder.Calls.Clear();
        git.MoveToNewBranchAsync("fix/9-dates", "main", resetDefault: false, CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 1 && recorder.Calls[0].Arguments.SequenceEqual(["switch", "-c", "fix/9-dates"]),
            "Move from main: with no commits to move, main is left alone");

        RealGitMoveFromMainCheck(check);
    }

    /// <summary>The move with real Git and a local bare repository as origin; nothing leaves the machine.</summary>
    private static void RealGitMoveFromMainCheck(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-move-" + Guid.NewGuid().ToString("N")[..8]);
        var work = Path.Combine(root, "work");
        Directory.CreateDirectory(root);
        try
        {
            var git = new GitService(new CommandRunner(), () => work);
            void Must(string folder, params string[] args)
            {
                var r = git.RunInAsync(folder, CancellationToken.None, args).GetAwaiter().GetResult();
                if (!r.Succeeded) throw new InvalidOperationException($"git {string.Join(' ', args)}: {r.Message}");
            }
            void Write(string name, string text) => File.WriteAllText(Path.Combine(work, name), text);
            string Rev(string rev) => git.RunAsync(CancellationToken.None, "rev-parse", rev).GetAwaiter().GetResult().StandardOutput.Trim();

            Must(root, "init", "--quiet", "--bare", "-b", "main", "origin.git");
            Must(root, "clone", "--quiet", "origin.git", "work");
            // An empty clone's first branch follows init.defaultBranch, which may not be main on every machine.
            Must(work, "symbolic-ref", "HEAD", "refs/heads/main");
            foreach (var (key, value) in new[] { ("user.name", "Self test"), ("user.email", "self-test@example.com"), ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("core.hooksPath", ".no-hooks") })
                Must(work, "config", key, value);

            Write("doc.md", "Base.\n");
            Must(work, "add", "doc.md"); Must(work, "commit", "--quiet", "-m", "Base"); Must(work, "push", "--quiet", "-u", "origin", "main");
            // A commit made on main and not pushed, then a change not yet committed.
            Write("doc.md", "Base.\n\nCommitted on main.\n");
            Must(work, "commit", "--quiet", "-am", "Work done on main");
            Write("notes.md", "Not committed yet.\n");
            Must(work, "fetch", "--quiet");

            var ahead = git.AheadBehindAsync("main", CancellationToken.None).GetAwaiter().GetResult();
            var commits = git.CommitSubjectsSinceAsync("main", CancellationToken.None).GetAwaiter().GetResult();
            var status = git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            check(ahead.Ahead == 1 && commits.SequenceEqual(["Work done on main"])
                && MoveFromMain.State(status.Branch == "main", false, status.HasConflicts, !status.IsClean, ahead.Ahead) == MoveState.Applies,
                "Move from main, with real Git: a commit on main that origin/main lacks is found and the card applies");

            // The count Start work and Tidy up stop on (issue 164): the same from main and from another branch.
            int own = git.DefaultBranchAheadAsync("main", CancellationToken.None).GetAwaiter().GetResult();
            Must(work, "switch", "--quiet", "--no-track", "-c", "side", "origin/main");
            int fromSide = git.DefaultBranchAheadAsync("main", CancellationToken.None).GetAwaiter().GetResult();
            Must(work, "switch", "--quiet", "main");
            Must(work, "branch", "--quiet", "-D", "side");
            check(own == 1 && fromSide == 1 && LocalMain.HoldsStart(own) && LocalMain.TidyAction(onMain: true, own) == TidyMainAction.Off,
                "Local main, with real Git: a commit on local main that origin/main lacks is counted from main and from another branch");

            var moved = Rev("HEAD");
            git.MoveToNewBranchAsync("fix/9-moved", "main", MoveFromMain.ResetsMain(commits.Count), CancellationToken.None).GetAwaiter().GetResult();
            var after = git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            check(after.Branch == "fix/9-moved" && Rev("HEAD") == moved && after.Changes.Any(c => c.Path == "notes.md")
                && File.ReadAllText(Path.Combine(work, "doc.md")).Contains("Committed on main.", StringComparison.Ordinal),
                "Move from main, with real Git: the new branch has the commit and the uncommitted change comes along");
            check(Rev("refs/heads/main") == Rev("origin/main") && Rev("refs/heads/main") != moved,
                "Move from main, with real Git: local main is put back to match origin/main");
            check(git.DefaultBranchAheadAsync("main", CancellationToken.None).GetAwaiter().GetResult() == 0,
                "Local main, with real Git: after the move local main has no commits of its own, so Start work is no longer held");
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
