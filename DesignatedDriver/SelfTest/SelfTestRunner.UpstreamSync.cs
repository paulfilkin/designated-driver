using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// A branch against its own copy on GitHub (issue 165): the rules, Save and share's Push and Pull, what the updater
/// runs for a branch that is behind or has diverged, the lines it reports, and the same with real Git against a local
/// bare repository, where a second clone stands in for a push made on GitHub.
/// </summary>
public static partial class SelfTestRunner
{
    private static void UpstreamSyncChecks(Action<bool, string> check)
    {
        check(UpstreamSync.State(0, 0) == UpstreamState.Level && UpstreamSync.State(2, 0) == UpstreamState.Ahead
            && UpstreamSync.State(0, 3) == UpstreamState.Behind && UpstreamSync.State(1, 1) == UpstreamState.Diverged,
            "Branch and GitHub: level, ahead, behind and diverged are told apart from the two counts");
        check(UpstreamSync.HoldsPush(1) && !UpstreamSync.HoldsPush(0),
            "Branch and GitHub: a push waits while GitHub's copy has commits the branch lacks");
        check(UpstreamSync.FastForwards(0, 2) && !UpstreamSync.FastForwards(1, 2) && !UpstreamSync.FastForwards(0, 0) && !UpstreamSync.FastForwards(3, 0),
            "Branch and GitHub: only a branch that is behind and has no commits of its own is fast-forwarded");
        check(UpstreamSync.LeftAlone(1, 1) && !UpstreamSync.LeftAlone(0, 1) && !UpstreamSync.LeftAlone(1, 0) && !UpstreamSync.LeftAlone(0, 0),
            "Branch and GitHub: only a diverged branch is left alone by the updater");
        check(UpstreamSync.PullsAfterUpdate(checkedOutHere: true, clean: true, ahead: 0, behind: 1)
            && !UpstreamSync.PullsAfterUpdate(checkedOutHere: false, clean: true, 0, 1) && !UpstreamSync.PullsAfterUpdate(true, clean: false, 0, 1)
            && !UpstreamSync.PullsAfterUpdate(true, true, ahead: 1, behind: 1) && !UpstreamSync.PullsAfterUpdate(true, true, 0, behind: 0),
            "Branch and GitHub: Review pulls after its update only where the branch is checked out here, clean and has no commits of its own");
        check(UpstreamSync.SaysNotPulled(true, clean: false, 0, 1) && UpstreamSync.SaysNotPulled(true, true, ahead: 1, behind: 1)
            && !UpstreamSync.SaysNotPulled(true, true, 0, 1) && !UpstreamSync.SaysNotPulled(checkedOutHere: false, true, 0, 1) && !UpstreamSync.SaysNotPulled(true, true, 0, 0),
            "Branch and GitHub: Review says the branch wasn't pulled when it is checked out here, behind, and has changes or commits of its own");

        // Save and share
        check(!SaveShareRules.CanPush(onMain: false, hasUpstream: true, aheadOfUpstream: 1, behindUpstream: 1) && !SaveShareRules.CanPush(false, true, aheadOfUpstream: 0, behindUpstream: 2)
            && SaveShareRules.CanPush(false, hasUpstream: false, aheadOfUpstream: 0, behindUpstream: 0),
            "Save and share: Push is off while GitHub's copy of the branch has commits it lacks, with or without commits waiting");
        check(SaveShareRules.ShowsPull(onMain: false, hasUpstream: true, behindUpstream: 1) && !SaveShareRules.ShowsPull(false, true, behindUpstream: 0)
            && !SaveShareRules.ShowsPull(onMain: true, true, 3) && !SaveShareRules.ShowsPull(false, hasUpstream: false, 0),
            "Save and share: the pull is offered on a branch behind its copy on GitHub, and not on the default branch or one that is level or not pushed yet");
        check(SaveShareRules.CanPull(showsPull: true, clean: true, merging: false) && !SaveShareRules.CanPull(true, clean: false, false)
            && !SaveShareRules.CanPull(true, true, merging: true) && !SaveShareRules.CanPull(showsPull: false, true, false),
            "Save and share: Pull from GitHub is off with uncommitted changes or during a merge");
        var behind = GitStatus.Parse("# branch.head fix/7-dates\n# branch.upstream origin/fix/7-dates\n# branch.ab +1 -2\n");
        check(behind is { AheadOfUpstream: 1, BehindUpstream: 2, Upstream: "origin/fix/7-dates" }
            && !SaveShareRules.CanPush(false, behind.HasUpstream, behind.AheadOfUpstream, behind.BehindUpstream)
            && SaveShareRules.CanPull(SaveShareRules.ShowsPull(false, behind.HasUpstream, behind.BehindUpstream), behind.IsClean, merging: false),
            "Save and share: a git status that is 1 ahead and 2 behind turns Push off and Pull from GitHub on");
        check(string.Format(Strings.Save_PushBehind, 2, "origin/fix/7-dates").Contains("2 commit(s) on origin/fix/7-dates", StringComparison.Ordinal)
            && Strings.Save_PushBehindWhy.Contains("pulled", StringComparison.Ordinal) && Strings.Save_PullDirty.Contains("Commit", StringComparison.Ordinal)
            && Strings.Save_PushBehindRefused.Contains(Strings.Save_PullButton, StringComparison.Ordinal) && Strings.Submit_BehindGitHub.Contains(Strings.Save_PullButton, StringComparison.Ordinal)
            && Strings.Submit_BehindGitHub.Contains("Save and share", StringComparison.Ordinal) && Strings.Save_PullConflict.Contains("Fix a problem", StringComparison.Ordinal),
            "Save and share: the lines count the commits and name the branch's copy on GitHub, the pull, and Fix a problem after a conflict");
        check(Strings.Review_DidUpdateBranchNotPulled.Contains(Strings.Save_PullButton, StringComparison.Ordinal) && Strings.Review_DidUpdateBranchNotPulled.Contains("Save and share", StringComparison.Ordinal)
            && Strings.Review_DidUpdateBranchPulled.Contains("pulled here", StringComparison.Ordinal),
            "Review: after its update the announcement says the branch was pulled here, or that it wasn't and where the pull is");

        // The commands
        var recorder = new RecordingRunner();
        var git = new GitService(recorder, () => Path.GetTempPath());
        recorder.Respond = (exe, a) => a.Count > 0 && a[0] == "rev-list" ? RecordingRunner.Ok(exe, a, "1\t2\n") : null;
        var counted = git.UpstreamDistanceAsync("fix/7-dates", CancellationToken.None).GetAwaiter().GetResult();
        git.FastForwardToOriginAsync("fix/7-dates", CancellationToken.None).GetAwaiter().GetResult();
        git.MergeUpstreamAsync("origin/fix/7-dates", CancellationToken.None).GetAwaiter().GetResult();
        check(counted is { Ahead: 1, Behind: 2 } && recorder.Calls.Select(c => string.Join(" ", c.Arguments)).SequenceEqual([
                "rev-list --left-right --count refs/heads/fix/7-dates...refs/remotes/origin/fix/7-dates",
                "merge --ff-only origin/fix/7-dates", "merge origin/fix/7-dates"])
            && recorder.Calls.All(c => c.Executable == "git"),
            "Branch and GitHub: the branch is counted with git rev-list, fast-forwarded with git merge --ff-only, and pulled with git merge, never git pull");
        recorder.Respond = (exe, a) => RecordingRunner.Fail(exe, a, "fatal: bad revision");
        check(git.UpstreamDistanceAsync("fix/8-new", CancellationToken.None).GetAwaiter().GetResult() is { Ahead: 0, Behind: 0 },
            "Branch and GitHub: a branch with no copy on GitHub counts as level");

        // The updater: one branch behind its copy on GitHub, one diverged from it, one level with it.
        recorder = new RecordingRunner();
        recorder.Respond = (exe, a) =>
        {
            if (a.Count > 0 && a[0] == "rev-list")
                return RecordingRunner.Ok(exe, a, a[^1].Contains("feature/behind", StringComparison.Ordinal) ? "0\t2\n" : a[^1].Contains("feature/diverged", StringComparison.Ordinal) ? "1\t3\n" : "0\t0\n");
            return null;
        };
        git = new GitService(recorder, () => Path.GetTempPath());
        var results = new BranchUpdater(git).UpdateAsync(["feature/behind", "feature/diverged", "feature/level"], "main", CancellationToken.None).GetAwaiter().GetResult();
        var commands = recorder.Calls.Select(c => string.Join(" ", c.Arguments)).ToList();
        static string Count(string branch) => $"rev-list --left-right --count refs/heads/{branch}...refs/remotes/origin/{branch}";
        check(commands.SequenceEqual([
                Count("feature/behind"), "switch feature/behind", "merge --ff-only origin/feature/behind", "merge origin/main", "push -u origin feature/behind",
                Count("feature/diverged"),
                Count("feature/level"), "switch feature/level", "merge origin/main", "push -u origin feature/level",
                "switch main"]),
            "Update branches: a branch behind its copy on GitHub is fast-forwarded before main is merged in, and a diverged one is not switched to or changed");
        check(results.Select(r => r.Outcome).SequenceEqual([BranchUpdateOutcome.Updated, BranchUpdateOutcome.Diverged, BranchUpdateOutcome.Updated])
            && results[0].Distance is { Ahead: 0, Behind: 2 } && results[1].Distance is { Ahead: 1, Behind: 3 } && results[2].Distance is null,
            "Update branches: a diverged branch is reported as left alone, with the counts, and the others carry on");
        var behindLine = BranchUpdater.Describe(results[0], "main");
        var divergedLine = BranchUpdater.Describe(results[1], "main");
        check(behindLine.StartsWith(string.Format(Strings.Tidy_UpdatedBranch, "feature/behind", "main"), StringComparison.Ordinal) && behindLine.EndsWith(string.Format(Strings.Tidy_UpdatePickedUp, 2), StringComparison.Ordinal)
            && divergedLine.Contains("feature/diverged: left as it was", StringComparison.Ordinal) && divergedLine.Contains("1 commit(s)", StringComparison.Ordinal) && divergedLine.Contains("has 3", StringComparison.Ordinal)
            && divergedLine.Contains(Strings.Save_PullButton, StringComparison.Ordinal) && !divergedLine.Contains("picked up", StringComparison.Ordinal)
            && BranchUpdater.Describe(results[2], "main") == string.Format(Strings.Tidy_UpdatedBranch, "feature/level", "main"),
            "Update branches: the result says when commits were picked up from GitHub first, and why a diverged branch was left, with where the pull is");

        RealGitUpstreamCheck(check);
    }

    /// <summary>
    /// With real Git and a local bare repository as origin; nothing leaves the machine. A second clone merges main
    /// into each branch and pushes, as Review's update does on GitHub, so the first clone's branches fall behind.
    /// </summary>
    private static void RealGitUpstreamCheck(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-upstream-" + Guid.NewGuid().ToString("N")[..8]);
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
            string Head(string rev) => git.RunAsync(CancellationToken.None, "rev-parse", rev).GetAwaiter().GetResult().StandardOutput.Trim();
            bool Contains(string rev, string ancestor) => git.RunAsync(CancellationToken.None, "merge-base", "--is-ancestor", ancestor, rev).GetAwaiter().GetResult().Succeeded;

            Must(root, "init", "--quiet", "--bare", "-b", "main", "origin.git");
            Must(root, "clone", "--quiet", "origin.git", "work");
            // An empty clone's first branch follows init.defaultBranch, which may not be main on every machine.
            Must(work, "symbolic-ref", "HEAD", "refs/heads/main");
            Configure(work);

            Write(work, "doc.md", "Base.\n");
            Must(work, "add", "doc.md"); Must(work, "commit", "--quiet", "-m", "Base"); Must(work, "push", "--quiet", "-u", "origin", "main");
            // Three branches, each with a file of its own, all pushed.
            foreach (var (branch, file) in new[] { ("feature/1-behind", "one.md"), ("feature/2-diverged", "two.md"), ("feature/3-pull", "three.md") })
            {
                Must(work, "switch", "--quiet", "-c", branch, "main");
                Write(work, file, "Work.\n");
                Must(work, "add", file); Must(work, "commit", "--quiet", "-m", $"Add {file}"); Must(work, "push", "--quiet", "-u", "origin", branch);
            }
            Must(work, "switch", "--quiet", "main");
            Write(work, "doc.md", "Base.\n\nMore on main.\n");
            Must(work, "commit", "--quiet", "-am", "More on main"); Must(work, "push", "--quiet", "origin", "main");

            // The other clone brings main into each branch and pushes, as gh pr update-branch does on GitHub.
            // Line endings are set at the clone: files checked out under the machine's own setting would show as changed.
            Must(root, "clone", "--quiet", "-c", "core.autocrlf=false", "origin.git", "other");
            Configure(other);
            foreach (var branch in new[] { "feature/1-behind", "feature/2-diverged", "feature/3-pull" })
            {
                Must(other, "switch", "--quiet", branch);
                Must(other, "merge", "--quiet", "--no-edit", "origin/main");
                Must(other, "push", "--quiet", "origin", branch);
            }
            // Here, two of the branches get a commit of their own, so they diverge from their copies on origin.
            foreach (var (branch, file) in new[] { ("feature/2-diverged", "two.md"), ("feature/3-pull", "three.md") })
            {
                Must(work, "switch", "--quiet", branch);
                Write(work, file, "Work.\n\nMore work.\n");
                Must(work, "commit", "--quiet", "-am", $"More in {file}");
            }
            Must(work, "switch", "--quiet", "main");
            Must(work, "fetch", "--quiet");

            var behind = git.UpstreamDistanceAsync("feature/1-behind", CancellationToken.None).GetAwaiter().GetResult();
            var diverged = git.UpstreamDistanceAsync("feature/2-diverged", CancellationToken.None).GetAwaiter().GetResult();
            check(behind is { Ahead: 0, Behind: 2 } && diverged is { Ahead: 1, Behind: 2 }
                && git.UpstreamDistanceAsync("feature/9-none", CancellationToken.None).GetAwaiter().GetResult() is { Ahead: 0, Behind: 0 },
                "Branch and GitHub, with real Git: a branch updated on origin is counted as behind, one with a commit of its own as diverged, and one that doesn't exist as level");

            var divergedBefore = Head("refs/heads/feature/2-diverged");
            var divergedOnOrigin = Head("origin/feature/2-diverged");
            var results = new BranchUpdater(git).UpdateAsync(["feature/1-behind", "feature/2-diverged"], "main", CancellationToken.None).GetAwaiter().GetResult();
            Must(work, "fetch", "--quiet");
            check(results.Count == 2 && results[0] is { Outcome: BranchUpdateOutcome.Updated, Distance: { Ahead: 0, Behind: 2 } }
                && Head("refs/heads/feature/1-behind") == Head("origin/feature/1-behind") && Contains("origin/feature/1-behind", "origin/main")
                && git.UpstreamDistanceAsync("feature/1-behind", CancellationToken.None).GetAwaiter().GetResult() is { Ahead: 0, Behind: 0 },
                "Branch and GitHub, with real Git: the updater fast-forwards a branch that is behind its copy on origin, and it ends level with it and holding main");
            check(results.Count == 2 && results[1] is { Outcome: BranchUpdateOutcome.Diverged, Distance: { Ahead: 1, Behind: 2 } }
                && Head("refs/heads/feature/2-diverged") == divergedBefore && Head("origin/feature/2-diverged") == divergedOnOrigin
                && git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult() is { Branch: "main", IsClean: true },
                "Branch and GitHub, with real Git: the updater leaves a diverged branch and its copy on origin exactly as they were, and ends on a clean main");

            // Save and share on the third branch: the push is refused as it stands, and goes through after the pull.
            Must(work, "switch", "--quiet", "feature/3-pull");
            var status = git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            bool refused = false;
            try { git.PushAsync("feature/3-pull", setUpstream: false, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (CommandFailedException) { refused = true; }
            check(status is { AheadOfUpstream: 1, BehindUpstream: 2, Upstream: "origin/feature/3-pull" } && refused
                && !SaveShareRules.CanPush(false, status.HasUpstream, status.AheadOfUpstream, status.BehindUpstream)
                && SaveShareRules.CanPull(SaveShareRules.ShowsPull(false, status.HasUpstream, status.BehindUpstream), status.IsClean, merging: false),
                "Branch and GitHub, with real Git: Git refuses the push from a branch behind its copy on origin, and the rules turn Push off and the pull on");
            git.MergeUpstreamAsync(status.Upstream, CancellationToken.None).GetAwaiter().GetResult();
            var merged = git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            bool canPushNow = SaveShareRules.CanPush(false, merged.HasUpstream, merged.AheadOfUpstream, merged.BehindUpstream);
            git.PushAsync("feature/3-pull", setUpstream: false, CancellationToken.None).GetAwaiter().GetResult();
            Must(work, "fetch", "--quiet");
            check(merged is { BehindUpstream: 0, IsClean: true } && merged.AheadOfUpstream > 0 && canPushNow
                && Head("refs/heads/feature/3-pull") == Head("origin/feature/3-pull") && Contains("origin/feature/3-pull", "origin/main")
                && File.ReadAllText(Path.Combine(work, "three.md")).Contains("More work.", StringComparison.Ordinal),
                "Branch and GitHub, with real Git: the pull merges origin's commits into the branch with its own commit kept, and the push then goes through");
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
