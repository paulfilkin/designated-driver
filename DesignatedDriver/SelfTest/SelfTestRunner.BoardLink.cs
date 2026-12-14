using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DesignatedDriver.Core;
using DesignatedDriver.Screens;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The link to the repository's board (issue 224): shown on Triage and Start work whenever a board is named, and
/// opening it under users/ or orgs/ as its owner's type, read only when the link is pressed.
/// </summary>
public static partial class SelfTestRunner
{
    private static void BoardLinkChecks(Action<bool, string> check)
    {
        check(BoardFeed.BoardUrl(new BoardReference("paulfilkin", 8), false) == "https://github.com/users/paulfilkin/projects/8"
            && BoardFeed.BoardUrl(new BoardReference("example-org", 3), true) == "https://github.com/orgs/example-org/projects/3",
            "Board link: the board is under users/ for a user's board and orgs/ for an organisation's");

        if (Application.Current is null)
        {
            check(true, "Board link: no WPF application, so the screen checks were skipped");
            return;
        }

        // A repository with the board named in its settings, and one with none. The board's owner is an organisation.
        (StubShell Shell, RecordingRunner Runner) ShellFor(bool board)
        {
            var repo = new RepositorySettings { Owner = "example-org", Name = "example-app" };
            if (board) { repo.BoardOwner = "example-org"; repo.BoardNumber = 3; }
            var runner = new RecordingRunner
            {
                Respond = (exe, a) => a.Count > 1 && a[0] == "api" && a[1] == "users/example-org" ? RecordingRunner.Ok(exe, a, "Organization\n") : null,
            };
            return (new StubShell(new Workspace(new Settings { Current = repo.OwnerAndName, Repositories = [repo] }, runner)) { RunsActions = true }, runner);
        }

        foreach (var (name, build) in new (string, Func<StubShell, ScreenBase>)[] { ("Triage", s => new TriageScreen(s)), ("Start work", s => new StartWorkScreen(s)) })
        {
            var (withBoard, runner) = ShellFor(board: true);
            var screen = build(withBoard);
            // The link is set first in the load, so it holds even if the stand-in gh's empty answers stop the load later.
            try { screen.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception) { }
            var link = screen.FindName("BoardLink") as Button;
            check(link is { Visibility: Visibility.Visible } && !runner.Calls.Any(c => c.Arguments.Contains("users/example-org")),
                $"Board link: {name} shows the link when a board is named, and reads nothing more to show it");
            link?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            check(withBoard.Opened.SequenceEqual(["https://github.com/orgs/example-org/projects/3"]),
                $"Board link: {name}'s link reads the owner's type when pressed and opens an organisation's board under orgs/");

            var (none, _) = ShellFor(board: false);
            var bare = build(none);
            try { bare.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch (Exception) { }
            check(bare.FindName("BoardLink") is Button { Visibility: Visibility.Collapsed },
                $"Board link: {name} hides the link when no board is named");
        }
    }
}
