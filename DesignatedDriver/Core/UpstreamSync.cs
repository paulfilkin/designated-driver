namespace DesignatedDriver.Core;

/// <summary>Where a local branch stands against its own copy on GitHub.</summary>
public enum UpstreamState { Level, Ahead, Behind, Diverged }

/// <summary>
/// A branch against its own copy on GitHub (issue 165). GitHub's copy moves without the local one when Review's
/// update, another person or another PC pushes to it. Git then refuses a push, and merging main into the stale local
/// copy leaves the two diverged. So a push waits for a pull, the updater fast-forwards a branch that is only behind
/// and leaves a diverged one alone, and Review pulls after its own update where that is a fast-forward. Pure, so the
/// self-test covers it.
/// </summary>
public static class UpstreamSync
{
    /// <summary>From the commits the local branch has that GitHub's copy lacks (ahead) and the other way round (behind).</summary>
    public static UpstreamState State(int ahead, int behind)
        => behind > 0 ? (ahead > 0 ? UpstreamState.Diverged : UpstreamState.Behind)
         : ahead > 0 ? UpstreamState.Ahead : UpstreamState.Level;

    /// <summary>Git refuses a push while GitHub's copy has commits the local branch lacks, so the push waits for a pull.</summary>
    public static bool HoldsPush(int behind) => behind > 0;

    /// <summary>The updater brings a branch that is only behind level with GitHub's copy before it merges main in.</summary>
    public static bool FastForwards(int ahead, int behind) => State(ahead, behind) == UpstreamState.Behind;

    /// <summary>The updater leaves a diverged branch as it is: merging main into it would add to the divergence.</summary>
    public static bool LeftAlone(int ahead, int behind) => State(ahead, behind) == UpstreamState.Diverged;

    /// <summary>
    /// After Review's update pushed a merge commit to the branch on GitHub: pulled here when the branch is checked
    /// out here, the working tree is clean and the pull is a fast-forward.
    /// </summary>
    public static bool PullsAfterUpdate(bool checkedOutHere, bool clean, int ahead, int behind)
        => checkedOutHere && clean && FastForwards(ahead, behind);

    /// <summary>The branch is checked out here and behind GitHub's copy, and wasn't pulled: Review says so.</summary>
    public static bool SaysNotPulled(bool checkedOutHere, bool clean, int ahead, int behind)
        => checkedOutHere && behind > 0 && !PullsAfterUpdate(checkedOutHere, clean, ahead, behind);
}
