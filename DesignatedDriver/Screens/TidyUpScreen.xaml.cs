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
/// Screen 6: back to main and pull, bring main into your other open pull requests' branches (issue 98), switch to a
/// branch that already exists (issue 166), delete local branches whose pull requests are merged, removing the worktree
/// of one checked out in another worktree first (issue 206), prune.
/// </summary>
public partial class TidyUpScreen : ScreenBase
{
    private GitStatus _status = new();
    private readonly List<CheckBox> _branchBoxes = [];
    private readonly List<CheckBox> _updateBoxes = [];
    // Each listed branch's pull request, for the words after the update (issue 210).
    private readonly Dictionary<string, int> _updatePullRequests = new(StringComparer.Ordinal);
    private Dictionary<string, WorktreeState> _worktrees = new(StringComparer.Ordinal);

    public TidyUpScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);
    private void NextLink_Click(object sender, RoutedEventArgs e) => OpenNextStep(sender);

    protected override async Task LoadAsync(CancellationToken ct)
    {
        // The fetch comes first, so the count behind GitHub is of GitHub's copy as it is now: straight after a merge
        // on Review, which doesn't fetch, the status alone said 0 (issue 175). A failure is noted and the screen
        // still loads.
        var (status, fetchError) = await Workspace.Git.StatusAfterFetchAsync(ct);
        _status = status;
        if (fetchError.Length > 0) Workspace.Runner.Note(string.Format(Strings.Tidy_UpdateFetchFailed, fetchError));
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
        // A branch is merged when its tip is what a merged pull request merged, not when only its name matches: one
        // with commits made since is tagged with their count and left unticked (issue 167).
        var mergedInfo = await MergedBranchReader.ReadAsync(Workspace.Git, await Workspace.GitHub.MyMergedPullRequestsAsync(ct), local, ct);
        var merged = mergedInfo.Where(m => MergedBranch.Ticked(m.Value.State)).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var mine = await Workspace.GitHub.MyPullRequestsAsync(ct);
        var open = new HashSet<string>(mine.Select(p => p.HeadRefName), StringComparer.Ordinal);

        // Branches checked out in another worktree: they can't be updated here, or switched to (issues 98 and 166).
        // Delete removes the worktree first when it can; one it can't is held back, unticked (issue 206).
        var worktrees = await new BranchDeleter(Workspace.Git).ReadAsync(Repo.Folder, ct);
        _worktrees = worktrees;
        var elsewhere = worktrees.Keys.ToHashSet(StringComparer.Ordinal);
        var held = worktrees.Where(w => w.Value.Hold != WorktreeHold.None).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
        var behindRows = await ShowBranchUpdatesAsync(mine, local, elsewhere, ct);
        // The navigation's badge: merged branches to delete plus branches behind main (issue 114). A merged branch
        // held by its worktree can't be deleted here, so it isn't counted.
        int toTidy = Attention.TidyUp(local, merged.Except(held).ToHashSet(StringComparer.Ordinal), _status.Branch, Repo.DefaultBranch, behindRows);
        Shell.ShowCount(Screen.TidyUp, toTidy);
        // On main, pulled, with nothing to delete or update: a link to Start work, the step that follows (issue 173).
        var next = NextStep.TidyUpDone(onMain, _status.BehindUpstream, mainAhead, _status.IsClean, toTidy) ? NextStep.After(WorkflowStep.TidiedUp, Workspace.Role) : null;
        ShowNextStep(NextNotice, NextText, NextLink, next, NextStep.Text(WorkflowStep.TidiedUp, Screen.StartWork, Repo.DefaultBranch));

        BranchesPanel.Children.Clear();
        _branchBoxes.Clear();
        bool heldByChanges = false;
        foreach (var branch in local)
        {
            bool isMerged = merged.Contains(branch);
            bool isCurrent = branch == _status.Branch;
            bool isHeld = held.Contains(branch);
            var worktreeNote = worktrees.TryGetValue(branch, out var wt) ? Worktrees.Note(wt.Worktree, wt.Hold, wt.Changes) : "";
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Switch, on every row but the current branch's; off with the reason as its help text (issue 166).
            var block = BranchSwitch.Block(isCurrent, _status.IsClean, elsewhere.Contains(branch));
            if (BranchSwitch.ShowsLink(block))
            {
                var captured = branch;
                var link = UiHelpers.LinkButton(Strings.Tidy_Switch, () => SwitchTo(captured), string.Format(Strings.Tidy_SwitchOnly, branch));
                link.IsEnabled = BranchSwitch.CanSwitch(block);
                link.Margin = new Thickness(10, 0, 10, 0);
                AutomationProperties.SetHelpText(link, block switch
                {
                    BranchSwitchBlock.InOtherWorktree => string.Format(Strings.Tidy_SwitchInWorktree, branch),
                    BranchSwitchBlock.Uncommitted => string.Format(Strings.Tidy_SwitchUncommitted, _status.Changes.Count),
                    _ => string.Format(Strings.Tidy_SwitchOnlyHelp, branch),
                });
                Grid.SetColumn(link, 1);
                row.Children.Add(link);
                heldByChanges |= block == BranchSwitchBlock.Uncommitted;
            }

            var box = new CheckBox
            {
                Content = new TextBlock { Text = branch, Style = (Style)FindResource("MonoText") },
                IsChecked = isMerged && !isCurrent && !isHeld,
                IsEnabled = !isCurrent && !isHeld,
                Tag = branch,
            };
            AutomationProperties.SetName(box, string.Format(Strings.Tidy_DeleteBranchName, branch));
            if (worktreeNote.Length > 0) AutomationProperties.SetHelpText(box, worktreeNote);
            box.Checked += (_, _) => UpdateDeleteButton();
            box.Unchecked += (_, _) => UpdateDeleteButton();

            var tag = isCurrent ? UiHelpers.Tag(Strings.Tidy_Current, "InfoSoftBrush", "TertiaryBrush")
                    : isMerged ? UiHelpers.Tag(Strings.Tidy_Merged, "SuccessSoftBrush", "SuccessBrush")
                    : mergedInfo.TryGetValue(branch, out var info) ? UiHelpers.Tag(info.State == MergedBranchState.CommitsSince ? string.Format(Strings.Tidy_MergedSince, info.Since) : Strings.Tidy_MergedChanged, "QuaternarySoftestBrush", "NeutralMutedBrush")
                    : open.Contains(branch) ? UiHelpers.Tag(Strings.Tidy_OpenPullRequest, "QuaternarySofterBrush", "NeutralMutedBrush")
                    : UiHelpers.Tag(Strings.Tidy_NoPullRequest);
            Grid.SetColumn(tag, 2);
            row.Children.Add(box); row.Children.Add(tag);
            BranchesPanel.Children.Add(row);
            // A branch in another worktree keeps its link off whatever is committed, so the row says why, names the
            // worktree's folder, and says whether Delete removes it or why it can't (issue 206).
            if (block == BranchSwitchBlock.InOtherWorktree)
                BranchesPanel.Children.Add(new TextBlock { Text = worktreeNote.Length > 0 ? worktreeNote : string.Format(Strings.Tidy_SwitchInWorktree, branch), Style = (Style)FindResource("HelperText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 0, 0, 4) });
            _branchBoxes.Add(box);
        }
        NoBranchesText.Visibility = local.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Your open pull requests whose branch isn't in this clone: fetched and checked out from here (issue 166).
        var missing = BranchSwitch.NotInClone(mine, local.ToHashSet(StringComparer.Ordinal), Repo.DefaultBranch);
        bool canFetch = BranchSwitch.CanFetchAndSwitch(_status.IsClean);
        MissingPanel.Children.Clear();
        foreach (var item in missing)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = item.Branch, Style = (Style)FindResource("MonoText"), VerticalAlignment = VerticalAlignment.Center });

            var captured = item.Branch;
            var link = UiHelpers.LinkButton(Strings.Tidy_FetchAndSwitch, () => FetchAndSwitchTo(captured), string.Format(Strings.Tidy_FetchAndSwitchName, item.Branch));
            link.IsEnabled = canFetch;
            link.Margin = new Thickness(10, 0, 10, 0);
            AutomationProperties.SetHelpText(link, canFetch ? string.Format(Strings.Tidy_FetchAndSwitchHelp, item.Branch) : string.Format(Strings.Tidy_SwitchUncommitted, _status.Changes.Count));
            Grid.SetColumn(link, 1);
            row.Children.Add(link);

            var tag = UiHelpers.Tag(string.Format(Strings.Tidy_PullRequestNumber, item.PullRequest), "QuaternarySofterBrush", "NeutralMutedBrush");
            Grid.SetColumn(tag, 2);
            row.Children.Add(tag);
            MissingPanel.Children.Add(row);
        }
        MissingHeading.Visibility = MissingPanel.Visibility = missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        heldByChanges |= missing.Count > 0 && !canFetch;
        SwitchOffText.Text = string.Format(Strings.Tidy_SwitchUncommitted, _status.Changes.Count);
        SwitchOffText.Visibility = heldByChanges ? Visibility.Visible : Visibility.Collapsed;
        UpdateDeleteButton();
    }

    // Going back to a branch (issue 166)

    /// <summary>
    /// The working tree is read again at the press: a file may have changed since the screen loaded, and a switch
    /// with uncommitted changes would carry them to the other branch.
    /// </summary>
    private async Task MustBeCleanAsync(CancellationToken ct)
    {
        var now = await Workspace.Git.StatusAsync(ct);
        if (now.IsClean) return;
        await RefreshAsync(ct);
        throw new InvalidOperationException(string.Format(Strings.Tidy_SwitchUncommitted, now.Changes.Count));
    }

    /// <summary>
    /// Switches to a local branch. Nothing is pulled: when the branch is behind its copy on GitHub, as of the fetch
    /// the screen made when it loaded, the message counts the commits and names Save and share's pull (issue 165).
    /// </summary>
    private void SwitchTo(string branch)
    {
        _ = Shell.RunAsync(async ct =>
        {
            await MustBeCleanAsync(ct);
            await Workspace.Git.SwitchAsync(branch, ct);
            var now = await Workspace.Git.StatusAsync(ct);
            Shell.Announce(now.HasUpstream && UpstreamSync.HoldsPush(now.BehindUpstream)
                ? string.Format(Strings.Tidy_SwitchedBehind, branch, now.BehindUpstream, now.Upstream)
                : string.Format(Strings.Tidy_Switched, branch));
            await RefreshAsync(ct);
        });
    }

    /// <summary>Fetches, then makes a local branch from origin's copy of a pull request's branch, tracking it.</summary>
    private void FetchAndSwitchTo(string branch)
    {
        _ = Shell.RunAsync(async ct =>
        {
            await MustBeCleanAsync(ct);
            await Workspace.Git.FetchAsync(ct);
            await Workspace.Git.SwitchTrackingAsync(branch, ct);
            Shell.Announce(string.Format(Strings.Tidy_FetchedAndSwitched, branch));
            await RefreshAsync(ct);
        });
    }

    // Your other branches (issue 98)

    /// <summary>
    /// Your open pull requests whose branch is behind origin/main, ticked unless they can't be updated here, with how
    /// far behind each is, and a note where the push may dismiss an approval under the default branch's rules. The
    /// load has fetched already (issue 175).
    /// </summary>
    private async Task<List<BranchUpdateRow>> ShowBranchUpdatesAsync(List<GhPullRequest> mine, List<string> local, HashSet<string> elsewhere, CancellationToken ct)
    {
        var localSet = local.ToHashSet(StringComparer.Ordinal);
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
        _updatePullRequests.Clear();
        foreach (var row in rows)
        {
            _updatePullRequests[row.Branch] = row.PullRequest;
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

        var pullRequests = new Dictionary<string, int>(_updatePullRequests, StringComparer.Ordinal);
        _ = Shell.RunAsync(async ct =>
        {
            var results = await new BranchUpdater(Workspace.Git).UpdateAsync(branches, Repo.DefaultBranch, ct);
            var lines = results.Select(r => BranchUpdater.Describe(r, Repo.DefaultBranch, pullRequests.TryGetValue(r.Branch, out var n) ? n : null)).ToList();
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
                // A fast-forward only, whatever the machine's pull settings (issue 176). Git refuses when a commit
                // reached the local default branch after the count above: the reload shows the link to Fix a problem.
                int refused = await Workspace.Git.PullDefaultBranchAsync(Repo.DefaultBranch, ct);
                if (refused > 0)
                {
                    await RefreshAsync(ct);
                    throw new InvalidOperationException(string.Format(Strings.Tidy_MainAhead, Repo.DefaultBranch, refused));
                }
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
        // The worktrees Delete removes first, named so nothing goes unseen (issue 206). A prunable one has no folder.
        var removing = branches.Where(b => _worktrees.TryGetValue(b, out var w) && !w.Worktree.Prunable).Select(b => _worktrees[b].Worktree.Path).ToList();
        if (removing.Count > 0) message += "\n\n" + string.Format(Strings.Tidy_ConfirmDeleteWorktrees, string.Join("\n", removing));
        if (!Shell.Confirm(message, Strings.Tidy_DeleteTicked)) return;

        _ = Shell.RunAsync(async ct =>
        {
            // Each branch goes ahead whatever became of the one before, and the worktrees are read again at the press.
            var results = await new BranchDeleter(Workspace.Git).DeleteAsync(branches, Repo.Folder, ct);
            await Workspace.Git.PruneAsync(ct);
            int deleted = results.Count(r => r.Outcome == BranchDeleteOutcome.Deleted);
            int removed = results.Count(r => r.Worktree.Length > 0);
            Shell.Announce(deleted < branches.Count ? string.Format(Strings.Tidy_DeletedSome, deleted, branches.Count)
                : removed > 0 ? string.Format(Strings.Tidy_DeletedWorktrees, deleted, removed)
                : string.Format(Strings.Tidy_Deleted, deleted));
            await RefreshAsync(ct);
            var failed = results.Where(r => r.Outcome != BranchDeleteOutcome.Deleted).Select(BranchDeleter.Describe).ToList();
            if (failed.Count > 0) Shell.ShowInfo(string.Join("\n\n", failed));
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
