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
        if (withReview) await TryAsync(counts, Screen.Review, async c => Attention.Review(await workspace.GitHub.OpenPullRequestsAsync(c), workspace.Login, workspace.Role), ct);
        await TryAsync(counts, Screen.TidyUp, TidyUpAsync, ct);
        return counts;
    }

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
        return Attention.SaveAndShare(status, await AheadWithoutUpstreamAsync(workspace.Git, status, Repo.DefaultBranch, ct));
    }

    /// <summary>A branch other than the default with no upstream yet: its commits that origin's default branch lacks. Nought otherwise.</summary>
    public static async Task<int> AheadWithoutUpstreamAsync(GitService git, GitStatus status, string defaultBranch, CancellationToken ct)
        => status.HasUpstream || status.IsDetached || status.Branch == defaultBranch ? 0 : (await git.AheadBehindAsync(defaultBranch, ct)).Ahead;

    /// <summary>Tidy up's merged branches and its branches behind main, as its two cards list them (issue 98).</summary>
    private async Task<int> TidyUpAsync(CancellationToken ct)
    {
        var status = await workspace.Git.StatusAsync(ct);
        var local = (await workspace.Git.LocalBranchesAsync(ct)).Where(b => b != Repo.DefaultBranch).ToList();
        var merged = new HashSet<string>(await workspace.GitHub.MergedBranchesAsync(ct), StringComparer.Ordinal);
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
