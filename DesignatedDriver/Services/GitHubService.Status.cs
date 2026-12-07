using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>The gh calls behind the Status screen's automation card: Dependabot alerts and the board's missing issues.</summary>
public sealed partial class GitHubService
{
    /// <summary>Open Dependabot alerts, or null when they cannot be read (alerts off, no access).</summary>
    public async Task<List<GhDependabotAlert>?> DependabotOpenAlertsAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/dependabot/alerts?state=open&per_page=100").ConfigureAwait(false);
        return r.Ok && r.Output.TrimStart().StartsWith('[') ? GhJson.ParseRestList<GhDependabotAlert>(r.Output) : null;
    }

    /// <summary>
    /// Puts every open issue that isn't on the board onto it, so a board with no token and no Auto-add still catches up
    /// (issue 68). Pull requests stay off the board and show on their issue's card (issue 100). The board's Item added
    /// workflow then gives each its column. Returns how many were added.
    /// </summary>
    public async Task<int> AddMissingToBoardAsync(BoardReference board, CancellationToken ct)
    {
        var issues = await OpenIssuesAsync(ct).ConfigureAwait(false);
        var items = await ProjectItemsAsync(ct).ConfigureAwait(false);
        var (missingIssues, _) = BoardMissing.Find(issues, [], items.Items);
        foreach (var url in missingIssues)
            await AddToBoardAsync(board, url, ct).ConfigureAwait(false);
        return missingIssues.Count;
    }

    /// <summary>The repositories the signed-in user has starred, as owner/name, every page of them.</summary>
    public async Task<HashSet<string>> StarredAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, "api", "user/starred", "--paginate", "--jq", ".[].full_name").ConfigureAwait(false);
        return RepositoryFilter.StarredSet(r.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }
}
