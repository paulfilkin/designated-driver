using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.Screens;

/// <summary>
/// Screen 6: back to main and pull, bring main into your other open pull requests' branches (issue 98), delete local
/// branches whose pull requests are merged, prune.
/// </summary>
public partial class TidyUpScreen : ScreenBase
{
    private GitStatus _status = new();
    private readonly List<CheckBox> _branchBoxes = [];
    private readonly List<CheckBox> _updateBoxes = [];

    public TidyUpScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);

    protected override async Task LoadAsync(CancellationToken ct)
    {
        _status = await Workspace.Git.StatusAsync(ct);
        bool onMain = _status.Branch == Repo.DefaultBranch;
        // Commits the local default branch has that GitHub lacks: a pull could merge GitHub's into them, so there is
        // none. On the default branch the button is off and Fix a problem moves them; from another branch it only
        // switches there (issue 164).
        int mainAhead = await Workspace.Git.DefaultBranchAheadAsync(Repo.DefaultBranch, ct);
        var action = LocalMain.TidyAction(onMain, mainAhead);
        var aheadText = string.Format(Strings.Tidy_MainAhead, Repo.DefaultBranch, mainAhead);
        MainStatusText.Text = action == TidyMainAction.SwitchOnly ? string.Format(Strings.Tidy_MainAheadElsewhere, _status.Branch, Repo.DefaultBranch, mainAhead)
            : onMain ? string.Format(Strings.Tidy_OnMain, Repo.DefaultBranch, _status.BehindUpstream)
            : string.Format(Strings.Tidy_OnBranch, _status.Branch, Repo.DefaultBranch);
        if (action == TidyMainAction.Off) MainStatusText.Text += "\n" + aheadText;
        if (!_status.IsClean) MainStatusText.Text += "\n" + string.Format(Strings.Tidy_Uncommitted, _status.Changes.Count);
        MainAheadLink.Visibility = LocalMain.TidyLinksToFix(onMain, mainAhead) ? Visibility.Visible : Visibility.Collapsed;
        var label = action == TidyMainAction.SwitchOnly ? string.Format(Strings.Tidy_SwitchOnly, Repo.DefaultBranch) : Strings.Tidy_SwitchAndPull;
        SwitchButton.Content = label;
        AutomationProperties.SetName(SwitchButton, label);
        AutomationProperties.SetHelpText(SwitchButton, action switch
        {
            TidyMainAction.SwitchOnly => string.Format(Strings.Tidy_SwitchOnlyHelp, Repo.DefaultBranch),
            TidyMainAction.Off => aheadText,
            _ => Strings.Tidy_SwitchAndPullHelp,
        });
        SwitchButton.IsEnabled = _status.IsClean && action != TidyMainAction.Off;

        var local = (await Workspace.Git.LocalBranchesAsync(ct)).Where(b => b != Repo.DefaultBranch).ToList();
        var merged = new HashSet<string>(await Workspace.GitHub.MergedBranchesAsync(ct), StringComparer.Ordinal);
        var mine = await Workspace.GitHub.MyPullRequestsAsync(ct);
        var open = new HashSet<string>(mine.Select(p => p.HeadRefName), StringComparer.Ordinal);

        var behindRows = await ShowBranchUpdatesAsync(mine, local, ct);
        // The navigation's badge: merged branches to delete plus branches behind main (issue 114).
        Shell.ShowCount(Screen.TidyUp, Attention.TidyUp(local, merged, _status.Branch, Repo.DefaultBranch, behindRows));

        BranchesPanel.Children.Clear();
        _branchBoxes.Clear();
        foreach (var branch in local)
        {
            bool isMerged = merged.Contains(branch);
            bool isCurrent = branch == _status.Branch;
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var box = new CheckBox
            {
                Content = new TextBlock { Text = branch, Style = (Style)FindResource("MonoText") },
                IsChecked = isMerged && !isCurrent,
                IsEnabled = !isCurrent,
                Tag = branch,
            };
            AutomationProperties.SetName(box, string.Format(Strings.Tidy_DeleteBranchName, branch));
            box.Checked += (_, _) => UpdateDeleteButton();
            box.Unchecked += (_, _) => UpdateDeleteButton();

            var tag = isCurrent ? UiHelpers.Tag(Strings.Tidy_Current, "InfoSoftBrush", "TertiaryBrush")
                    : isMerged ? UiHelpers.Tag(Strings.Tidy_Merged, "SuccessSoftBrush", "SuccessBrush")
                    : open.Contains(branch) ? UiHelpers.Tag(Strings.Tidy_OpenPullRequest, "QuaternarySofterBrush", "NeutralMutedBrush")
                    : UiHelpers.Tag(Strings.Tidy_NoPullRequest);
            Grid.SetColumn(tag, 1);
            row.Children.Add(box); row.Children.Add(tag);
            BranchesPanel.Children.Add(row);
            _branchBoxes.Add(box);
        }
        NoBranchesText.Visibility = local.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateDeleteButton();
    }

    // Your other branches (issue 98)

    /// <summary>
    /// Your open pull requests whose branch is behind origin/main, ticked unless they can't be updated here, with how
    /// far behind each is, and a note where the push may dismiss an approval under the default branch's rules.
    /// </summary>
    private async Task<List<BranchUpdateRow>> ShowBranchUpdatesAsync(List<GhPullRequest> mine, List<string> local, CancellationToken ct)
    {
        try { await Workspace.Git.FetchAsync(ct); }
        catch (CommandFailedException ex) { Workspace.Runner.Note(string.Format(Strings.Tidy_UpdateFetchFailed, ex.Message)); }

        var localSet = local.ToHashSet(StringComparer.Ordinal);
        var elsewhere = BranchUpdate.OtherWorktreeBranches(await Workspace.Git.WorktreeListAsync(ct), Repo.Folder);
        var behind = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pr in mine.Where(p => localSet.Contains(p.HeadRefName)))
            behind[pr.HeadRefName] = await Workspace.Git.BehindCountAsync(pr.HeadRefName, Repo.DefaultBranch, ct);

        // The rules are read only when an approval is at stake, as Review reads them (issue 96).
        var cost = new UpdateCost(Known: true, LastPushApproval: false, DismissesApprovals: false);
        if (mine.Any(p => p.ReviewDecision.Equals("APPROVED", StringComparison.OrdinalIgnoreCase)) && Repo.OwnerAndName.Length > 0)
        {
            var (status, rules) = await Workspace.GitHub.BranchRulesAsync(Repo.OwnerAndName, Repo.DefaultBranch, ct);
            cost = ReviewRules.CostOfUpdate(status == ApiStatus.Ok ? rules : null);
        }

        var rows = BranchUpdate.Rows(mine, localSet, elsewhere, behind, Repo.DefaultBranch, cost);
        UpdatePanel.Children.Clear();
        _updateBoxes.Clear();
        foreach (var row in rows)
        {
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = row.Branch, Style = (Style)FindResource("MonoText") });
            var detail = row.Behind is int n
                ? string.Format(Strings.Tidy_UpdateBehind, row.PullRequest, n, Repo.DefaultBranch)
                : string.Format(Strings.Tidy_UpdateBehindOnGitHub, row.PullRequest, Repo.DefaultBranch);
            var notes = new List<string> { detail };
            if (row.Block == BranchUpdateBlock.NotInClone) notes.Add(Strings.Tidy_UpdateNotInClone);
            if (row.Block == BranchUpdateBlock.InOtherWorktree) notes.Add(Strings.Tidy_UpdateInWorktree);
            if (row.MayDismissApproval && row.Tickable) notes.Add(Strings.Tidy_UpdateMayDismiss);
            lines.Children.Add(new TextBlock { Text = string.Join(" ", notes), Style = (Style)FindResource("HelperText"), TextWrapping = TextWrapping.Wrap });

            var box = new CheckBox { Content = lines, IsChecked = row.Tickable, IsEnabled = row.Tickable, Tag = row.Branch, Margin = new Thickness(0, 2, 0, 4) };
            AutomationProperties.SetName(box, string.Format(Strings.Tidy_UpdateBranchName, row.Branch));
            AutomationProperties.SetHelpText(box, string.Join(" ", notes));
            box.Checked += (_, _) => UpdateUpdateButton();
            box.Unchecked += (_, _) => UpdateUpdateButton();
            UpdatePanel.Children.Add(box);
            _updateBoxes.Add(box);
        }
        UpdateNoneText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateUpdateButton();
        return rows;
    }

    private IEnumerable<string> TickedUpdates => _updateBoxes.Where(b => b.IsChecked == true && b.IsEnabled).Select(b => (string)b.Tag);

    private void UpdateUpdateButton() => UpdateButton.IsEnabled = TickedUpdates.Any();

    /// <summary>Merges origin/main into each ticked branch and pushes it, then returns to main and says what became of each.</summary>
    private void UpdateBranches_Click(object sender, RoutedEventArgs e)
    {
        var branches = TickedUpdates.ToList();
        if (branches.Count == 0) return;
        if (!_status.IsClean) { Shell.ShowError(string.Format(Strings.Tidy_UpdateUncommitted, _status.Changes.Count)); return; }
        if (!Shell.Confirm(string.Format(Strings.Tidy_ConfirmUpdate, Repo.DefaultBranch, string.Join("\n", branches)), Strings.Tidy_UpdateTicked)) return;

        _ = Shell.RunAsync(async ct =>
        {
            var results = await new BranchUpdater(Workspace.Git).UpdateAsync(branches, Repo.DefaultBranch, ct);
            var lines = results.Select(r => BranchUpdater.Describe(r, Repo.DefaultBranch)).ToList();
            int updated = results.Count(r => r.Outcome == BranchUpdateOutcome.Updated);
            Shell.Announce(string.Format(Strings.Tidy_UpdateDone, updated, branches.Count));
            await RefreshAsync(ct);
            Shell.ShowInfo(string.Join("\n\n", lines));
        });
    }

    private IEnumerable<string> Ticked => _branchBoxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag);

    private void UpdateDeleteButton() => DeleteButton.IsEnabled = Ticked.Any();

    private void SwitchAndPull_Click(object sender, RoutedEventArgs e)
    {
        _ = Shell.RunAsync(async ct =>
        {
            // Counted again before anything runs: a commit may have been made on the default branch since the screen
            // loaded (issue 164).
            bool onMain = _status.Branch == Repo.DefaultBranch;
            int ahead = await Workspace.Git.DefaultBranchAheadAsync(Repo.DefaultBranch, ct);
            var action = LocalMain.TidyAction(onMain, ahead);
            if (action == TidyMainAction.Off)
            {
                await RefreshAsync(ct);
                throw new InvalidOperationException(string.Format(Strings.Tidy_MainAhead, Repo.DefaultBranch, ahead));
            }

            if (!onMain) await Workspace.Git.SwitchAsync(Repo.DefaultBranch, ct);
            if (action == TidyMainAction.SwitchOnly)
            {
                Shell.Announce(string.Format(Strings.Tidy_SwitchedOnly, Repo.DefaultBranch, ahead));
            }
            else
            {
                await Workspace.Git.PullAsync(ct);
                Shell.Announce(string.Format(Strings.Tidy_SwitchedAndPulled, Repo.DefaultBranch));
            }
            await RefreshAsync(ct);
        });
    }

    private void OpenFixProblem_Click(object sender, RoutedEventArgs e) => Shell.Navigate(Screen.FixProblem);

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var branches = Ticked.ToList();
        if (branches.Count == 0) return;
        var message = string.Format(Strings.Tidy_ConfirmDelete, branches.Count, string.Join("\n", branches));
        if (!Shell.Confirm(message, Strings.Tidy_DeleteTicked)) return;

        _ = Shell.RunAsync(async ct =>
        {
            foreach (var branch in branches) await Workspace.Git.DeleteBranchAsync(branch, ct);
            await Workspace.Git.PruneAsync(ct);
            Shell.Announce(string.Format(Strings.Tidy_Deleted, branches.Count));
            await RefreshAsync(ct);
        });
    }

    private void Prune_Click(object sender, RoutedEventArgs e)
    {
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.Git.PruneAsync(ct);
            Shell.Announce(Strings.Tidy_Pruned);
            await RefreshAsync(ct);
        });
    }
}
