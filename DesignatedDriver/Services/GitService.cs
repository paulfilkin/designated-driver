using System.IO;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>Thrown when a git or gh command fails; the message is what the command said.</summary>
public sealed class CommandFailedException(CommandResult result) : Exception(result.Message)
{
    public CommandResult Result { get; } = result;
}

/// <summary>The git commands behind the workflow screens and the scan, run in the repository folder.</summary>
public sealed partial class GitService(ICommandRunner runner, Func<string> repositoryFolder)
{
    private string Folder => repositoryFolder();

    public Task<CommandResult> RunAsync(CancellationToken ct, params string[] args)
        => runner.RunAsync("git", args, Folder, null, ct);

    /// <summary>The same command in another folder, for the scan of a clone that isn't the current repository.</summary>
    public Task<CommandResult> RunInAsync(string folder, CancellationToken ct, params string[] args)
        => runner.RunAsync("git", args, folder, null, ct);

    private async Task<CommandResult> MustAsync(CancellationToken ct, params string[] args)
    {
        var r = await RunAsync(ct, args).ConfigureAwait(false);
        return r.Succeeded ? r : throw new CommandFailedException(r);
    }

    public async Task<string> VersionAsync(CancellationToken ct)
    {
        var r = await runner.RunAsync("git", ["--version"], null, null, ct).ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim() : "";
    }

    /// <summary>The repository root, or null when the folder isn't inside a Git repository.</summary>
    public async Task<string?> RepositoryRootAsync(string folder, CancellationToken ct)
    {
        if (!Directory.Exists(folder)) return null;
        var r = await runner.RunAsync("git", ["rev-parse", "--show-toplevel"], folder, null, ct).ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim().Replace('/', '\\') : null;
    }

    public async Task<GitStatus> StatusAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, "status", "--porcelain=v2", "--branch").ConfigureAwait(false);
        return GitStatus.Parse(r.StandardOutput);
    }

    public Task FetchAsync(CancellationToken ct) => MustAsync(ct, "fetch");

    /// <summary>
    /// Fetches, then reads the status, so its counts against the upstream are of GitHub's copy as it is now (issue
    /// 175). A fetch that fails is returned as its message, and the status is still read from what the clone has.
    /// </summary>
    public async Task<(GitStatus Status, string FetchError)> StatusAfterFetchAsync(CancellationToken ct)
    {
        string error = "";
        try { await FetchAsync(ct).ConfigureAwait(false); }
        catch (CommandFailedException ex) { error = ex.Message; }
        return (await StatusAsync(ct).ConfigureAwait(false), error);
    }

    public Task PruneAsync(CancellationToken ct) => MustAsync(ct, "fetch", "--prune");

    /// <summary>Commits on HEAD that origin/main lacks, and the other way round. Call FetchAsync first.</summary>
    public async Task<AheadBehind> AheadBehindAsync(string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-list", "--left-right", "--count", $"HEAD...origin/{defaultBranch}").ConfigureAwait(false);
        return r.Succeeded ? AheadBehind.Parse(r.StandardOutput) : new AheadBehind(0, 0);
    }

    /// <summary>
    /// The commits the local default branch has that origin's copy lacks, counted from any branch (issue 164). Nought
    /// when either can't be read, such as a repository with no origin yet. It needs no fetch: a commit that is only
    /// on the local branch is not on origin's, however old the local copy of origin's is.
    /// </summary>
    public async Task<int> DefaultBranchAheadAsync(string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-list", "--count", $"origin/{defaultBranch}..refs/heads/{defaultBranch}").ConfigureAwait(false);
        return r.Succeeded && int.TryParse(r.StandardOutput.Trim(), out var n) ? n : 0;
    }

    /// <summary>
    /// A local branch against its own copy on origin (issue 165): the commits it has that origin's lacks, and the
    /// other way round. Level when either can't be read, such as a branch never pushed. Call FetchAsync first.
    /// </summary>
    public async Task<AheadBehind> UpstreamDistanceAsync(string branch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-list", "--left-right", "--count", $"refs/heads/{branch}...refs/remotes/origin/{branch}").ConfigureAwait(false);
        return r.Succeeded ? AheadBehind.Parse(r.StandardOutput) : new AheadBehind(0, 0);
    }

    /// <summary>Brings the checked-out branch level with origin's copy, and fails rather than merge when it has commits of its own.</summary>
    public Task FastForwardToOriginAsync(string branch, CancellationToken ct) => MustAsync(ct, "merge", "--ff-only", $"origin/{branch}");

    /// <summary>
    /// Save and share's pull (issue 165): merges the branch's upstream, as git status names it, into the checked-out
    /// branch. A fast-forward when the branch has no commits of its own, a merge commit otherwise; never a rebase.
    /// </summary>
    public Task MergeUpstreamAsync(string upstream, CancellationToken ct) => MustAsync(ct, "merge", upstream);

    public Task SwitchAsync(string branch, CancellationToken ct) => MustAsync(ct, "switch", branch);

    /// <summary>
    /// Tidy up's Fetch and switch (issue 166): a new local branch made from origin's copy and tracking it, for a
    /// branch that isn't in this clone. The caller fetches first.
    /// </summary>
    public Task SwitchTrackingAsync(string branch, CancellationToken ct) => MustAsync(ct, "switch", "-c", branch, "--track", $"origin/{branch}");

    /// <summary>
    /// Brings the checked-out default branch level with origin's by a fast-forward only (issue 176). Both switches
    /// are given so that neither pull.ff nor pull.rebase on the machine changes what happens: never a merge commit,
    /// never a rebase. Returns nought when the pull went through, or the count of commits the local branch has that
    /// origin's lacks when Git refuses for them. Any other failure throws.
    /// </summary>
    public async Task<int> PullDefaultBranchAsync(string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "pull", "--ff-only", "--no-rebase").ConfigureAwait(false);
        if (r.Succeeded) return 0;
        int ahead = await DefaultBranchAheadAsync(defaultBranch, ct).ConfigureAwait(false);
        return ahead > 0 ? ahead : throw new CommandFailedException(r);
    }

    /// <summary>
    /// Brings origin's copy of the checked-out branch in after GitHub has updated it (issue 176): a fetch, then a
    /// merge of origin's copy. A fast-forward when the branch has no commits origin lacks, a merge commit otherwise;
    /// never a rebase, whatever git pull is set to do on the machine.
    /// </summary>
    public async Task PullBranchAsync(string branch, CancellationToken ct)
    {
        await FetchAsync(ct).ConfigureAwait(false);
        await MergeUpstreamAsync($"origin/{branch}", ct).ConfigureAwait(false);
    }

    public Task CreateBranchAsync(string branch, CancellationToken ct) => MustAsync(ct, "switch", "-c", branch);

    /// <summary>git branch -f: puts a branch that isn't checked out back to match origin's copy.</summary>
    public Task ResetBranchToOriginAsync(string branch, CancellationToken ct) => MustAsync(ct, "branch", "-f", branch, $"origin/{branch}");

    /// <summary>
    /// Fix a problem's move (issue 157): a new branch from HEAD, which takes uncommitted changes and unpushed commits
    /// with it, then, when commits moved, the default branch put back to match origin's.
    /// </summary>
    public async Task MoveToNewBranchAsync(string branch, string defaultBranch, bool resetDefault, CancellationToken ct)
    {
        await CreateBranchAsync(branch, ct).ConfigureAwait(false);
        if (resetDefault) await ResetBranchToOriginAsync(defaultBranch, ct).ConfigureAwait(false);
    }

    public async Task<bool> IsValidBranchNameAsync(string branch, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch)) return false;
        var r = await RunAsync(ct, "check-ref-format", "--branch", branch).ConfigureAwait(false);
        return r.Succeeded;
    }

    public async Task<bool> LocalBranchExistsAsync(string branch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-parse", "--verify", "--quiet", $"refs/heads/{branch}").ConfigureAwait(false);
        return r.Succeeded;
    }

    public Task AddAllAsync(CancellationToken ct) => MustAsync(ct, "add", "-A");

    /// <summary>Commits with the message passed through a file, never on the command line.</summary>
    public async Task CommitAsync(string message, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-commit-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(file, message, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            await MustAsync(ct, "commit", "-F", file).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    public Task PushAsync(string branch, bool setUpstream, CancellationToken ct)
        => setUpstream ? MustAsync(ct, "push", "-u", "origin", branch) : MustAsync(ct, "push");

    public async Task<List<string>> LocalBranchesAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, "branch", "--format=%(refname:short)").ConfigureAwait(false);
        return r.StandardOutput.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
    }

    /// <summary>Every local branch with the commit at its tip.</summary>
    public async Task<Dictionary<string, string>> BranchTipsAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, "for-each-ref", "--format=%(refname:short)%09%(objectname)", "refs/heads").ConfigureAwait(false);
        var tips = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in r.StandardOutput.Split('\n'))
        {
            var parts = line.Trim().Split('\t');
            if (parts.Length == 2 && parts[0].Length > 0) tips[parts[0]] = parts[1];
        }
        return tips;
    }

    /// <summary>The commit a revision names, or empty when it can't be read.</summary>
    public async Task<string> TipAsync(string revision, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-parse", "--verify", "--quiet", revision).ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim() : "";
    }

    /// <summary>
    /// How many commits a revision has that a commit lacks, or null when the commit isn't in this clone to count
    /// from. For a merged pull request's head, the commits made on its branch since (issue 167).
    /// </summary>
    public async Task<int?> CommitsSinceAsync(string commit, string revision, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-list", "--count", $"{commit}..{revision}").ConfigureAwait(false);
        return r.Succeeded && int.TryParse(r.StandardOutput.Trim(), out var n) ? n : null;
    }

    /// <summary>Whether a commit is in a revision's history; false too when the commit isn't in this clone.</summary>
    public async Task<bool> IsAncestorAsync(string commit, string revision, CancellationToken ct)
    {
        var r = await RunAsync(ct, "merge-base", "--is-ancestor", commit, revision).ConfigureAwait(false);
        return r.Succeeded;
    }

    /// <summary>git branch -D: squash merging makes Git think the branch wasn't merged, so -d would refuse.</summary>
    public Task DeleteBranchAsync(string branch, CancellationToken ct) => MustAsync(ct, "branch", "-D", branch);

    public async Task<string> DiffAsync(string? path, CancellationToken ct)
    {
        var args = new List<string> { "diff", "HEAD", "--no-color" };
        if (path is not null) { args.Add("--"); args.Add(path); }
        var r = await RunAsync(ct, args.ToArray()).ConfigureAwait(false);
        return r.StandardOutput;
    }

    public Task<string> OriginUrlAsync(CancellationToken ct) => OriginUrlInAsync(Folder, ct);

    public async Task<string> OriginUrlInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "remote", "get-url", "origin").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim() : "";
    }

    /// <summary>Subjects of the commits on this branch that origin/main lacks, oldest first.</summary>
    public async Task<List<string>> CommitSubjectsSinceAsync(string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "log", "--reverse", "--format=%s", $"origin/{defaultBranch}..HEAD").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : [];
    }

    // Scan

    /// <summary>False for a repository with no commits yet.</summary>
    public async Task<bool> HasCommitsInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "rev-parse", "--verify", "--quiet", "HEAD").ConfigureAwait(false);
        return r.Succeeded;
    }

    public async Task<GitStatus> StatusInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "status", "--porcelain=v2", "--branch").ConfigureAwait(false);
        return r.Succeeded ? GitStatus.Parse(r.StandardOutput) : new GitStatus();
    }

    /// <summary>core.hooksPath as configured for this clone, or an empty string.</summary>
    public async Task<string> HooksPathInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "config", "--get", "core.hooksPath").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim() : "";
    }

    /// <summary>Tracked files plus untracked ones that aren't ignored, as forward-slash paths from the root.</summary>
    public async Task<List<string>> ListFilesInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "ls-files", "--cached", "--others", "--exclude-standard").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : [];
    }

    public async Task<bool> IsMergeInProgressInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "rev-parse", "--quiet", "--verify", "MERGE_HEAD").ConfigureAwait(false);
        return r.Succeeded;
    }

    // Fix a problem

    /// <summary>Subject of the last commit on this branch, or an empty string when there is none.</summary>
    public async Task<string> LastCommitSubjectAsync(CancellationToken ct)
    {
        var r = await RunAsync(ct, "log", "-1", "--format=%s").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim() : "";
    }

    /// <summary>True when the last commit is a merge: it has a second parent (issue 172).</summary>
    public async Task<bool> LastCommitIsMergeAsync(CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-parse", "--quiet", "--verify", "HEAD^2").ConfigureAwait(false);
        return r.Succeeded;
    }

    /// <summary>Throws the working-tree and staged changes to these tracked files away. Can't be undone.</summary>
    public async Task RestoreAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (paths.Count == 0) return;
        var args = new List<string> { "restore", "--staged", "--worktree", "--" };
        args.AddRange(paths);
        await MustAsync(ct, args.ToArray()).ConfigureAwait(false);
    }

    /// <summary>Deletes untracked files, which git restore doesn't touch. Can't be undone.</summary>
    public async Task RemoveUntrackedAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (paths.Count == 0) return;
        var args = new List<string> { "clean", "-f", "--" };
        args.AddRange(paths);
        await MustAsync(ct, args.ToArray()).ConfigureAwait(false);
    }

    /// <summary>Undoes the last commit and keeps its changes in the working tree.</summary>
    public Task UndoLastCommitAsync(CancellationToken ct) => MustAsync(ct, "reset", "--soft", "HEAD~1");

    /// <summary>Brings origin/main into the branch locally, for a branch that has no pull request yet.</summary>
    public Task MergeFromOriginAsync(string defaultBranch, CancellationToken ct) => MustAsync(ct, "merge", $"origin/{defaultBranch}");

    public Task<bool> IsMergeInProgressAsync(CancellationToken ct) => IsMergeInProgressInAsync(Folder, ct);

    public Task AbortMergeAsync(CancellationToken ct) => MustAsync(ct, "merge", "--abort");

    /// <summary>Finishes a merge whose conflicts are resolved, with the message Git prepared.</summary>
    public Task CommitMergeAsync(CancellationToken ct) => MustAsync(ct, "commit", "--no-edit");

    // Tidy up's other branches (issue 98)

    /// <summary>How many commits origin/main has that a local branch lacks; 0 when it can't be counted. Call FetchAsync first.</summary>
    public async Task<int> BehindCountAsync(string branch, string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "rev-list", "--count", $"refs/heads/{branch}..origin/{defaultBranch}").ConfigureAwait(false);
        return r.Succeeded && int.TryParse(r.StandardOutput.Trim(), out var n) ? n : 0;
    }

    /// <summary>
    /// The files the current branch changes since it left origin/main (the three-dot diff), for Status's shared-files
    /// notes (issue 99); empty when they can't be read. Call FetchAsync first.
    /// </summary>
    public async Task<List<string>> ChangedFilesSinceAsync(string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "diff", "--name-only", $"origin/{defaultBranch}...HEAD").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : [];
    }

    /// <summary>git worktree list --porcelain, for the branches checked out elsewhere; empty when it can't be read.</summary>
    public async Task<string> WorktreeListAsync(CancellationToken ct)
    {
        var r = await RunAsync(ct, "worktree", "list", "--porcelain").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput : "";
    }

    /// <summary>
    /// Files changed or untracked in another worktree's folder, whatever status.showUntrackedFiles says; null when
    /// its status can't be read, so the caller doesn't take an unreadable worktree for a clean one (issue 206).
    /// </summary>
    public async Task<int?> ChangedCountInAsync(string folder, CancellationToken ct)
    {
        var r = await RunInAsync(folder, ct, "status", "--porcelain=v2", "--untracked-files=normal").ConfigureAwait(false);
        return r.Succeeded ? GitStatus.Parse(r.StandardOutput).Changes.Count : null;
    }

    /// <summary>
    /// git worktree remove, without --force: Git itself refuses a worktree with changes or untracked files, or a
    /// locked one, whatever was read before (issue 206).
    /// </summary>
    public Task RemoveWorktreeAsync(string path, CancellationToken ct) => MustAsync(ct, "worktree", "remove", path);

    /// <summary>git worktree prune: forgets worktrees whose folder no longer exists, which frees their branches.</summary>
    public Task PruneWorktreesAsync(CancellationToken ct) => MustAsync(ct, "worktree", "prune");
}
