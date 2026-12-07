using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Work carried on after a pull request is merged (issue 167): Tidy up ticks a branch only when its tip is what was
/// merged, a branch whose upstream is gone isn't reported as pushed, and Save and share and Submit say when the
/// branch's pull request is merged. With real Git, a branch is read before and after a commit made past the merge.
/// </summary>
public static partial class SelfTestRunner
{
    private static void MergedBranchChecks(Action<bool, string> check)
    {
        check(MergedBranch.State(hasMergedPullRequest: false, tipIsItsHead: false, commitsSince: null) == MergedBranchState.NotMerged
            && MergedBranch.State(true, tipIsItsHead: true, commitsSince: null) == MergedBranchState.Merged
            && MergedBranch.State(true, tipIsItsHead: false, commitsSince: 0) == MergedBranchState.Merged,
            "Merged branch: a branch is merged when its tip is the merged pull request's head, or it has no commit that head lacks");
        check(MergedBranch.State(true, false, commitsSince: 2) == MergedBranchState.CommitsSince && MergedBranch.State(true, false, commitsSince: null) == MergedBranchState.ChangedSince,
            "Merged branch: with commits since the merge, or a head that isn't in the clone to count from, the branch isn't called merged");
        check(MergedBranch.Ticked(MergedBranchState.Merged) && !MergedBranch.Ticked(MergedBranchState.CommitsSince) && !MergedBranch.Ticked(MergedBranchState.ChangedSince) && !MergedBranch.Ticked(MergedBranchState.NotMerged),
            "Merged branch: Tidy up ticks only a merged branch for deletion");

        check(MergedBranch.Work(latestIsMerged: false, tipIsItsHead: true, headIsAncestor: true, commitsSince: 0) == MergedWork.None
            && MergedBranch.Work(true, tipIsItsHead: true, headIsAncestor: true, commitsSince: 0) == MergedWork.NothingSince
            && MergedBranch.Work(true, tipIsItsHead: false, headIsAncestor: true, commitsSince: 3) == MergedWork.CommitsSince,
            "Merged branch: the checked-out branch with a merged pull request has nothing since at its head, and commits since past it");
        check(MergedBranch.Work(true, tipIsItsHead: false, headIsAncestor: false, commitsSince: null) == MergedWork.None
            && MergedBranch.Work(true, tipIsItsHead: false, headIsAncestor: false, commitsSince: 4) == MergedWork.None,
            "Merged branch: a branch that doesn't hold the merged head is new work under an old name, and nothing is said");
        check(MergedBranch.HoldsPush(MergedWork.NothingSince) && MergedBranch.HoldsPush(MergedWork.CommitsSince) && !MergedBranch.HoldsPush(MergedWork.None)
            && MergedBranch.HoldsCreate(MergedWork.NothingSince) && MergedBranch.HoldsCreate(MergedWork.CommitsSince) && !MergedBranch.HoldsCreate(MergedWork.None),
            "Merged branch: Push and Submit's form are held on a branch whose pull request is merged, and not otherwise");

        check(SaveShareRules.CanPush(onMain: false, hasUpstream: true, upstreamGone: true, aheadOfUpstream: 0, behindUpstream: 0, MergedWork.None)
            && !SaveShareRules.CanPush(false, hasUpstream: true, upstreamGone: false, aheadOfUpstream: 0, behindUpstream: 0, MergedWork.None)
            && SaveShareRules.CanPush(false, hasUpstream: true, upstreamGone: false, aheadOfUpstream: 1, behindUpstream: 0, MergedWork.None),
            "Merged branch: a branch whose upstream is gone can be pushed again, where one level with a live upstream can't");
        check(!SaveShareRules.CanPush(false, hasUpstream: true, upstreamGone: true, 0, 0, MergedWork.CommitsSince)
            && !SaveShareRules.CanPush(false, hasUpstream: true, upstreamGone: false, 2, 0, MergedWork.CommitsSince)
            && !SaveShareRules.CanPush(false, hasUpstream: false, upstreamGone: false, 0, 0, MergedWork.NothingSince),
            "Merged branch: Push is off on a branch whose pull request is merged, whatever its upstream");

        var gone = GitStatus.Parse("# branch.oid 1111111111111111111111111111111111111111\n# branch.head fix/7-dates\n# branch.upstream origin/fix/7-dates\n1 .M N... 100644 100644 100644 aaaa bbbb doc.md\n");
        var live = GitStatus.Parse("# branch.oid 1111111111111111111111111111111111111111\n# branch.head fix/7-dates\n# branch.upstream origin/fix/7-dates\n# branch.ab +2 -0\n");
        var none = GitStatus.Parse("# branch.oid 1111111111111111111111111111111111111111\n# branch.head fix/7-dates\n");
        check(gone is { HasUpstream: true, UpstreamGone: true, HasLiveUpstream: false, AheadOfUpstream: 0 } && live is { UpstreamGone: false, HasLiveUpstream: true, AheadOfUpstream: 2 }
            && none is { HasUpstream: false, UpstreamGone: false, HasLiveUpstream: false },
            "Merged branch: a status with branch.upstream and no branch.ab line is an upstream that is gone, not one that is level");
        check(Attention.SaveAndShare(gone, aheadOfMainWithoutUpstream: 3) == 4 && Attention.SaveAndShare(live, 3) == 2 && Attention.SaveAndShare(none, 3) == 3,
            "Merged branch: Save and share's badge counts the commits ahead of main when the upstream is gone, as with none yet");
        check(Attention.SaveAndShare(gone, 5, sinceMerge: 1) == 2 && Attention.SaveAndShare(live, 0, sinceMerge: 0) == 0,
            "Merged branch: on a branch whose pull request is merged the badge counts the commits made since");

        var parsed = GhJson.ParseList<GhPullRequest>("[{\"number\":12,\"headRefName\":\"fix/7-dates\",\"headRefOid\":\"2222222222222222222222222222222222222222\"},{\"number\":9,\"headRefName\":\"docs/9-guide\"}]");
        check(parsed.Count == 2 && parsed[0].HeadRefOid == "2222222222222222222222222222222222222222" && parsed[1].HeadRefOid.Length == 0,
            "Merged branch: gh's headRefOid is read for a merged pull request, and is empty when it isn't given");

        var recorder = new RecordingRunner();
        var git = new GitService(recorder, () => Path.GetTempPath());
        recorder.Respond = (exe, a) => a.Count > 0 && a[0] == "for-each-ref" ? RecordingRunner.Ok(exe, a, "fix/7-dates\t2222222222222222222222222222222222222222\nmain\t3333333333333333333333333333333333333333\n")
            : a.Count > 0 && a[0] == "rev-list" ? RecordingRunner.Ok(exe, a, "2\n") : null;
        var tips = git.BranchTipsAsync(CancellationToken.None).GetAwaiter().GetResult();
        int? counted = git.CommitsSinceAsync("2222", "refs/heads/fix/7-dates", CancellationToken.None).GetAwaiter().GetResult();
        bool ancestor = git.IsAncestorAsync("2222", "HEAD", CancellationToken.None).GetAwaiter().GetResult();
        check(tips.Count == 2 && tips["fix/7-dates"] == "2222222222222222222222222222222222222222" && counted == 2 && ancestor
            && recorder.Calls.Select(c => string.Join(" ", c.Arguments)).SequenceEqual([
                "for-each-ref --format=%(refname:short)%09%(objectname) refs/heads", "rev-list --count 2222..refs/heads/fix/7-dates", "merge-base --is-ancestor 2222 HEAD"]),
            "Merged branch: the tips are read with git for-each-ref, the commits since with git rev-list, and the history with git merge-base");
        recorder.Respond = (exe, a) => RecordingRunner.Fail(exe, a, "fatal: bad object");
        check(git.CommitsSinceAsync("4444", "HEAD", CancellationToken.None).GetAwaiter().GetResult() is null && !git.IsAncestorAsync("4444", "HEAD", CancellationToken.None).GetAwaiter().GetResult()
            && git.TipAsync("HEAD", CancellationToken.None).GetAwaiter().GetResult().Length == 0,
            "Merged branch: a commit that isn't in the clone gives no count, and isn't an ancestor");

        var since = string.Format(Strings.Work_MergedSince, 12, 2);
        var nothing = string.Format(Strings.Work_MergedNothing, 12, "main");
        check(since.Contains("#12", StringComparison.Ordinal) && since.Contains('2') && since.Contains(Strings.StartWork_Title, StringComparison.Ordinal) && since.Contains(Strings.Tidy_Title, StringComparison.Ordinal) && since.Contains("git cherry-pick", StringComparison.Ordinal)
            && nothing.Contains("#12", StringComparison.Ordinal) && nothing.Contains("main", StringComparison.Ordinal) && nothing.Contains(Strings.Tidy_Title, StringComparison.Ordinal),
            "Merged branch: the notice names the pull request, counts the commits since, and names Tidy up and Start work");
        check(string.Format(Strings.Tidy_MergedSince, 2) == "merged, 2 commit(s) since" && Strings.Tidy_MergedChanged.StartsWith(Strings.Tidy_Merged, StringComparison.Ordinal)
            && string.Format(Strings.Save_PushUpstreamGone, "origin/fix/7-dates").Contains("origin/fix/7-dates", StringComparison.Ordinal)
            && !string.Format(Strings.Save_PushUpstreamGone, "origin/fix/7-dates").Contains("Everything is pushed", StringComparison.Ordinal)
            && string.Format(Strings.Save_PushMergedSince, 2).Contains('2'),
            "Merged branch: Tidy up's tag counts the commits since, and Save and share's line for an upstream that is gone doesn't say everything is pushed");

        RealGitMergedBranchCheck(check);
    }

    /// <summary>
    /// With real Git and a local bare repository as origin: a pushed branch stands for one whose pull request was
    /// merged, with its pushed tip as the head that was merged. It is read as it stands, with a commit made since,
    /// after origin's copy is deleted and pruned, and as a new branch under the same name.
    /// </summary>
    private static void RealGitMergedBranchCheck(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-merged-" + Guid.NewGuid().ToString("N")[..8]);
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
            GitStatus Status() => git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult();
            static GhPullRequest Merged(int number, string head, string oid) => new() { Number = number, HeadRefName = head, HeadRefOid = oid, State = "MERGED" };
            Dictionary<string, MergedBranchInfo> Read(params GhPullRequest[] merged)
                => MergedBranchReader.ReadAsync(git, merged, git.LocalBranchesAsync(CancellationToken.None).GetAwaiter().GetResult(), CancellationToken.None).GetAwaiter().GetResult();
            MergedWorkInfo Work(GhPullRequest? latest) => MergedBranchReader.WorkAsync(git, latest, CancellationToken.None).GetAwaiter().GetResult();

            Must(root, "init", "--quiet", "--bare", "-b", "main", "origin.git");
            Must(root, "clone", "--quiet", "origin.git", "work");
            // An empty clone's first branch follows init.defaultBranch, which may not be main on every machine.
            Must(work, "symbolic-ref", "HEAD", "refs/heads/main");
            foreach (var (key, value) in new[] { ("user.name", "Self test"), ("user.email", "self-test@example.com"), ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("core.hooksPath", ".no-hooks") })
                Must(work, "config", key, value);
            Write("doc.md", "Base.\n");
            Must(work, "add", "doc.md"); Must(work, "commit", "--quiet", "-m", "Base"); Must(work, "push", "--quiet", "-u", "origin", "main");
            Must(work, "switch", "--quiet", "-c", "feature/1-done", "main");
            Write("one.md", "Work.\n");
            Must(work, "add", "one.md"); Must(work, "commit", "--quiet", "-m", "Add one.md"); Must(work, "push", "--quiet", "-u", "origin", "feature/1-done");
            var head = git.TipAsync("HEAD", CancellationToken.None).GetAwaiter().GetResult();
            var pr = Merged(12, "feature/1-done", head);
            const string elsewhere = "0123456789abcdef0123456789abcdef01234567";

            var asMerged = Read(pr);
            check(head.Length == 40 && asMerged.Count == 1 && asMerged["feature/1-done"] is { State: MergedBranchState.Merged, PullRequest: 12 }
                && Work(pr) is { Work: MergedWork.NothingSince, PullRequest: 12, Since: 0 } && Work(null).Work == MergedWork.None
                && Work(new GhPullRequest { Number = 12, HeadRefName = "feature/1-done", HeadRefOid = head, State = "OPEN" }).Work == MergedWork.None,
                "Merged branch, with real Git: a branch whose tip is the merged head is merged, with nothing since; an open pull request says nothing");

            // Work carries on after the merge: one more commit on the branch.
            Write("one.md", "Work.\n\nMore work.\n");
            Must(work, "commit", "--quiet", "-am", "More in one.md");
            var carried = Read(pr);
            check(carried["feature/1-done"] is { State: MergedBranchState.CommitsSince, Since: 1 } && !MergedBranch.Ticked(carried["feature/1-done"].State)
                && Work(pr) is { Work: MergedWork.CommitsSince, PullRequest: 12, Since: 1 },
                "Merged branch, with real Git: a commit made since the merge is counted, and the branch isn't ticked for deletion");
            check(Read(Merged(12, "feature/1-done", elsewhere))["feature/1-done"] is { State: MergedBranchState.ChangedSince, Since: null }
                && Work(Merged(12, "feature/1-done", elsewhere)).Work == MergedWork.None,
                "Merged branch, with real Git: a merged head that isn't in the clone leaves the branch unticked, and says nothing on Save and share");
            // An older pull request from the same branch name whose head is the tip still makes it merged.
            var tip = git.TipAsync("HEAD", CancellationToken.None).GetAwaiter().GetResult();
            check(Read(Merged(15, "feature/1-done", elsewhere), Merged(14, "feature/1-done", tip))["feature/1-done"] is { State: MergedBranchState.Merged, PullRequest: 14 },
                "Merged branch, with real Git: a branch is merged when its tip is the head of any merged pull request that names it");

            // The merge deleted the branch on GitHub, and a prune forgot it here: the upstream is gone, not level.
            Must(work, "push", "--quiet", "origin", "--delete", "feature/1-done");
            Must(work, "fetch", "--quiet", "--prune");
            var status = Status();
            // On another thread: this one awaits without ConfigureAwait(false), and would wait on the thread that waits for it.
            int ahead = Task.Run(() => AttentionCounter.AheadWithoutUpstreamAsync(git, status, "main", CancellationToken.None)).GetAwaiter().GetResult();
            check(status is { Branch: "feature/1-done", Upstream: "origin/feature/1-done", UpstreamGone: true, AheadOfUpstream: 0, IsClean: true } && ahead == 2
                && Attention.SaveAndShare(status, ahead) == 2 && Attention.SaveAndShare(status, ahead, Work(pr).Since) == 1,
                "Merged branch, with real Git: after the branch is deleted on origin and pruned its upstream is gone, and the badge counts the commit made since the merge");
            check(!SaveShareRules.CanPush(false, status.HasUpstream, status.UpstreamGone, status.AheadOfUpstream, status.BehindUpstream, Work(pr).Work)
                && SaveShareRules.CanPush(false, status.HasUpstream, status.UpstreamGone, status.AheadOfUpstream, status.BehindUpstream, MergedWork.None),
                "Merged branch, with real Git: Push is off on the merged branch, and on for a branch whose upstream is gone with no merged pull request");

            // The name used again: a new branch from main doesn't hold the merged head.
            Must(work, "switch", "--quiet", "main");
            Must(work, "branch", "--quiet", "-D", "feature/1-done");
            Must(work, "switch", "--quiet", "-c", "feature/1-done", "main");
            Write("again.md", "New work.\n");
            Must(work, "add", "again.md"); Must(work, "commit", "--quiet", "-m", "Add again.md");
            var reused = Read(pr);
            check(Work(pr).Work == MergedWork.None && reused["feature/1-done"].State == MergedBranchState.CommitsSince && !MergedBranch.Ticked(reused["feature/1-done"].State),
                "Merged branch, with real Git: a new branch under a merged pull request's name isn't ticked on Tidy up, and Save and share says nothing");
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
