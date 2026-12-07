using DesignatedDriver.Models;

namespace DesignatedDriver.Core;

/// <summary>
/// Status's Actions row (issue 158). The tool reads no minutes: GitHub closed down the run timing endpoint (changelog
/// 2 February 2025) and the product-specific billing APIs (changelog 26 September 2025), so the per-run figures were
/// always 0 and the account figure can't be read. A public repository's minutes are free; for any other repository
/// the row links to the owner's billing page on GitHub, with no call. Pure, so the self-test covers it.
/// </summary>
public static class ActionsUsage
{
    /// <summary>
    /// Whether to ask for the plan name, which needs the user scope: not when gh auth status shows the token lacks
    /// it, since the answer can only be a 404 or nothing.
    /// </summary>
    public static bool ReadsAccount(AuthStatus auth) => !auth.Lacks("user");

    /// <summary>Actions minutes are free on a public repository. Unknown visibility isn't taken as public.</summary>
    public static bool IsFree(bool? isPublic) => isPublic == true;

    /// <summary>
    /// GitHub's billing page for the repository's owner, where the month's Actions usage is shown: an organisation's
    /// own page, or the signed-in user's for a repository a user owns.
    /// </summary>
    public static string BillingUrl(string owner, bool organisation)
        => organisation ? $"https://github.com/organizations/{Uri.EscapeDataString(owner)}/settings/billing" : "https://github.com/settings/billing";
}
