namespace DesignatedDriver.Core;

/// <summary>What Tidy up's Local branches card makes of a branch named in one of the user's merged pull requests (issue 167).</summary>
public enum MergedBranchState { NotMerged, Merged, CommitsSince, ChangedSince }

/// <summary>What Save and share and Submit make of the checked-out branch when its latest pull request is merged (issue 167).</summary>
public enum MergedWork { None, NothingSince, CommitsSince }

/// <summary>
/// A branch whose pull request is merged, and work carried on on it since (issue 167). The pull request's head commit
/// is what was merged, so a branch is merged only when its tip is that commit or it has no commit the head lacks: a
/// name that matches isn't enough, since the branch may hold commits made after the merge, which git branch -D would
/// delete, or be new work under a name used before. Pure, so the self-test covers it.
/// </summary>
public static class MergedBranch
{
    /// <summary>
    /// Tidy up: merged when the tip is the merged head or nothing was committed past it. With commits since, or when
    /// the head isn't in the clone to count from, the branch isn't called merged.
    /// </summary>
    public static MergedBranchState State(bool hasMergedPullRequest, bool tipIsItsHead, int? commitsSince)
        => !hasMergedPullRequest ? MergedBranchState.NotMerged
         : tipIsItsHead || commitsSince == 0 ? MergedBranchState.Merged
         : commitsSince is > 0 ? MergedBranchState.CommitsSince : MergedBranchState.ChangedSince;

    /// <summary>Only a merged branch is ticked for deletion, and counted on the navigation's badge.</summary>
    public static bool Ticked(MergedBranchState state) => state == MergedBranchState.Merged;

    /// <summary>
    /// The checked-out branch: its latest pull request is merged and the branch still stands on what was merged,
    /// with or without commits made since. When the merged head isn't in the branch's history the branch is new work
    /// under an old name, and nothing is said.
    /// </summary>
    public static MergedWork Work(bool latestIsMerged, bool tipIsItsHead, bool headIsAncestor, int? commitsSince)
        => !latestIsMerged ? MergedWork.None
         : tipIsItsHead ? MergedWork.NothingSince
         : headIsAncestor && commitsSince is > 0 ? MergedWork.CommitsSince : MergedWork.None;

    /// <summary>A push would only bring the branch back on GitHub, where its pull request can take nothing more.</summary>
    public static bool HoldsPush(MergedWork work) => work != MergedWork.None;

    /// <summary>Submit opens no second pull request from a branch whose pull request is merged.</summary>
    public static bool HoldsCreate(MergedWork work) => work != MergedWork.None;
}
