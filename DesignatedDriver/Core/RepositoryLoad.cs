namespace DesignatedDriver.Core;

/// <summary>
/// When a screen may load (issue 103). Starting the app or choosing a repository leaves it not loaded: a screen that
/// needs a repository shows the Load card instead, and nothing runs for the repository until Load is pressed. Then
/// every screen of that repository loads on arrival as before, until another is chosen. Screens that need no
/// repository (Repositories, Scan, Set up a repository) load as they always have. Pure, so the self-test covers it.
/// </summary>
public static class RepositoryLoad
{
    /// <summary>True when the screen may load now: it needs no repository, or there is one and it has been loaded.</summary>
    public static bool MayLoad(Screen screen, bool hasRepository, bool loaded)
        => !ScreenCatalogue.NeedsRepository(screen) || (hasRepository && loaded);

    /// <summary>True when the screen shows the Load card: it needs a repository, there is one, and it isn't loaded.</summary>
    public static bool ShowsLoadCard(Screen screen, bool hasRepository, bool loaded)
        => ScreenCatalogue.NeedsRepository(screen) && hasRepository && !loaded;

    /// <summary>
    /// Whether choosing a repository in the header goes ahead while work runs: nothing running, or a load or pick,
    /// which is stopped, as leaving a screen stops it (issue 57). An action the user started is never stopped, so
    /// the switch waits for it.
    /// </summary>
    public static bool SwitchGoesAhead(WorkKind? running) => running is null or WorkKind.Reload or WorkKind.Pick;

    /// <summary>
    /// Whether Load reads the login and role first (issue 124): when no login is known, or the role wasn't read for the
    /// repository being loaded, as after choosing another one. Owner and name are compared without regard to case.
    /// </summary>
    public static bool ReadsRole(bool loginKnown, string roleReadFor, string loading)
        => !loginKnown || !roleReadFor.Equals(loading, StringComparison.OrdinalIgnoreCase);
}
