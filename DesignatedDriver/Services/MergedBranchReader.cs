using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>One local branch named in a merged pull request: what Tidy up makes of it, the pull request, and the commits since when counted.</summary>
public sealed record MergedBranchInfo(MergedBranchState State, int PullRequest, int? Since);

/// <summary>The checked-out branch against its latest pull request: whether that is merged with the branch still on it, its number, and the commits since.</summary>
public sealed record MergedWorkInfo(MergedWork Work, int PullRequest, int Since)
{
    public static readonly MergedWorkInfo None = new(MergedWork.None, 0, 0);
}

/// <summary>
/// Reads, with Git, what <see cref="MergedBranch"/> decides on (issue 167): each local branch's tip against the head
/// commit of the merged pull request that names it, and the checked-out branch against its latest pull request.
/// </summary>
public static class MergedBranchReader
{
    /// <summary>
    /// The local branches named in the user's merged pull requests, newest first as gh lists them. A branch whose tip
    /// is the head of any of them is merged; otherwise the commits it has past the newest one's head are counted.
    /// </summary>
    public static async Task<Dictionary<string, MergedBranchInfo>> ReadAsync(GitService git, IReadOnlyList<GhPullRequest> merged, IEnumerable<string> localBranches, CancellationToken ct)
    {
        var byBranch = merged.Where(p => p.HeadRefName.Length > 0).GroupBy(p => p.HeadRefName, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var found = new Dictionary<string, MergedBranchInfo>(StringComparer.Ordinal);
        var named = localBranches.Where(byBranch.ContainsKey).ToList();
        if (named.Count == 0) return found;

        var tips = await git.BranchTipsAsync(ct).ConfigureAwait(false);
        foreach (var branch in named)
        {
            var requests = byBranch[branch];
            var tip = tips.GetValueOrDefault(branch, "");
            var same = requests.FirstOrDefault(p => tip.Length > 0 && p.HeadRefOid == tip);
            if (same is not null) { found[branch] = new MergedBranchInfo(MergedBranchState.Merged, same.Number, 0); continue; }

            var newest = requests[0];
            int? since = newest.HeadRefOid.Length > 0 ? await git.CommitsSinceAsync(newest.HeadRefOid, $"refs/heads/{branch}", ct).ConfigureAwait(false) : null;
            found[branch] = new MergedBranchInfo(MergedBranch.State(true, false, since), newest.Number, since);
        }
        return found;
    }

    /// <summary>The checked-out branch against the latest pull request gh shows for it, which may be null or in any state.</summary>
    public static async Task<MergedWorkInfo> WorkAsync(GitService git, GhPullRequest? latest, CancellationToken ct)
    {
        if (latest is null || !latest.State.Equals("MERGED", StringComparison.OrdinalIgnoreCase) || latest.HeadRefOid.Length == 0) return MergedWorkInfo.None;
        var tip = await git.TipAsync("HEAD", ct).ConfigureAwait(false);
        if (tip == latest.HeadRefOid) return new MergedWorkInfo(MergedWork.NothingSince, latest.Number, 0);

        bool ancestor = await git.IsAncestorAsync(latest.HeadRefOid, "HEAD", ct).ConfigureAwait(false);
        int? since = ancestor ? await git.CommitsSinceAsync(latest.HeadRefOid, "HEAD", ct).ConfigureAwait(false) : null;
        var work = MergedBranch.Work(true, false, ancestor, since);
        return work == MergedWork.None ? MergedWorkInfo.None : new MergedWorkInfo(work, latest.Number, since ?? 0);
    }
}
