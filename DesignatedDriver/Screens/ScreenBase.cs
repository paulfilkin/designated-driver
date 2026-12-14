using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Services;

namespace DesignatedDriver.Screens;

/// <summary>
/// A screen in the main window. Refreshed each time it is shown, after the settings change, and when the
/// window comes back to the front after a while, so what it shows is what GitHub says now.
/// </summary>
public abstract class ScreenBase : UserControl
{
    protected ScreenBase(IShell shell)
    {
        Shell = shell;
        Focusable = false;
    }

    protected IShell Shell { get; }
    protected Workspace Workspace => Shell.Workspace;
    /// <summary>The current repository's settings. An empty one, with no folder, when none is chosen.</summary>
    protected RepositorySettings Repo => Shell.Workspace.Current;

    public bool NeedsRefresh { get; protected set; } = true;

    /// <summary>False for a screen whose content is the result of an action the user started, such as a scan.</summary>
    public virtual bool ReloadsOnReturn => true;

    /// <summary>When the screen last finished loading; MinValue until it has.</summary>
    public DateTime LastLoaded { get; private set; } = DateTime.MinValue;

    /// <summary>When the last load that finished began; MinValue until one has. Data older than this is not shown.</summary>
    public DateTime LastLoadBegan { get; private set; } = DateTime.MinValue;

    public bool IsOlderThan(TimeSpan age) => DateTime.UtcNow - LastLoaded > age;

    public void Invalidate() => NeedsRefresh = true;

    public async Task RefreshAsync(CancellationToken ct)
    {
        var began = DateTime.UtcNow;
        NeedsRefresh = false;
        await LoadAsync(ct);
        LastLoaded = DateTime.UtcNow;
        LastLoadBegan = began;
    }

    protected abstract Task LoadAsync(CancellationToken ct);

    /// <summary>
    /// Shows or hides a screen's link to the step that follows its own (issue 173): a sentence and a link named for
    /// the screen it opens, kept on the link for <see cref="OpenNextStep"/>. With no target the notice is hidden.
    /// </summary>
    protected static void ShowNextStep(Border notice, TextBlock text, Button link, Screen? target, string sentence)
    {
        notice.Visibility = target is null ? Visibility.Collapsed : Visibility.Visible;
        if (target is not { } screen) return;
        text.Text = sentence;
        var label = NextStep.Label(screen);
        link.Content = label;
        AutomationProperties.SetName(link, label);
        link.Tag = screen;
    }

    /// <summary>Opens the screen a next-step link was last shown for; with a number, Review picks that pull request.</summary>
    protected void OpenNextStep(object sender, int? pullRequest = null)
    {
        if ((sender as Button)?.Tag is Screen screen) Shell.Navigate(screen, pullRequest);
    }

    /// <summary>
    /// Shows a screen's link to the repository's board whenever one is named (issues 224 and 225), even when the board
    /// couldn't be read: the browser may be signed in where the app lacks the project scope.
    /// </summary>
    protected void ShowBoardLink(UIElement link) => link.Visibility = Workspace.Board is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>
    /// Opens the repository's board on GitHub. Whether its owner is a user or an organisation is read only when the
    /// link is pressed, so loading a screen reads nothing more.
    /// </summary>
    protected void OpenBoard()
    {
        if (Workspace.Board is not { } board) return;
        _ = Shell.RunAsync(async ct =>
        {
            bool organisation = string.Equals(await Workspace.GitHub.OwnerTypeAsync(board.Owner, ct), "Organization", StringComparison.OrdinalIgnoreCase);
            Shell.OpenUrl(BoardFeed.BoardUrl(board, organisation));
        });
    }

    /// <summary>
    /// Called on the shown screen when work in the busy strip ends, so buttons worked out while it ran are worked out
    /// again (issue 141).
    /// </summary>
    public virtual void WorkEnded() { }
}
