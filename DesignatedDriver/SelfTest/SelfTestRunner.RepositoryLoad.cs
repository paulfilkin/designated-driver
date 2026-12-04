using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Loading on request (issue 103): starting the app or choosing a repository runs nothing for it until Load is
/// pressed; a load or pick gives way to choosing another repository, and an action the user started never does.
/// </summary>
public static partial class SelfTestRunner
{
    private static void RepositoryLoadChecks(Action<bool, string> check)
    {
        check(!RepositoryLoad.MayLoad(Screen.Status, hasRepository: true, loaded: false) && RepositoryLoad.MayLoad(Screen.Status, hasRepository: true, loaded: true)
            && !RepositoryLoad.MayLoad(Screen.Review, hasRepository: false, loaded: false),
            "Load on request: a screen that needs a repository loads only once the repository is loaded");
        check(new[] { Screen.Repositories, Screen.Scan, Screen.NewRepository }.All(s => RepositoryLoad.MayLoad(s, hasRepository: true, loaded: false) && !RepositoryLoad.ShowsLoadCard(s, true, false)),
            "Load on request: Repositories, Scan and Set up a repository need no repository and load as before");
        check(RepositoryLoad.ShowsLoadCard(Screen.StartWork, hasRepository: true, loaded: false) && !RepositoryLoad.ShowsLoadCard(Screen.StartWork, true, true)
            && !RepositoryLoad.ShowsLoadCard(Screen.StartWork, hasRepository: false, loaded: false),
            "Load on request: the Load card shows for a chosen repository not yet loaded, and not when there is none");
        check(RepositoryLoad.SwitchGoesAhead(null) && RepositoryLoad.SwitchGoesAhead(WorkKind.Reload) && RepositoryLoad.SwitchGoesAhead(WorkKind.Pick) && !RepositoryLoad.SwitchGoesAhead(WorkKind.Action),
            "Load on request: choosing another repository stops a load or pick, and waits for an action the user started");
        check(RepositoryLoad.ReadsRole(loginKnown: false, "", "example-org/example-app")
            && RepositoryLoad.ReadsRole(loginKnown: true, "example-org/other-app", "example-org/example-app")
            && RepositoryLoad.ReadsRole(loginKnown: true, "", "example-org/example-app")
            && !RepositoryLoad.ReadsRole(loginKnown: true, "Example-Org/Example-App", "example-org/example-app"),
            "Role per repository: Load reads the role with no login known, or a role read for another repository or not read; not for the same repository in another case");

        // The workspace: not loaded at start, loaded on request, and not loaded again once another is chosen.
        var folder = Directory.CreateTempSubdirectory("dd-load-").FullName;
        try
        {
            var settings = new Settings
            {
                SavePath = Path.Combine(folder, "settings.json"),
                Current = "example-org/example-app",
                Repositories =
                [
                    new RepositorySettings { Owner = "example-org", Name = "example-app", Folder = folder },
                    new RepositorySettings { Owner = "example-org", Name = "other-app", Folder = folder },
                ],
            };
            var workspace = new Workspace(settings, new RecordingRunner());
            bool atStart = workspace.CurrentLoaded;
            workspace.MarkLoaded();
            bool afterLoad = workspace.CurrentLoaded;
            workspace.SaveRepository(new RepositorySettings { Owner = "example-org", Name = "example-app", Folder = folder, SelfTestCommand = "run-tests.cmd" });
            bool afterOwnSettings = workspace.CurrentLoaded;
            workspace.SelectRepository("example-org/other-app");
            bool afterSwitch = workspace.CurrentLoaded;
            workspace.MarkLoaded();
            workspace.RemoveRepository("example-org/other-app");
            bool afterRemove = workspace.CurrentLoaded;
            check(!atStart && afterLoad && afterOwnSettings && !afterSwitch && !afterRemove,
                "Load on request: not loaded at start, loaded on request, kept when the repository's own settings are saved, and not loaded once another is chosen or it is removed");

            // The role belongs to the repository it was read for (issue 124).
            settings.Repositories.Add(new RepositorySettings { Owner = "example-org", Name = "other-app", Folder = folder });
            settings.Current = "example-org/example-app";
            var identity = new RecordingRunner
            {
                Respond = (exe, a) => a[0] == "api" && a[1] == "user" ? RecordingRunner.Ok(exe, a, "example-user\n")
                    : a[0] == "repo" && a[1] == "view" ? RecordingRunner.Ok(exe, a, "{\"viewerPermission\":\"ADMIN\"}")
                    : null,
            };
            var signedIn = new Workspace(settings, identity);
            signedIn.RefreshIdentityAsync(CancellationToken.None).GetAwaiter().GetResult();
            bool readForCurrent = signedIn.Role == Role.Admin && signedIn.RoleReadFor == "example-org/example-app";
            signedIn.SaveRepository(new RepositorySettings { Owner = "example-org", Name = "example-app", Folder = folder, SelfTestCommand = "run-tests.cmd" });
            bool keptOnOwnSettings = signedIn.Role == Role.Admin;
            int identityChanges = 0;
            signedIn.IdentityChanged += (_, _) => identityChanges++;
            signedIn.SelectRepository("example-org/other-app");
            check(readForCurrent && keptOnOwnSettings && signedIn.Role == Role.Unknown && signedIn.RoleReadFor.Length == 0
                && signedIn.Login == "example-user" && identityChanges == 1,
                "Role per repository: read for the current repository, kept when its own settings are saved, forgotten with one change event when another is chosen, and the login kept");
            check(RepositoryLoad.ReadsRole(signedIn.IdentityKnown, signedIn.RoleReadFor, signedIn.Current.OwnerAndName),
                "Role per repository: Load after choosing another repository reads the role again");
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }
}
