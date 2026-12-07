using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>
/// The counts on the navigation's badges (issue 114): how many things on Triage, Review, Save and share and Tidy up
/// need attention, and how a count is shown and read out. Pure, so the self-test covers it.
/// </summary>
public static class Attention
{
    /// <summary>The screens that carry a badge, in the navigation's order.</summary>
    public static readonly IReadOnlyList<Screen> Screens = [Screen.Triage, Screen.SaveAndShare, Screen.Review, Screen.TidyUp];

    /// <summary>
    /// Review: open pull requests that aren't drafts and are neither approved nor marked changes requested, so they
    /// wait on a reviewer. The user's own count only when the role may merge them with bypass, admin or a role not
    /// read (issue 130), since then they wait on the user. Without a login, none counts as the user's own.
    /// </summary>
    public static int Review(IEnumerable<GhPullRequest> open, string login, Role role)
        => open.Count(p => !p.IsDraft
            && (Roles.CanBypass(role) || !(login.Length > 0 && (p.Author?.Login ?? "").Equals(login, StringComparison.OrdinalIgnoreCase)))
            && p.ReviewDecision.ToUpperInvariant() is not ("APPROVED" or "CHANGES_REQUESTED"));

    /// <summary>
    /// Save and share: uncommitted files plus commits not yet pushed. A branch with no upstream yet, or one whose
    /// upstream is gone, has pushed none of its own commits, so those ahead of main count instead. On a branch
    /// whose pull request is merged, the commits made since count, whatever the upstream says (issue 167).
    /// </summary>
    public static int SaveAndShare(GitStatus status, int aheadOfMainWithoutUpstream, int? sinceMerge = null)
        => status.Changes.Count + (sinceMerge ?? (status.HasLiveUpstream ? status.AheadOfUpstream : Math.Max(0, aheadOfMainWithoutUpstream)));

    /// <summary>
    /// Tidy up: merged local branches other than the one checked out and the default branch, which its card ticks to
    /// delete, plus the branches its update card lists as behind main.
    /// </summary>
    public static int TidyUp(IEnumerable<string> localBranches, IReadOnlySet<string> merged, string currentBranch, string defaultBranch, IReadOnlyCollection<BranchUpdateRow> behind)
        => localBranches.Count(b => b != currentBranch && b != defaultBranch && merged.Contains(b)) + behind.Count;

    /// <summary>What the badge shows: nothing at nought, the count up to 99, then 99+.</summary>
    public static string BadgeText(int count) => count <= 0 ? "" : count > 99 ? "99+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A navigation item's accessible name: its title, with the count when there is one.</summary>
    public static string NavName(string title, int count)
        => count <= 0 ? title : count == 1 ? string.Format(Strings.Nav_AttentionOne, title) : string.Format(Strings.Nav_Attention, title, count);

    // Reading the counts on demand (issue 126)

    /// <summary>How long the window must have been away for coming back to read the counts again.</summary>
    public static readonly TimeSpan RecountAfter = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether coming back to the window reads the counts again: after RecountAfter or more in another application.
    /// The counts are read on demand, not on a timer, since a pass costs 100 to 200 GraphQL points, nearly all of it
    /// reading the board.
    /// </summary>
    public static bool RecountsOnReturn(TimeSpan away) => away >= RecountAfter;

    /// <summary>
    /// The screens whose count went up from the one shown before, in the navigation's order, to announce. A count with
    /// none before it, as on the first pass after Load, is a first reading, not a rise.
    /// </summary>
    public static List<Screen> Risen(IReadOnlyDictionary<Screen, int> before, IReadOnlyDictionary<Screen, int> after)
        => [.. Screens.Where(s => before.TryGetValue(s, out var was) && after.TryGetValue(s, out var now) && now > was)];

    // Reading one count again after an action (issue 174)

    /// <summary>
    /// The screen whose count an action on another screen changes, read again once the action ends: a merge on Review
    /// leaves a merged branch for Tidy up and other branches behind; a pull request opened on Submit waits on Review;
    /// a move, a throw-away or an undo on Fix a problem changes what Save and share has to commit or push. None of
    /// the three counts reads the board, so the full pass and its cost aren't needed.
    /// </summary>
    public static Screen RecountsAfter(CountedAction action) => action switch
    {
        CountedAction.Merged => Screen.TidyUp,
        CountedAction.PullRequestOpened => Screen.Review,
        _ => Screen.SaveAndShare,
    };
}

/// <summary>An action on one screen that changes the count on another screen's badge (issue 174).</summary>
public enum CountedAction
{
    /// <summary>Review merged a pull request.</summary>
    Merged,
    /// <summary>Submit opened a pull request.</summary>
    PullRequestOpened,
    /// <summary>Fix a problem moved changes or commits from the default branch to a new one.</summary>
    Moved,
    /// <summary>Fix a problem threw changes away.</summary>
    Discarded,
    /// <summary>Fix a problem undid the last commit.</summary>
    Undone,
}
