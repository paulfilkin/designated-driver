using System.IO;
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
/// Screen 7: the common situations from Working with Git.md, section 8. Each card says whether it applies
/// to the branch right now and only then offers its action.
/// </summary>
public partial class FixProblemScreen : ScreenBase
{
    private GitStatus _status = new();
    private AheadBehind _aheadBehind = new(0, 0);
    private GhPullRequest? _pullRequest;
    private bool _mergeInProgress;
    private List<string> _moveCommits = [];
    private readonly List<CheckBox> _discardBoxes = [];
    // Conflicted files where both sides only added lines, resolved ready for Keep both (issue 132).
    private readonly Dictionary<string, KeptBothFile> _keepBoth = new(StringComparer.Ordinal);
    // What each side did in each conflicted file, while the merge brings main in (issue 210).
    private readonly Dictionary<string, string> _conflictText = new(StringComparer.Ordinal);

    public FixProblemScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);

    private bool OnMain => _status.Branch == Repo.DefaultBranch;

    protected override async Task LoadAsync(CancellationToken ct)
    {
        _status = await Workspace.Git.StatusAsync(ct);
        _mergeInProgress = await Workspace.Git.IsMergeInProgressAsync(ct);
        // Keep both is offered only while the file still has its markers, so edits made by hand are never overwritten.
        _keepBoth.Clear();
        _conflictText.Clear();
        if (_mergeInProgress)
        {
            foreach (var file in _status.Changes.Where(c => c.Code == "UU" && StillMarked(c.Path)))
                if (await Workspace.Git.KeepBothAsync(file.Path, Repo.DefaultBranch, ct) is { } kept) _keepBoth[file.Path] = kept;
            // Each file in words, only when the other side is main's, so "main" in them is true (issue 210).
            if (_status.Changes.Any(c => c.IsConflict) && await Workspace.Git.IsMergingDefaultBranchAsync(Repo.DefaultBranch, ct))
                foreach (var described in await Workspace.Git.DescribeConflictsAsync(Repo.DefaultBranch, ct)) _conflictText[described.Path] = described.Description;
        }
        await Workspace.Git.FetchAsync(ct);
        _aheadBehind = await Workspace.Git.AheadBehindAsync(Repo.DefaultBranch, ct);
        _pullRequest = OnMain ? null : await Workspace.GitHub.PullRequestForBranchAsync(_status.Branch, ct);
        // The commits on main that origin/main lacks, which the move card lists and takes to the new branch (issue 157).
        _moveCommits = OnMain && _aheadBehind.Ahead > 0 ? await Workspace.Git.CommitSubjectsSinceAsync(Repo.DefaultBranch, ct) : [];
        var lastCommit = await Workspace.Git.LastCommitSubjectAsync(ct);
        bool lastIsMerge = lastCommit.Length > 0 && await Workspace.Git.LastCommitIsMergeAsync(ct);

        ShowSituation();
        ShowConflict();
        ShowMove();
        ShowDiscard();
        ShowUndo(lastCommit, lastIsMerge);
        ShowBehind();
        ShowBoardSetup();
        ShowNext();
    }

    // The step just done here, a move or a finished merge, and whether Submit started that merge. The reload an
    // action ends with shows the link to the screen that follows; the next reload hides it (issue 173).
    private WorkflowStep? _doneStep;
    private bool _doneFromSubmit;

    private void ShowNext()
    {
        var step = _doneStep;
        _doneStep = null;
        var next = step is { } done ? NextStep.After(done, Workspace.Role, mergeStartedOnSubmit: _doneFromSubmit) : null;
        ShowNextStep(NextNotice, NextText, NextLink, next, step is { } said && next is { } target ? NextStep.Text(said, target, Repo.DefaultBranch) : "");
    }

    private void NextLink_Click(object sender, RoutedEventArgs e) => OpenNextStep(sender);

    // 6. The board's workflows (issue 100); set-up and Check add the columns (issue 154)

    private void ShowBoardSetup()
    {
        BoardStep2Text.Text = string.Format(Strings.Fix_BoardStep2, BoardFeed.AutoAddFilter);
        bool hasBoard = Workspace.Board is not null;
        BoardSetupButtons.Visibility = hasBoard ? Visibility.Visible : Visibility.Collapsed;
        BoardSetupNote.Text = hasBoard ? "" : Strings.Fix_BoardNone;
        BoardSetupNote.Visibility = hasBoard ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Opens the board's Workflows page on GitHub, a user's board or an organisation's.</summary>
    private void OpenBoardWorkflows_Click(object sender, RoutedEventArgs e)
    {
        if (Workspace.Board is not { } board) return;
        _ = Shell.RunAsync(async ct =>
        {
            bool organisation = string.Equals(await Workspace.GitHub.OwnerTypeAsync(board.Owner, ct), "Organization", StringComparison.OrdinalIgnoreCase);
            Shell.OpenUrl(BoardFeed.WorkflowsUrl(board, organisation));
        });
    }

    private void ShowSituation()
    {
        var lines = new List<string> { string.Format(Strings.Fix_OnBranch, _status.Branch) };
        lines.Add(_status.IsClean ? Strings.Fix_NoChanges : string.Format(Strings.Fix_Changes, _status.Changes.Count));
        int conflicted = _status.Changes.Count(c => c.IsConflict);
        if (conflicted > 0) lines.Add(string.Format(Strings.Fix_Conflicted, conflicted));
        if (!OnMain) lines.Add(string.Format(Strings.Fix_AheadBehind, _aheadBehind.Ahead, _aheadBehind.Behind, Repo.DefaultBranch));
        // Commits on the default branch that origin's lacks need the move card below, so the summary counts them (issue 164).
        bool mainAhead = LocalMain.ShowsInSummary(OnMain, _aheadBehind.Ahead);
        if (mainAhead) lines.Add(string.Format(Strings.Fix_MainAhead, _aheadBehind.Ahead, Repo.DefaultBranch));
        if (_pullRequest is not null) lines.Add(string.Format(Strings.Fix_HasPullRequest, _pullRequest.Number));

        bool anything = conflicted > 0 || (OnMain && !_status.IsClean) || mainAhead || (!OnMain && _aheadBehind.Behind > 0);
        if (!anything && _status.IsClean) lines.Add(Strings.Fix_NothingWrong);
        SituationText.Text = string.Join("\n", lines);
        SituationNotice.Style = (Style)FindResource(conflicted > 0 ? "DangerNoticeStyle" : anything ? "WarningNoticeStyle" : "NoticeStyle");
    }

    // 5. Conflict

    private void ShowConflict()
    {
        var conflicted = _status.Changes.Where(c => c.IsConflict).ToList();
        // A merge whose files are all resolved and staged (by Keep both, or git add by hand) still needs Finish the merge.
        ConflictCard.Visibility = conflicted.Count > 0 || _mergeInProgress ? Visibility.Visible : Visibility.Collapsed;
        NotAMergeText.Visibility = conflicted.Count > 0 && !_mergeInProgress ? Visibility.Visible : Visibility.Collapsed;
        AbortMergeButton.Visibility = _mergeInProgress ? Visibility.Visible : Visibility.Collapsed;
        ConflictFilesPanel.Children.Clear();
        foreach (var file in conflicted)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var path = UiHelpers.Text(file.Path, "MonoText");
            path.VerticalAlignment = VerticalAlignment.Center;
            var captured = file.Path;
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            if (_keepBoth.TryGetValue(file.Path, out var kept))
            {
                var keep = UiHelpers.LinkButton(string.Format(Strings.Fix_KeepBoth, Repo.DefaultBranch), () => KeepBoth(kept), string.Format(Strings.Fix_KeepBothFor, file.Path, Repo.DefaultBranch));
                keep.Margin = new Thickness(0, 0, 16, 0);
                actions.Children.Add(keep);
            }
            actions.Children.Add(UiHelpers.LinkButton(Strings.Fix_OpenInEditor, () => Shell.OpenUrl(Path.Combine(Repo.Folder, captured)), string.Format(Strings.Fix_OpenInEditorFor, file.Path)));
            Grid.SetColumn(actions, 1);
            row.Children.Add(path); row.Children.Add(actions);
            AutomationProperties.SetName(row, $"{Strings.Save_FileConflict} {file.Path}");
            ConflictFilesPanel.Children.Add(row);
            // What each side did in the file, under its row (issue 210).
            if (_conflictText.TryGetValue(file.Path, out var said))
            {
                var described = new TextBlock { Text = said, Style = (Style)FindResource("HelperText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
                AutomationProperties.SetName(described, $"{file.Path}: {said}");
                ConflictFilesPanel.Children.Add(described);
            }
        }
    }

    /// <summary>Whether a conflicted file still has its markers, so nothing has been resolved in it by hand yet.</summary>
    private bool StillMarked(string path)
    {
        var full = Path.Combine(Repo.Folder, path);
        try { return File.Exists(full) && ConflictMarkers.HasMarkers(File.ReadAllText(full)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Writes the file with both sides kept, main's first, and stages it, which marks it resolved (issue 132). Finish the merge then commits it.</summary>
    private void KeepBoth(KeptBothFile file)
    {
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.Git.WriteKeptBothAsync([file], ct);
            Shell.Announce(string.Format(Strings.Fix_DidKeepBoth, file.Path, Repo.DefaultBranch));
            await RefreshAsync(ct);
        });
    }

    private void FinishMerge_Click(object sender, RoutedEventArgs e)
    {
        // Refuse while any conflicted file still has markers: committing them would put the markers into main.
        foreach (var file in _status.Changes.Where(c => c.IsConflict))
        {
            var full = Path.Combine(Repo.Folder, file.Path);
            if (!File.Exists(full)) continue;
            var text = File.ReadAllText(full);
            if (ConflictMarkers.HasMarkers(text))
            {
                Shell.ShowError(string.Format(Strings.Fix_MarkersRemain, file.Path, string.Join(", ", ConflictMarkers.StartLines(text))));
                return;
            }
        }
        if (!Shell.Confirm(Strings.Fix_ConfirmFinish, Strings.Fix_FinishMerge)) return;

        bool first = !_status.HasUpstream;
        var branch = _status.Branch;
        bool merge = _mergeInProgress;
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.Git.AddAllAsync(ct);
            if (merge) await Workspace.Git.CommitMergeAsync(ct);
            else await Workspace.Git.CommitAsync(Strings.Fix_ResolveCommitMessage + "\n", ct);
            await Workspace.Git.PushAsync(branch, first, ct);
            // The link that follows goes back to Submit when its update started this merge (issue 173).
            _doneFromSubmit = NextStep.StartedOnSubmit(Workspace.MergeStartedOnSubmit, Repo.OwnerAndName, branch);
            Workspace.MergeStartedOnSubmit = "";
            _doneStep = WorkflowStep.MergeFinished;
            Shell.Announce(Strings.Fix_DidFinish);
            await RefreshAsync(ct);
        });
    }

    private void AbortMerge_Click(object sender, RoutedEventArgs e)
    {
        if (!Shell.Confirm(Strings.Fix_ConfirmAbort, Strings.Fix_AbortMerge)) return;
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.Git.AbortMergeAsync(ct);
            Workspace.MergeStartedOnSubmit = "";
            Shell.Announce(Strings.Fix_DidAbort);
            await RefreshAsync(ct);
        });
    }

    // 1. Changes made on main

    private void ShowMove()
    {
        var state = MoveFromMain.State(OnMain, _mergeInProgress, _status.HasConflicts, !_status.IsClean, _aheadBehind.Ahead);
        bool applies = state == MoveState.Applies;
        MovePanel.Visibility = applies ? Visibility.Visible : Visibility.Collapsed;
        MoveWhat.Text = applies ? MoveFromMain.What(_status.Changes.Count, _moveCommits, Repo.DefaultBranch) : "";
        MoveNote.Text = state switch
        {
            MoveState.Applies => "",
            MoveState.NotOnMain => string.Format(Strings.Fix_MoveNotOnMain, _status.Branch, Repo.DefaultBranch),
            MoveState.Merging => Strings.Fix_MoveMerging,
            _ => string.Format(Strings.Fix_MoveNoChanges, Repo.DefaultBranch),
        };
        MoveNote.Visibility = applies ? Visibility.Collapsed : Visibility.Visible;
        if (applies && BranchNameBox.Text.Length == 0) BranchNameBox.Text = "feature/";
        UpdateMoveButton();
    }

    private void BranchNameBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateMoveButton();

    private void UpdateMoveButton()
    {
        var name = BranchNameBox.Text.Trim();
        MoveButton.IsEnabled = name.Length > 0 && !name.EndsWith('/') && name != Repo.DefaultBranch;
        // A name Guard would fail the pull request for gets Start work's note; the move stays on (issue 168).
        bool note = BranchNames.ShowsConventionNote(name, OwnConventions.HoldsBranchNames(Workspace.Manifest, Repo));
        BranchNameNote.Text = note ? Strings.StartWork_BranchConvention : "";
        BranchNameNote.Visibility = note ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WriteIssue_Click(object sender, RoutedEventArgs e) => Shell.NavigateToNewIssue();

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        var branch = BranchNameBox.Text.Trim();
        var commits = _moveCommits;
        var main = Repo.DefaultBranch;
        if (!Shell.Confirm(MoveFromMain.Confirm(branch, _status.Changes.Count, commits, main), Strings.Fix_Move)) return;
        _ = Shell.RunAsync(async ct =>
        {
            if (!await Workspace.Git.IsValidBranchNameAsync(branch, ct)) throw new InvalidOperationException(string.Format(Strings.StartWork_BranchInvalid, branch));
            if (await Workspace.Git.LocalBranchExistsAsync(branch, ct)) throw new InvalidOperationException(string.Format(Strings.StartWork_BranchExists, branch));
            await Workspace.Git.MoveToNewBranchAsync(branch, main, MoveFromMain.ResetsMain(commits.Count), ct);
            BranchNameBox.Clear();
            _doneStep = WorkflowStep.MovedFromMain;
            // What Save and share has to commit or push has changed: its badge is read again (issue 174).
            Shell.RecountAfter(CountedAction.Moved);
            Shell.Announce(MoveFromMain.Done(branch, commits.Count, main));
            await RefreshAsync(ct);
        });
    }

    // 2. Throw changes away

    private void ShowDiscard()
    {
        var files = _status.Changes.Where(c => !c.IsConflict).ToList();
        DiscardNone.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DiscardPanel.Visibility = files.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        DiscardFilesPanel.Children.Clear();
        _discardBoxes.Clear();
        TickAllBox.IsChecked = false;
        foreach (var file in files)
        {
            var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var box = new CheckBox { Content = new TextBlock { Text = file.Path, Style = (Style)FindResource("MonoText") }, Tag = file };
            AutomationProperties.SetName(box, string.Format(Strings.Fix_DiscardFileName, file.Path));
            box.Checked += (_, _) => UpdateDiscardButton();
            box.Unchecked += (_, _) => UpdateDiscardButton();
            var tag = UiHelpers.Tag(file.IsUntracked ? Strings.Save_FileNew : Strings.Save_FileModified);
            Grid.SetColumn(tag, 1);
            row.Children.Add(box); row.Children.Add(tag);
            DiscardFilesPanel.Children.Add(row);
            _discardBoxes.Add(box);
        }
        UpdateDiscardButton();
    }

    private IEnumerable<ChangedFile> TickedFiles => _discardBoxes.Where(b => b.IsChecked == true).Select(b => (ChangedFile)b.Tag);

    private void UpdateDiscardButton() => DiscardButton.IsEnabled = TickedFiles.Any();

    private void TickAll_Click(object sender, RoutedEventArgs e)
    {
        bool tick = TickAllBox.IsChecked == true;
        foreach (var box in _discardBoxes) box.IsChecked = tick;
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        var files = TickedFiles.ToList();
        if (files.Count == 0) return;
        var tracked = files.Where(f => !f.IsUntracked).Select(f => f.Path).ToList();
        var untracked = files.Where(f => f.IsUntracked).Select(f => f.Path).ToList();
        var shown = string.Join("\n", files.Select(f => f.Path).Take(25));
        if (files.Count > 25) shown += "\n" + string.Format(Strings.Save_AndMore, files.Count - 25);
        var message = string.Format(Strings.Fix_ConfirmDiscard, files.Count, shown);
        if (untracked.Count > 0) message += "\n\n" + string.Format(Strings.Fix_ConfirmDiscardNew, untracked.Count);
        if (!Shell.Confirm(message, Strings.Fix_Discard)) return;

        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.Git.RestoreAsync(tracked, ct);
            await Workspace.Git.RemoveUntrackedAsync(untracked, ct);
            Shell.RecountAfter(CountedAction.Discarded);
            Shell.Announce(string.Format(Strings.Fix_DidDiscard, files.Count));
            await RefreshAsync(ct);
        });
    }

    // 3. Undo the last commit

    private void ShowUndo(string lastCommit, bool lastIsMerge)
    {
        // Only a commit that GitHub doesn't have yet: ahead of the upstream, or on a branch that was never pushed.
        // Never a merge commit, whose undoing would leave what it brought in as the user's own changes (issue 172).
        var state = UndoCommit.State(OnMain, _status.HasUpstream, _status.AheadOfUpstream, _aheadBehind.Ahead, lastCommit.Length > 0, _mergeInProgress, lastIsMerge);
        bool applies = state == UndoState.Offered;
        UndoButton.IsEnabled = applies;
        UndoButton.Tag = lastCommit;
        UndoNote.Text = UndoCommit.Note(state, lastCommit, Repo.DefaultBranch);
        UndoNote.Foreground = UiHelpers.Brush(applies ? "TextSecondaryBrush" : "TextTertiaryBrush");
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        var subject = UndoButton.Tag as string ?? "";
        if (!Shell.Confirm(string.Format(Strings.Fix_ConfirmUndo, subject), Strings.Fix_Undo)) return;
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.Git.UndoLastCommitAsync(ct);
            Shell.RecountAfter(CountedAction.Undone);
            Shell.Announce(Strings.Fix_DidUndo);
            await RefreshAsync(ct);
        });
    }

    // 4. Branch out of date with main

    private void ShowBehind()
    {
        bool behind = !OnMain && _aheadBehind.Behind > 0;
        bool blocked = !_status.IsClean;
        var lines = new List<string>();
        if (OnMain) lines.Add(string.Format(Strings.Fix_BehindOnMain, Repo.DefaultBranch));
        else if (!behind) lines.Add(string.Format(Strings.Fix_BehindUpToDate, Repo.DefaultBranch));
        else
        {
            lines.Add(string.Format(Strings.Fix_BehindCount, _aheadBehind.Behind, Repo.DefaultBranch));
            lines.Add(_pullRequest is not null ? string.Format(Strings.Fix_BehindWithPr, _pullRequest.Number) : Strings.Fix_BehindNoPr);
            if (blocked) lines.Add(Strings.Fix_BehindDirty);
        }
        BehindNote.Text = string.Join("\n", lines);
        BehindNote.Foreground = UiHelpers.Brush(behind && blocked ? "WarningBrush" : "TextTertiaryBrush");
        UpdateButton.Content = _pullRequest is not null ? Strings.Fix_UpdateWithPr : Strings.Fix_UpdateLocal;
        AutomationProperties.SetName(UpdateButton, (string)UpdateButton.Content);
        AutomationProperties.SetHelpText(UpdateButton, _pullRequest is not null ? Strings.Fix_UpdateWithPrHelp : Strings.Fix_UpdateLocalHelp);
        UpdateButton.IsEnabled = behind && !blocked;
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (!Shell.Confirm(string.Format(Strings.Fix_ConfirmUpdate, _status.Branch, Repo.DefaultBranch), (string)UpdateButton.Content)) return;
        var pr = _pullRequest;
        var branch = _status.Branch;
        _ = Shell.RunAsync(async ct =>
        {
            try
            {
                if (pr is not null)
                {
                    bool updatedOnGitHub = true;
                    try
                    {
                        await Workspace.GitHub.UpdateBranchAsync(pr.Number, ct);
                    }
                    catch (CommandFailedException ex) when (IsConflict(ex))
                    {
                        // GitHub can't bring main in when they conflict; merging here leaves the conflict for the Conflict card (issue 132).
                        updatedOnGitHub = false;
                        await Workspace.Git.FetchAsync(ct);
                        await Workspace.Git.MergeFromOriginAsync(Repo.DefaultBranch, ct);
                    }
                    // GitHub's updated branch comes in by a fetch and a merge, not by whatever git pull is set to do on
                    // the machine (issue 176). A conflict with a commit GitHub lacks goes to the Conflict card, below.
                    if (updatedOnGitHub) await Workspace.Git.PullBranchAsync(branch, ct);
                }
                else
                {
                    await Workspace.Git.MergeFromOriginAsync(Repo.DefaultBranch, ct);
                }
                Shell.Announce(string.Format(Strings.Fix_DidUpdate, branch));
            }
            catch (CommandFailedException ex) when (IsConflict(ex))
            {
                Shell.Announce(Strings.Fix_UpdateConflict);
            }
            await RefreshAsync(ct);
        });
    }

    /// <summary>Whether an update failed on a conflict: Git says CONFLICT, and GitHub's update-branch says it can't merge for a conflict.</summary>
    private static bool IsConflict(CommandFailedException ex)
        => ex.Message.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) || ex.Result.StandardOutput.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase);
}
