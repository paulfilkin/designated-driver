namespace DesignatedDriver.Core;

/// <summary>What Tidy up's Back to main button does, given where the user is and what local main holds (issue 164).</summary>
public enum TidyMainAction { SwitchAndPull, Pull, SwitchOnly, Off }

/// <summary>
/// Commits on the local default branch that origin's copy lacks (issue 164). A branch made from it carries them, and
/// once that branch's pull request is squash merged the local branch and origin's have diverged, so a pull becomes a
/// merge on the default branch. Start work and Tidy up stop instead and point to Fix a problem, whose Changes made
/// on main card moves the commits to a new branch (issue 157). Pure, so the self-test covers it.
/// </summary>
public static class LocalMain
{
    /// <summary>Start work is held while the local default branch has commits of its own: the new branch would carry them.</summary>
    public static bool HoldsStart(int ahead) => ahead > 0;

    /// <summary>
    /// With no commits of its own the default branch is switched to and pulled, as before. With some, there is no
    /// pull: on it the button is off, and from another branch it only switches, since Fix a problem's move applies
    /// only on the default branch and this is the tool's way there.
    /// </summary>
    public static TidyMainAction TidyAction(bool onMain, int ahead)
        => ahead > 0 ? (onMain ? TidyMainAction.Off : TidyMainAction.SwitchOnly)
         : onMain ? TidyMainAction.Pull : TidyMainAction.SwitchAndPull;

    /// <summary>Tidy up links to Fix a problem only on the default branch, where its move applies.</summary>
    public static bool TidyLinksToFix(bool onMain, int ahead) => onMain && ahead > 0;

    /// <summary>Fix a problem's summary counts the commits on the default branch, where its move card applies to them.</summary>
    public static bool ShowsInSummary(bool onMain, int ahead) => onMain && ahead > 0;
}
