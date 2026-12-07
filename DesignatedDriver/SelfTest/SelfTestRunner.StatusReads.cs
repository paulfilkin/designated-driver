using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Status reads only what it shows: no plan name without the user scope, and no Actions minutes at all (issue 158),
/// only a link to GitHub's billing page for a repository whose minutes aren't free. Triage's badge and screen read
/// neither the board nor the mentions when no issue is open.
/// </summary>
public static partial class SelfTestRunner
{
    private static void StatusReadChecks(Action<bool, string> check)
    {
        var withUser = new AuthStatus { SignedIn = true };
        withUser.Scopes.AddRange(["repo", "workflow", "project", "user"]);
        var withoutUser = new AuthStatus { SignedIn = true };
        withoutUser.Scopes.AddRange(["gist", "project", "read:org", "repo", "workflow"]);
        var unlisted = new AuthStatus { SignedIn = true };

        check(!withoutUser.Lacks("repo") && withoutUser.Lacks("user") && !withUser.Lacks("USER") && !unlisted.Lacks("user"),
            "Status reads: a scope is lacking only when gh listed the token's scopes without it");
        check(ActionsUsage.ReadsAccount(withUser) && !ActionsUsage.ReadsAccount(withoutUser) && ActionsUsage.ReadsAccount(unlisted),
            "Status reads: the plan name is asked for unless the token is known to lack the user scope");
        check(ActionsUsage.IsFree(true) && !ActionsUsage.IsFree(false) && !ActionsUsage.IsFree(null),
            "Status reads: a public repository's Actions minutes are free; a private one, or one whose visibility is unknown, gets the billing link");
        check(ActionsUsage.BillingUrl("paulfilkin", organisation: false) == "https://github.com/settings/billing"
            && ActionsUsage.BillingUrl("example-org", organisation: true) == "https://github.com/organizations/example-org/settings/billing",
            "Status reads: the billing link is the user's own page, or the owning organisation's");

        check(!Triage.ReadsBoardAndMentions(0) && Triage.ReadsBoardAndMentions(1),
            "Triage reads: the board and the mentions are read only when an issue is open");

        // The badge's count pass on a repository with a board and no open issues: neither the board nor the mentions are read.
        var repo = SampleRepository("example-org", "example-app");
        repo.BoardOwner = "example-org";
        repo.BoardNumber = 3;
        var settings = new Settings { Current = repo.OwnerAndName, Repositories = [repo] };
        var recorder = new RecordingRunner
        {
            Respond = (exe, a) => exe == "gh" && a is ["issue", "list", ..] && !a.Contains("mentions:@me") ? RecordingRunner.Ok(exe, a, "[]") : null,
        };
        var workspace = new Workspace(settings, recorder);
        var counts = new AttentionCounter(workspace).CountAsync(withReview: false, CancellationToken.None).GetAwaiter().GetResult();
        check(workspace.Board is not null && counts.GetValueOrDefault(Screen.Triage, -1) == 0
            && !recorder.Calls.Any(c => c.Executable == "gh" && (c.Is("project", "item-list") || c.Arguments.Contains("mentions:@me"))),
            "Triage reads: with no open issues the badge is nought, and the board's items and the mentions aren't read");
    }
}
