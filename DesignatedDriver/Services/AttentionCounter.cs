using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>
/// Reads the navigation's counts for the current repository (issue 114), with the commands the four screens use for
/// their own lists. Each count is read on its own, so one that fails is left out and only its badge stays empty.
/// </summary>
public sealed class AttentionCounter(Workspace workspace)
{
    private RepositorySettings Repo => workspace.Current;

    /// <summary>The counts that could be read, by screen; Review only when the user sees Review.</summary>
    public async Task<Dictionary<Screen, int>> CountAsync(bool withReview, CancellationToken ct)
    {
        var counts = new Dictionary<Screen, int>();
        await TryAsync(counts, Screen.Triage, TriageAsync, ct);
        await TryAsync(counts, Screen.SaveAndShare, SaveAndShareAsync, ct);
        if (withReview) await TryAsync(counts, Screen.Review, ReviewAsync, ct);
        await TryAsync(counts, Screen.TidyUp, TidyUpAsync, ct);
        return counts;
    }

    /// <summary>
    /// One screen's count, read with the commands the full pass uses for it, after an action that changed it (issue
    /// 174). Null when it couldn't be read, or for a screen with no badge.
    /// </summary>
    public async Task<int?> CountOneAsync(Screen screen, CancellationToken ct)
    {
        Func<CancellationToken, Task<int>>? read = screen switch
        {
            Screen.Triage => TriageAsync,
            Screen.SaveAndShare => SaveAndShareAsync,
            Screen.Review => ReviewAsync,
            Screen.TidyUp => TidyUpAsync,
            _ => null,
        };
        if (read is null) return null;
        var counts = new Dictionary<Screen, int>();
        await TryAsync(counts, screen, read, ct);
        return counts.TryGetValue(screen, out var count) ? count : null;
    }

    private async Task<int> ReviewAsync(CancellationToken ct)
        => Attention.Review(await workspace.GitHub.OpenPullRequestsAsync(ct), workspace.Login, workspace.Role);

    private static async Task TryAsync(Dictionary<Screen, int> counts, Screen screen, Func<CancellationToken, Task<int>> read, CancellationToken ct)
    {
        try { counts[screen] = await read(ct); }
        catch (Exception ex) when (ex is CommandFailedException or System.Text.Json.JsonException or InvalidOperationException) { }
    }

    /// <summary>Triage's list, as its screen selects it (issue 112), without the comment lines.</summary>
    private async Task<int> TriageAsync(CancellationToken ct)
    {
        var issues = await workspace.GitHub.OpenIssuesAsync(ct);
        // With no open issues the list is empty, so the board and the mentions aren't read (issue 158).
        if (!Triage.ReadsBoardAndMentions(issues.Count)) return 0;
        var columns = new Dictionary<int, string>();
        if (workspace.Board is not null)
        {
            try { foreach (var item in (await workspace.GitHub.ProjectItemsAsync(ct)).Items.Where(i => i.IsIssue)) columns[item.Number] = item.Status; }
            catch (CommandFailedException) { }
        }
        var mentioned = await workspace.GitHub.MentionedIssuesAsync(ct);
        return Triage.Select(issues, columns, Repo.BacklogColumn, Repo.OpenQuestionsLabel, mentioned).Count;
    }

    private async Task<int> SaveAndShareAsync(CancellationToken ct)
    {
        var status = await workspace.Git.StatusAsync(ct);
        // An upstream that is gone usually means the pull request was merged and its branch deleted: then only the
        // commits made since count, so the pull request is read. Otherwise it isn't, to keep the pass cheap (issue 167).
        int? sinceMerge = null;
        if (status.UpstreamGone && status.Branch != Repo.DefaultBranch)
        {
            var work = await MergedBranchReader.WorkAsync(workspace.Git, await workspace.GitHub.LatestPullRequestForBranchAsync(status.Branch, ct), ct);
            if (work.Work != MergedWork.None) sinceMerge = work.Since;
        }
        return Attention.SaveAndShare(status, await AheadWithoutUpstreamAsync(workspace.Git, status, Repo.DefaultBranch, ct), sinceMerge);
    }

    /// <summary>
    /// A branch other than the default with no upstream yet, or with one that is gone: its commits that origin's
    /// default branch lacks. Nought otherwise.
    /// </summary>
    public static async Task<int> AheadWithoutUpstreamAsync(GitService git, GitStatus status, string defaultBranch, CancellationToken ct)
        => status.HasLiveUpstream || status.IsDetached || status.Branch == defaultBranch ? 0 : (await git.AheadBehindAsync(defaultBranch, ct)).Ahead;

    /// <summary>Tidy up's merged branches and its branches behind main, as its two cards list them (issue 98).</summary>
    private async Task<int> TidyUpAsync(CancellationToken ct)
    {
        var status = await workspace.Git.StatusAsync(ct);
        var local = (await workspace.Git.LocalBranchesAsync(ct)).Where(b => b != Repo.DefaultBranch).ToList();
        // Only the branches Tidy up ticks: a merged pull request's name on a branch with commits since isn't one (issue 167).
        var mergedInfo = await MergedBranchReader.ReadAsync(workspace.Git, await workspace.GitHub.MyMergedPullRequestsAsync(ct), local, ct);
        var merged = mergedInfo.Where(m => MergedBranch.Ticked(m.Value.State)).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var mine = await workspace.GitHub.MyPullRequestsAsync(ct);
        try { await workspace.Git.FetchAsync(ct); }
        catch (CommandFailedException) { }
        var localSet = local.ToHashSet(StringComparer.Ordinal);
        var elsewhere = BranchUpdate.OtherWorktreeBranches(await workspace.Git.WorktreeListAsync(ct), Repo.Folder);
        var behind = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pr in mine.Where(p => localSet.Contains(p.HeadRefName)))
            behind[pr.HeadRefName] = await workspace.Git.BehindCountAsync(pr.HeadRefName, Repo.DefaultBranch, ct);
        // Whether a push may dismiss an approval doesn't change the count, so the rules aren't read.
        var rows = BranchUpdate.Rows(mine, localSet, elsewhere, behind, Repo.DefaultBranch, new UpdateCost(Known: true, LastPushApproval: false, DismissesApprovals: false));
        return Attention.TidyUp(local, merged, status.Branch, Repo.DefaultBranch, rows);
    }
}
