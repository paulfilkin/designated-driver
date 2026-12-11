using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Going back to a branch that already exists (issue 166): when Tidy up's Switch is offered and why not, which of
/// the user's open pull requests have a branch that isn't in the clone, the commands, and with real Git a branch
/// fetched from origin and checked out tracking it.
/// </summary>
public static partial class SelfTestRunner
{
    private static void BranchSwitchChecks(Action<bool, string> check)
    {
        check(BranchSwitch.Block(isCurrent: true, clean: true, inOtherWorktree: false) == BranchSwitchBlock.Current
            && !BranchSwitch.ShowsLink(BranchSwitchBlock.Current) && !BranchSwitch.CanSwitch(BranchSwitchBlock.Current),
            "Branch switch: the current branch's row has no Switch");
        check(BranchSwitch.Block(isCurrent: false, clean: true, inOtherWorktree: false) == BranchSwitchBlock.None
            && BranchSwitch.ShowsLink(BranchSwitchBlock.None) && BranchSwitch.CanSwitch(BranchSwitchBlock.None),
            "Branch switch: another branch with a clean working tree can be switched to");
        check(BranchSwitch.Block(isCurrent: false, clean: false, inOtherWorktree: false) == BranchSwitchBlock.Uncommitted
            && BranchSwitch.ShowsLink(BranchSwitchBlock.Uncommitted) && !BranchSwitch.CanSwitch(BranchSwitchBlock.Uncommitted),
            "Branch switch: with uncommitted changes the link shows and is off");
        check(BranchSwitch.Block(isCurrent: false, clean: true, inOtherWorktree: true) == BranchSwitchBlock.InOtherWorktree
            && BranchSwitch.Block(isCurrent: false, clean: false, inOtherWorktree: true) == BranchSwitchBlock.InOtherWorktree
            && BranchSwitch.ShowsLink(BranchSwitchBlock.InOtherWorktree) && !BranchSwitch.CanSwitch(BranchSwitchBlock.InOtherWorktree),
            "Branch switch: a branch checked out in another worktree is off for that reason, with or without uncommitted changes");
        check(BranchSwitch.CanFetchAndSwitch(clean: true) && !BranchSwitch.CanFetchAndSwitch(clean: false),
            "Branch switch: a branch that isn't in the clone is fetched and checked out only with a clean working tree");

        static GhPullRequest Pr(int number, string head, bool fork = false) => new() { Number = number, HeadRefName = head, IsCrossRepository = fork };
        var local = new HashSet<string>(StringComparer.Ordinal) { "main", "fix/7-dates" };
        var missing = BranchSwitch.NotInClone([Pr(12, "feature/12-export"), Pr(7, "fix/7-dates"), Pr(9, "docs/9-guide"), Pr(11, "patch-1", fork: true), Pr(13, "main"), Pr(14, "")], local, "main");
        check(missing.Count == 2 && missing[0] == new MissingBranch("docs/9-guide", 9) && missing[1] == new MissingBranch("feature/12-export", 12),
            "Branch switch: the branches that aren't in the clone are your open pull requests' in number order, without local ones, a fork's, or the default branch");
        check(BranchSwitch.NotInClone([], local, "main").Count == 0 && BranchSwitch.NotInClone([Pr(7, "fix/7-dates")], local, "main").Count == 0,
            "Branch switch: with no open pull requests, or all their branches in the clone, none is listed");

        var parsed = GhJson.ParseList<GhPullRequest>("[{\"number\":11,\"headRefName\":\"patch-1\",\"isCrossRepository\":true},{\"number\":12,\"headRefName\":\"feature/12-export\",\"isCrossRepository\":false},{\"number\":13,\"headRefName\":\"fix/13-old\"}]");
        check(parsed.Count == 3 && parsed[0].IsCrossRepository && !parsed[1].IsCrossRepository && !parsed[2].IsCrossRepository,
            "Branch switch: gh's isCrossRepository is read for a pull request from a fork, and is false when it isn't given");

        var recorder = new RecordingRunner();
        var git = new GitService(recorder, () => Path.GetTempPath());
        git.SwitchAsync("fix/7-dates", CancellationToken.None).GetAwaiter().GetResult();
        git.SwitchTrackingAsync("docs/9-guide", CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 2 && recorder.Calls[0].Arguments.SequenceEqual(["switch", "fix/7-dates"])
            && recorder.Calls[1].Arguments.SequenceEqual(["switch", "-c", "docs/9-guide", "--track", "origin/docs/9-guide"]),
            "Branch switch: Switch is git switch, and Fetch and switch makes the branch from origin's copy with --track");

        // Tidy up's first read (issue 175): the fetch, then the status; a failed fetch still gives the status.
        const string behindOne = "# branch.head main\n# branch.upstream origin/main\n# branch.ab +0 -1\n";
        var ordered = new RecordingRunner { Respond = (exe, a) => a is ["status", ..] ? RecordingRunner.Ok(exe, a, behindOne) : null };
        var (afterFetch, noError) = new GitService(ordered, () => Path.GetTempPath()).StatusAfterFetchAsync(CancellationToken.None).GetAwaiter().GetResult();
        check(ordered.Calls.Count == 2 && ordered.Calls[0].Arguments.SequenceEqual(["fetch"]) && ordered.Calls[1].Is("status") && afterFetch.BehindUpstream == 1 && noError.Length == 0,
            "Status after a fetch: git fetch runs first and git status second, so the count behind is read after the fetch");
        var offline = new RecordingRunner { Respond = (exe, a) => a is ["fetch"] ? RecordingRunner.Fail(exe, a, "fatal: unable to access the remote") : a is ["status", ..] ? RecordingRunner.Ok(exe, a, behindOne) : null };
        var (stillRead, error) = new GitService(offline, () => Path.GetTempPath()).StatusAfterFetchAsync(CancellationToken.None).GetAwaiter().GetResult();
        check(offline.Calls.Count == 2 && stillRead.Branch == "main" && stillRead.BehindUpstream == 1 && error.Contains("unable to access the remote", StringComparison.Ordinal)
            && string.Format(Strings.Tidy_UpdateFetchFailed, error).StartsWith("Couldn't fetch", StringComparison.Ordinal),
            "Status after a fetch: a fetch that fails gives its message for the activity panel, and the status is still read");

        // The conflict's first line names the branch; the line after the files names the way through (issue 210).
        var conflict = BranchUpdater.Describe(new BranchUpdateResult("fix/7-dates", BranchUpdateOutcome.Conflict), "main");
        check(conflict.Contains("fix/7-dates", StringComparison.Ordinal) && conflict.Contains(Strings.Tidy_BranchesCard, StringComparison.Ordinal) && conflict.Contains(Strings.Tidy_Title, StringComparison.Ordinal)
            && conflict.Contains(Strings.Fix_UpdateWithPr, StringComparison.Ordinal) && conflict.Contains(Strings.Fix_Title, StringComparison.Ordinal) && conflict.Contains(Strings.Fix_ConflictCard, StringComparison.Ordinal)
            && conflict.Contains("Claude Code", StringComparison.Ordinal) && conflict.Contains("Auto-fix", StringComparison.Ordinal) && conflict.Contains("don't switch branches", StringComparison.Ordinal)
            && !conflict.Contains("Submit", StringComparison.Ordinal),
            "Branch switch: the message after a conflict in the update names Tidy up's Local branches, Fix a problem's update and Conflict card, the branch's Claude Code session and Auto-fix, warns against switching, and doesn't name Submit");
        check(Strings.Tidy_UpdateNotInClone.Contains(Strings.Tidy_FetchAndSwitch, StringComparison.Ordinal) && Strings.Tidy_UpdateNotInClone.Contains(Strings.Tidy_BranchesCard, StringComparison.Ordinal)
            && Strings.Tidy_BranchesIntro.StartsWith(Strings.Tidy_Switch, StringComparison.Ordinal),
            "Branch switch: a branch that can't be updated because it isn't in the clone names Fetch and switch, and the card's intro names Switch");
        check(string.Format(Strings.Tidy_SwitchUncommitted, 3).Contains('3') && string.Format(Strings.Tidy_SwitchUncommitted, 3).Contains(Strings.Save_Title, StringComparison.Ordinal)
            && string.Format(Strings.Tidy_SwitchInWorktree, "fix/7-dates").Contains("another worktree", StringComparison.Ordinal)
            && string.Format(Strings.Tidy_SwitchOnly, "fix/7-dates") == "Switch to fix/7-dates" && string.Format(Strings.Tidy_SwitchOnlyHelp, "fix/7-dates").Contains("git switch fix/7-dates", StringComparison.Ordinal),
            "Branch switch: the link is named for its branch, its help text is the command, and when it is off the reason counts the files or names the worktree");
        var behind = string.Format(Strings.Tidy_SwitchedBehind, "fix/7-dates", 2, "origin/fix/7-dates");
        check(behind.Contains("fix/7-dates", StringComparison.Ordinal) && behind.Contains('2') && behind.Contains(Strings.Save_PullButton, StringComparison.Ordinal) && behind.Contains(Strings.Save_Title, StringComparison.Ordinal)
            && string.Format(Strings.Tidy_Switched, "fix/7-dates") == "On fix/7-dates."
            && string.Format(Strings.Tidy_FetchAndSwitchHelp, "docs/9-guide") == "Runs git fetch, then git switch -c docs/9-guide --track origin/docs/9-guide"
            && string.Format(Strings.Tidy_FetchAndSwitchName, "docs/9-guide") == "Fetch and switch to docs/9-guide" && string.Format(Strings.Tidy_PullRequestNumber, 9) == "pull request #9",
            "Branch switch: after a switch to a branch behind its copy on GitHub the message counts the commits and names Save and share's pull");

        RealGitBranchSwitchCheck(check);
    }

    /// <summary>
    /// With real Git and a local bare repository as origin: a branch pushed from another clone is fetched and checked
    /// out tracking origin's copy, a switch between local branches moves the files, a branch behind origin's copy is
    /// counted after the switch, and Git refuses a switch to a branch checked out in another worktree.
    /// </summary>
    private static void RealGitBranchSwitchCheck(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-switch-" + Guid.NewGuid().ToString("N")[..8]);
        var work = Path.Combine(root, "work");
        var other = Path.Combine(root, "other");
        Directory.CreateDirectory(root);
        try
        {
            var git = new GitService(new CommandRunner(), () => work);
            void Must(string folder, params string[] args)
            {
                var r = git.RunInAsync(folder, CancellationToken.None, args).GetAwaiter().GetResult();
                if (!r.Succeeded) throw new InvalidOperationException($"git {string.Join(' ', args)}: {r.Message}");
            }
            void Configure(string folder)
            {
                foreach (var (key, value) in new[] { ("user.name", "Self test"), ("user.email", "self-test@example.com"), ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("core.hooksPath", ".no-hooks") })
                    Must(folder, "config", key, value);
            }
            void Write(string folder, string name, string text) => File.WriteAllText(Path.Combine(folder, name), text);
            GitStatus Status() => git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult();

            Must(root, "init", "--quiet", "--bare", "-b", "main", "origin.git");
            Must(root, "clone", "--quiet", "origin.git", "work");
            // An empty clone's first branch follows init.defaultBranch, which may not be main on every machine.
            Must(work, "symbolic-ref", "HEAD", "refs/heads/main");
            Configure(work);
            Write(work, "doc.md", "Base.\n");
            Must(work, "add", "doc.md"); Must(work, "commit", "--quiet", "-m", "Base"); Must(work, "push", "--quiet", "-u", "origin", "main");
            Must(work, "switch", "--quiet", "-c", "feature/1-here", "main");
            Write(work, "one.md", "Work.\n");
            Must(work, "add", "one.md"); Must(work, "commit", "--quiet", "-m", "Add one.md"); Must(work, "push", "--quiet", "-u", "origin", "feature/1-here");
            Must(work, "switch", "--quiet", "main");

            // The other clone stands in for a second PC: a branch made and pushed there isn't in this clone.
            // Line endings are set at the clone: files checked out under the machine's own setting would show as changed.
            Must(root, "clone", "--quiet", "-c", "core.autocrlf=false", "origin.git", "other");
            Configure(other);
            Must(other, "switch", "--quiet", "-c", "feature/2-elsewhere", "origin/main");
            Write(other, "two.md", "Work elsewhere.\n");
            Must(other, "add", "two.md"); Must(other, "commit", "--quiet", "-m", "Add two.md"); Must(other, "push", "--quiet", "-u", "origin", "feature/2-elsewhere");

            var before = git.LocalBranchesAsync(CancellationToken.None).GetAwaiter().GetResult();
            git.FetchAsync(CancellationToken.None).GetAwaiter().GetResult();
            git.SwitchTrackingAsync("feature/2-elsewhere", CancellationToken.None).GetAwaiter().GetResult();
            var fetched = Status();
            check(!before.Contains("feature/2-elsewhere") && fetched is { Branch: "feature/2-elsewhere", Upstream: "origin/feature/2-elsewhere", AheadOfUpstream: 0, BehindUpstream: 0, IsClean: true }
                && File.Exists(Path.Combine(work, "two.md")),
                "Branch switch, with real Git: a branch that is only on origin is fetched and checked out as a local branch tracking it, level with it");

            git.SwitchAsync("feature/1-here", CancellationToken.None).GetAwaiter().GetResult();
            check(Status() is { Branch: "feature/1-here", IsClean: true } && File.Exists(Path.Combine(work, "one.md")) && !File.Exists(Path.Combine(work, "two.md")),
                "Branch switch, with real Git: a switch to a local branch leaves a clean working tree holding that branch's files");

            // A commit pushed from the other clone: after a fetch and a switch, the branch is counted as behind.
            Write(other, "two.md", "Work elsewhere.\n\nMore.\n");
            Must(other, "commit", "--quiet", "-am", "More in two.md"); Must(other, "push", "--quiet", "origin", "feature/2-elsewhere");
            git.FetchAsync(CancellationToken.None).GetAwaiter().GetResult();
            git.SwitchAsync("feature/2-elsewhere", CancellationToken.None).GetAwaiter().GetResult();
            var behind = Status();
            check(behind is { Branch: "feature/2-elsewhere", AheadOfUpstream: 0, BehindUpstream: 1 } && behind.HasUpstream && UpstreamSync.HoldsPush(behind.BehindUpstream)
                && !File.ReadAllText(Path.Combine(work, "two.md")).Contains("More.", StringComparison.Ordinal),
                "Branch switch, with real Git: a switch pulls nothing, and a branch behind its copy on origin is counted so the message can say so");

            // A branch checked out in another worktree: the rule turns its Switch off, and Git would refuse it.
            Must(work, "worktree", "add", "--quiet", Path.Combine(root, "tree"), "feature/1-here");
            var elsewhere = BranchUpdate.OtherWorktreeBranches(git.WorktreeListAsync(CancellationToken.None).GetAwaiter().GetResult(), work);
            bool refused = false;
            try { git.SwitchAsync("feature/1-here", CancellationToken.None).GetAwaiter().GetResult(); }
            catch (CommandFailedException) { refused = true; }
            check(elsewhere.Contains("feature/1-here") && !elsewhere.Contains("feature/2-elsewhere") && refused && Status().Branch == "feature/2-elsewhere"
                && BranchSwitch.Block(isCurrent: false, clean: true, inOtherWorktree: elsewhere.Contains("feature/1-here")) == BranchSwitchBlock.InOtherWorktree,
                "Branch switch, with real Git: Git refuses a switch to a branch checked out in another worktree, and the rule turns that row's Switch off");

            // Tidy up's read (issue 175): a status alone counts against the last fetch, and with the fetch first it
            // counts origin's copy as it is now.
            Write(other, "two.md", "Work elsewhere.\n\nMore.\n\nAnd more.\n");
            Must(other, "commit", "--quiet", "-am", "Still more in two.md"); Must(other, "push", "--quiet", "origin", "feature/2-elsewhere");
            int stale = Status().BehindUpstream;
            var (fresh, fetchError) = git.StatusAfterFetchAsync(CancellationToken.None).GetAwaiter().GetResult();
            check(stale == 1 && fresh.BehindUpstream == 2 && fresh.Branch == "feature/2-elsewhere" && fetchError.Length == 0,
                "Status after a fetch, with real Git: a commit pushed since the last fetch isn't counted by a status alone, and is with the fetch first");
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
