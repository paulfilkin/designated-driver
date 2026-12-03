using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>
/// The things Review does to a pull request on GitHub, each confirmed first: approve, request changes, merge,
/// merge with bypass, and on someone else's pull request asking the author to update or updating it (issue 96).
/// </summary>
public enum ReviewAction { Approve, RequestChanges, Merge, Bypass, AskAuthor, UpdateBranch }

/// <summary>
/// What Review's confirmation says and asks for: the repository in large type, a button that names it, and for a
/// merge the repository's name typed first unless its settings say otherwise. Pure, so the self-test covers it.
/// </summary>
public static class ReviewConfirm
{
    /// <summary>True for the actions that merge, which ask for the name typed when the repository's setting is on.</summary>
    public static bool Merges(ReviewAction action) => action is ReviewAction.Merge or ReviewAction.Bypass;

    /// <summary>Whether the confirmation asks for the repository's name typed before its button enables.</summary>
    public static bool NeedsTypedName(ReviewAction action, bool typeNameToMerge) => Merges(action) && typeNameToMerge;

    /// <summary>True when the typed text is the repository's owner and name, without regard to case or surrounding spaces.</summary>
    public static bool Matches(string typed, string ownerAndName)
        => ownerAndName.Length > 0 && typed.Trim().Equals(ownerAndName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The confirm button's label, naming the repository the action happens in.</summary>
    public static string ButtonLabel(ReviewAction action, string ownerAndName) => string.Format(action switch
    {
        ReviewAction.Approve => Strings.Confirm_ApproveIn,
        ReviewAction.RequestChanges => Strings.Confirm_RequestChangesIn,
        ReviewAction.Merge => Strings.Confirm_MergeInto,
        ReviewAction.AskAuthor => Strings.Confirm_AskAuthorIn,
        ReviewAction.UpdateBranch => Strings.Confirm_UpdateBranchIn,
        _ => Strings.Confirm_BypassInto,
    }, ownerAndName);

    /// <summary>The window's title: the action, so the taskbar and screen readers say what is being confirmed.</summary>
    public static string Title(ReviewAction action) => action switch
    {
        ReviewAction.Approve => Strings.Review_Approve,
        ReviewAction.RequestChanges => Strings.Review_RequestChanges,
        ReviewAction.Merge => Strings.Review_Merge,
        ReviewAction.AskAuthor => Strings.Review_AskAuthor,
        ReviewAction.UpdateBranch => Strings.Review_UpdateBranch,
        _ => Strings.Review_Bypass,
    };

    /// <summary>
    /// What Update the branch from main costs, in words for its confirmation (issue 96): the reviewer can't approve
    /// afterwards, approvals already given are dismissed, nothing, or that it isn't known.
    /// </summary>
    public static string CostText(UpdateCost cost, string defaultBranch)
    {
        if (!cost.Known) return string.Format(Strings.Review_UpdateCostUnknown, defaultBranch);
        var parts = new List<string>();
        if (cost.LastPushApproval) parts.Add(Strings.Review_UpdateCostLastPush);
        if (cost.DismissesApprovals) parts.Add(Strings.Review_UpdateCostDismiss);
        return parts.Count > 0 ? string.Join(" ", parts) : Strings.Review_UpdateCostNone;
    }
}
