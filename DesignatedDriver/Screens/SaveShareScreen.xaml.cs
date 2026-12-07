using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;
using DesignatedDriver.Windows;

namespace DesignatedDriver.Screens;

/// <summary>Save and share: changed files and diffs, the repository's self-test, commit with live checks, push.</summary>
public partial class SaveShareScreen : ScreenBase
{
    private GitStatus _status = new();
    private bool _mergeInProgress;
    // The latest pull request for the branch, read when the screen fetches, and what it means for the branch as it
    // stands now: merged, with or without commits made since (issue 167).
    private GhPullRequest? _latestPullRequest;
    private string _latestPullRequestBranch = "";
    private MergedWorkInfo _merged = MergedWorkInfo.None;

    public SaveShareScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
        UpdateMessageChecks();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);

    /// <summary>
    /// Set while an action reloads the screen: nothing on GitHub changed between its steps, so the fetch is left out
    /// and a commit stays quick (issue 165).
    /// </summary>
    private bool _skipFetch;

    /// <summary>Reloads from what has already been fetched, for the reloads inside Commit, Push and Pull.</summary>
    private async Task ReloadLocalAsync(CancellationToken ct)
    {
        _skipFetch = true;
        try { await RefreshAsync(ct); }
        finally { _skipFetch = false; }
    }

    /// <summary>Fetches, so the status counts the branch against what GitHub has now. A failure is noted and the screen still loads.</summary>
    private async Task FetchQuietlyAsync(CancellationToken ct)
    {
        try { await Workspace.Git.FetchAsync(ct); }
        catch (CommandFailedException ex) { Workspace.Runner.Note(string.Format(Strings.Save_FetchFailed, ex.Message)); }
    }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        // On arrival and on Refresh the branch is counted against GitHub's copy as it is now (issue 165).
        if (!_skipFetch) await FetchQuietlyAsync(ct);
        _status = await Workspace.Git.StatusAsync(ct);
        // A merge with every file resolved shows no conflict in the status, so Git is asked as well (issue 163).
        _mergeInProgress = await Workspace.Git.IsMergeInProgressAsync(ct);
        SelfTestCommandText.Text = Repo.SelfTestCommand;
        // A repository with no self-test command has no card for it.
        SelfTestCard.Visibility = Repo.SelfTestCommand.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        bool onMain = _status.Branch == Repo.DefaultBranch;
        OnMainNotice.Visibility = onMain ? Visibility.Visible : Visibility.Collapsed;
        OnMainText.Text = string.Format(Strings.Save_OnMain, Repo.DefaultBranch);

        BranchLine.Text = string.Format(Strings.Save_OnBranch, _status.Branch);
        FilesTitle.Text = _status.IsClean ? Strings.Save_ChangedFiles : string.Format(Strings.Save_ChangedFilesCount, _status.Changes.Count);
        ShowFiles();

        // A merged pull request for this branch: read with the fetch, and weighed against the branch on every load,
        // since a commit made here changes the count (issue 167).
        if (onMain) { _latestPullRequest = null; _latestPullRequestBranch = ""; }
        else if (!_skipFetch || _latestPullRequestBranch != _status.Branch)
        {
            _latestPullRequest = await Workspace.GitHub.LatestPullRequestForBranchAsync(_status.Branch, ct);
            _latestPullRequestBranch = _status.Branch;
        }
        _merged = await MergedBranchReader.WorkAsync(Workspace.Git, _latestPullRequest, ct);
        bool mergedHere = MergedBranch.HoldsPush(_merged.Work);
        var mergedText = mergedHere ? MergedReason() : "";
        PushMergedPanel.Visibility = mergedHere ? Visibility.Visible : Visibility.Collapsed;
        PushMergedText.Text = mergedText;

        // Push state: the pull request merged, no upstream yet or one that is gone, or commits waiting.
        if (mergedHere)
            PushStatusText.Text = _merged.Work == MergedWork.CommitsSince ? string.Format(Strings.Save_PushMergedSince, _merged.Since) : Strings.Save_PushNoneWaiting;
        else if (!_status.HasUpstream)
            PushStatusText.Text = string.Format(Strings.Save_PushFirstTime, _status.Branch);
        else if (_status.UpstreamGone)
            PushStatusText.Text = string.Format(Strings.Save_PushUpstreamGone, _status.Upstream);
        else if (_status.AheadOfUpstream > 0)
            PushStatusText.Text = string.Format(Strings.Save_PushAhead, _status.AheadOfUpstream, _status.Upstream);
        else if (UpstreamSync.HoldsPush(_status.BehindUpstream))
            // Nothing to push, and not up to date either: the line under the button counts what GitHub has (issue 165).
            PushStatusText.Text = Strings.Save_PushNoneWaiting;
        else
            PushStatusText.Text = string.Format(Strings.Save_PushUpToDate, _status.Upstream);
        PushButton.IsEnabled = SaveShareRules.CanPush(onMain, _status.HasUpstream, _status.UpstreamGone, _status.AheadOfUpstream, _status.BehindUpstream, _merged.Work);
        // On the default branch the card and the disabled button's help text both say why Push is off (issue 156).
        // During a merge or with a file in conflict Fix a problem's move is off, so the line and its link name the
        // merge to finish or abandon first (issue 178).
        var pushOnMainStep = SaveShareRules.PushOnMain(onMain, _status.AheadOfUpstream, Merging);
        bool pushOnMain = pushOnMainStep != PushOnMainStep.None;
        bool mergeFirst = pushOnMainStep == PushOnMainStep.MergeFirst;
        var pushOnMainText = string.Format(mergeFirst ? Strings.Save_PushOnMainMerging : Strings.Save_PushOnMain, Repo.DefaultBranch);
        PushOnMainPanel.Visibility = pushOnMain ? Visibility.Visible : Visibility.Collapsed;
        PushOnMainText.Text = pushOnMainText;
        var pushOnMainLink = mergeFirst ? Strings.Save_FinishInFixProblem : Strings.Save_OpenFixProblem;
        PushOnMainLink.Content = pushOnMainLink;
        AutomationProperties.SetName(PushOnMainLink, pushOnMainLink);
        // GitHub's copy of the branch has commits it lacks: the card counts them, Push is off with the reason, and
        // Pull from GitHub merges them in, off itself with uncommitted changes or during a merge (issue 165).
        bool showsPull = SaveShareRules.ShowsPull(onMain, _status.HasUpstream, _status.BehindUpstream);
        var behindText = showsPull ? BehindReason() : "";
        PushBehindPanel.Visibility = showsPull ? Visibility.Visible : Visibility.Collapsed;
        PushBehindText.Text = behindText;
        PullButton.IsEnabled = SaveShareRules.CanPull(showsPull, _status.IsClean, Merging);
        AutomationProperties.SetHelpText(PullButton, !showsPull || PullButton.IsEnabled ? Strings.Save_PullHelp : PullOffReason());
        AutomationProperties.SetHelpText(PushButton, mergedHere ? mergedText : pushOnMain ? pushOnMainText : showsPull ? behindText : Strings.Save_PushHelp);
        UpdateMessageChecks();

        // With everything on GitHub, a link to Submit, the step that follows (issue 173).
        bool done = NextStep.SaveAndShareDone(onMain, _status.HasLiveUpstream, _status.AheadOfUpstream, _status.BehindUpstream, _status.IsClean, Merging, _merged.Work != MergedWork.None);
        var next = done ? NextStep.After(WorkflowStep.Pushed, Workspace.Role) : null;
        ShowNextStep(NextNotice, NextText, NextLink, next, NextStep.Text(WorkflowStep.Pushed, Screen.Submit, Repo.DefaultBranch));

        // The navigation's badge: uncommitted files plus commits not yet pushed (issue 114), which on a branch whose
        // pull request is merged are the commits made since (issue 167).
        var ahead = await Services.AttentionCounter.AheadWithoutUpstreamAsync(Workspace.Git, _status, Repo.DefaultBranch, ct);
        Shell.ShowCount(Screen.SaveAndShare, Attention.SaveAndShare(_status, ahead, mergedHere ? _merged.Since : null));
    }

    /// <summary>
    /// What the Push card says on a branch whose pull request is merged: with nothing committed since, that Tidy up
    /// finishes; with commits since, that they aren't in it and where the next change starts (issue 167).
    /// </summary>
    private string MergedReason() => _merged.Work == MergedWork.CommitsSince
        ? string.Format(Strings.Work_MergedSince, _merged.PullRequest, _merged.Since)
        : string.Format(Strings.Work_MergedNothing, _merged.PullRequest, Repo.DefaultBranch);

    private void NextLink_Click(object sender, RoutedEventArgs e) => OpenNextStep(sender);

    private void OpenTidyUp_Click(object sender, RoutedEventArgs e) => Shell.Navigate(Screen.TidyUp);

    private void OpenStartWork_Click(object sender, RoutedEventArgs e) => Shell.Navigate(Screen.StartWork);

    private void ShowFiles()
    {
        FilesPanel.Children.Clear();
        NoFilesText.Visibility = _status.IsClean ? Visibility.Visible : Visibility.Collapsed;
        foreach (var file in _status.Changes)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var kind = UiHelpers.Tag(DescribeCode(file), file.IsConflict ? "DangerSoftBrush" : null, file.IsConflict ? "DangerBrush" : null);
            kind.HorizontalAlignment = HorizontalAlignment.Left;
            var path = UiHelpers.Text(file.OriginalPath.Length > 0 ? $"{file.OriginalPath} → {file.Path}" : file.Path, "MonoText");
            path.VerticalAlignment = VerticalAlignment.Center;
            var captured = file;
            var diff = UiHelpers.LinkButton(Strings.Save_OpenDiff, () => _ = Shell.RunAsync(ct => ShowDiffAsync(captured, ct)), string.Format(Strings.Save_OpenDiffFor, file.Path));

            Grid.SetColumn(path, 1); Grid.SetColumn(diff, 2);
            row.Children.Add(kind); row.Children.Add(path); row.Children.Add(diff);
            AutomationProperties.SetName(row, $"{DescribeCode(file)} {file.Path}");
            FilesPanel.Children.Add(row);
        }
    }

    private static string DescribeCode(ChangedFile file)
    {
        if (file.IsUntracked) return Strings.Save_FileNew;
        if (file.IsConflict) return Strings.Save_FileConflict;
        var code = file.Code.Trim('.', ' ');
        return code switch
        {
            "A" or "AM" or "AD" => Strings.Save_FileAdded,
            "D" or "MD" => Strings.Save_FileDeleted,
            "R" or "RM" => Strings.Save_FileRenamed,
            _ => Strings.Save_FileModified,
        };
    }

    private async Task ShowDiffAsync(ChangedFile file, CancellationToken ct)
    {
        string text;
        if (file.IsUntracked)
        {
            var full = System.IO.Path.Combine(Repo.Folder, file.Path);
            text = System.IO.File.Exists(full) ? await System.IO.File.ReadAllTextAsync(full, ct) : "";
            text = Strings.Save_NewFileDiff + "\n\n" + text;
        }
        else
        {
            text = await Workspace.Git.DiffAsync(file.Path, ct);
            if (text.Trim().Length == 0) text = Strings.Save_EmptyDiff;
        }
        new TextWindow(Strings.Save_DiffTitle, file.Path, text) { Owner = Shell.Window }.ShowDialog();
    }

    // Self-test

    private void RunSelfTest_Click(object sender, RoutedEventArgs e)
    {
        var (exe, args) = CommandLineFormat.Split(Repo.SelfTestCommand);
        if (exe.Length == 0) { Shell.ShowError(Strings.Save_NoSelfTestCommand); return; }

        SelfTestList.Items.Clear();
        SelfTestList.Visibility = Visibility.Visible;
        SelfTestSummary.Text = Strings.Save_SelfTestRunning;
        SelfTestSummary.Foreground = UiHelpers.Brush("TextSecondaryBrush");

        _ = Shell.RunAsync(async ct =>
        {
            int pass = 0, fail = 0;
            var result = await Workspace.Runner.RunAsync(exe, args, Repo.Folder, line =>
            {
                bool isPass = line.StartsWith("PASS", StringComparison.Ordinal);
                bool isFail = line.StartsWith("FAIL", StringComparison.Ordinal);
                if (!isPass && !isFail) return;
                if (isPass) pass++; else fail++;
                Dispatcher.BeginInvoke(() =>
                {
                    var item = new ListBoxItem
                    {
                        Content = new TextBlock { Text = line, Foreground = UiHelpers.Brush(isPass ? "SuccessBrush" : "DangerBrush"), FontFamily = new FontFamily("Cascadia Mono, Consolas") },
                    };
                    SelfTestList.Items.Add(item);
                    SelfTestList.ScrollIntoView(item);
                });
            }, ct);

            bool ok = result.Succeeded && fail == 0;
            SelfTestSummary.Text = ok
                ? string.Format(Strings.Save_SelfTestPassed, pass)
                : string.Format(Strings.Save_SelfTestFailed, fail, pass, result.ExitCode);
            SelfTestSummary.Foreground = UiHelpers.Brush(ok ? "SuccessBrush" : "DangerBrush");
            Shell.Announce(SelfTestSummary.Text);
        });
    }

    // Commit

    private void Message_TextChanged(object sender, TextChangedEventArgs e) => UpdateMessageChecks();

    private void UpdateMessageChecks()
    {
        var summary = SummaryBox.Text;
        var issues = CommitMessageChecks.Check(summary, DetailBox.Text);
        SummaryCount.Text = string.Format(Strings.Save_SummaryCount, summary.Trim().Length, CommitMessageChecks.SummaryLimit);
        SummaryCount.Foreground = UiHelpers.Brush(summary.Trim().Length > CommitMessageChecks.SummaryLimit ? "DangerBrush" : "TextTertiaryBrush");

        ChecksPanel.Children.Clear();
        if (issues.Count == 0 && summary.Trim().Length > 0)
        {
            var okRow = new StackPanel { Orientation = Orientation.Horizontal };
            okRow.Children.Add(UiHelpers.Mark(true));
            okRow.Children.Add(new TextBlock { Text = Strings.Save_MessageOk, Foreground = UiHelpers.Brush("SuccessBrush"), VerticalAlignment = VerticalAlignment.Center });
            ChecksPanel.Children.Add(okRow);
        }
        foreach (var issue in issues)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
            var mark = UiHelpers.Mark(false);
            if (issue.Severity == CheckSeverity.Warning) { mark.Text = "!"; mark.Foreground = UiHelpers.Brush("WarningBrush"); }
            row.Children.Add(mark);
            row.Children.Add(new TextBlock { Text = issue.Message, Foreground = UiHelpers.Brush(issue.Severity == CheckSeverity.Error ? "DangerBrush" : "TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
            ChecksPanel.Children.Add(row);
        }
        bool onMain = _status.Branch == Repo.DefaultBranch;
        CommitButton.IsEnabled = SaveShareRules.CanCommit(onMain, Merging, !_status.IsClean, CommitMessageChecks.IsAcceptable(summary, DetailBox.Text));
        CommitOnMainPanel.Visibility = SaveShareRules.ShowsCommitOnMain(onMain, Merging, !_status.IsClean) ? Visibility.Visible : Visibility.Collapsed;
        CommitOnMainText.Text = string.Format(Strings.Save_CommitOnMain, Repo.DefaultBranch);
        // During a merge or with a file in conflict the card and the disabled button's help text both say why Commit is off (issue 163).
        CommitMergingPanel.Visibility = Merging ? Visibility.Visible : Visibility.Collapsed;
        CommitMergingText.Text = Merging ? MergingReason() : "";
        AutomationProperties.SetHelpText(CommitButton, Merging ? MergingReason() : Strings.Save_CommitAllHelp);
    }

    /// <summary>A merge is in progress or a file is in conflict, so Commit is off and Fix a problem finishes it (issue 163).</summary>
    private bool Merging => SaveShareRules.ShowsCommitMerging(_mergeInProgress, _status.HasConflicts);

    /// <summary>Why Commit is off: the files in conflict, or with none left, the merge still to finish.</summary>
    private string MergingReason()
    {
        int conflicted = _status.Changes.Count(c => c.IsConflict);
        return conflicted > 0 ? string.Format(Strings.Save_CommitConflicts, conflicted) : Strings.Save_CommitMerging;
    }

    /// <summary>What the Push card says while GitHub's copy of the branch has commits it lacks, and why the pull is off when it is (issue 165).</summary>
    private string BehindReason()
    {
        var text = string.Format(Strings.Save_PushBehind, _status.BehindUpstream, _status.Upstream) + " " + Strings.Save_PushBehindWhy;
        return SaveShareRules.CanPull(true, _status.IsClean, Merging) ? text : text + " " + PullOffReason();
    }

    /// <summary>Why Pull from GitHub is off: a merge to finish first, or uncommitted changes to commit first.</summary>
    private string PullOffReason() => Merging ? MergingReason() : string.Format(Strings.Save_PullDirty, _status.Changes.Count);

    private void OpenFixProblem_Click(object sender, RoutedEventArgs e) => Shell.Navigate(Screen.FixProblem);

    private void Commit_Click(object sender, RoutedEventArgs e)
    {
        var summary = SummaryBox.Text.Trim();
        var detail = DetailBox.Text;
        var issues = CommitMessageChecks.Check(summary, detail);
        if (issues.Any(i => i.Severity == CheckSeverity.Error)) return;

        // The file list is shown before anything is staged: git add -A takes everything.
        var files = _status.Changes.Select(c => c.Path).ToList();
        var shown = string.Join("\n", files.Take(25));
        if (files.Count > 25) shown += "\n" + string.Format(Strings.Save_AndMore, files.Count - 25);
        var warnings = issues.Count > 0 ? "\n\n" + string.Join("\n", issues.Select(i => "- " + i.Message)) : "";
        var message = string.Format(Strings.Save_ConfirmCommit, files.Count, summary, shown) + warnings;
        if (!Shell.Confirm(message, Strings.Save_CommitAll)) return;

        _ = Shell.RunAsync(async ct =>
        {
            // Read again before anything is staged: a merge started outside the tool since the screen loaded would
            // be committed with its markers (issue 163). The reload turns Commit off and shows the line as well.
            await ReloadLocalAsync(ct);
            if (Merging) throw new InvalidOperationException(MergingReason());

            await Workspace.Git.AddAllAsync(ct);
            await Workspace.Git.CommitAsync(CommitMessageChecks.Compose(summary, detail), ct);
            SummaryBox.Clear();
            DetailBox.Clear();
            Shell.Announce(string.Format(Strings.Save_Committed, summary));
            await ReloadLocalAsync(ct);
        });
    }

    // Push

    private void Push_Click(object sender, RoutedEventArgs e)
    {
        // An upstream that is gone is pushed to again as a first push, which sets it up afresh (issue 167).
        bool first = !_status.HasLiveUpstream;
        var message = first
            ? string.Format(Strings.Save_ConfirmPushFirst, _status.Branch)
            : string.Format(Strings.Save_ConfirmPush, _status.AheadOfUpstream, _status.Upstream);
        if (!Shell.Confirm(message, Strings.Save_PushButton)) return;

        _ = Shell.RunAsync(async ct =>
        {
            // Counted again against GitHub's copy as it is now: a push to a branch that has commits this one lacks is
            // refused by Git, so it is refused here first, with the reason and the pull on show (issue 165).
            if (!first)
            {
                await FetchQuietlyAsync(ct);
                await ReloadLocalAsync(ct);
                if (UpstreamSync.HoldsPush(_status.BehindUpstream))
                    throw new InvalidOperationException(string.Format(Strings.Save_PushBehindRefused, _status.BehindUpstream, _status.Upstream));
            }
            await Workspace.Git.PushAsync(_status.Branch, first, ct);
            Shell.Announce(string.Format(Strings.Save_Pushed, _status.Branch));
            await ReloadLocalAsync(ct);
        });
    }

    // Pull (issue 165)

    /// <summary>
    /// Merges the commits GitHub's copy of the branch has into it: a fast-forward when the branch has none of its
    /// own, a merge commit otherwise. A conflict stops the merge, and Commit's line then sends the user to Fix a
    /// problem's Conflict card.
    /// </summary>
    private void Pull_Click(object sender, RoutedEventArgs e)
    {
        var message = string.Format(Strings.Save_ConfirmPull, _status.BehindUpstream, _status.Upstream, _status.Branch);
        if (_status.AheadOfUpstream > 0) message += "\n\n" + string.Format(Strings.Save_ConfirmPullMerge, _status.AheadOfUpstream);
        if (!Shell.Confirm(message, Strings.Save_PullButton)) return;

        _ = Shell.RunAsync(async ct =>
        {
            // Read again before anything is merged: the branch, its changes or GitHub's copy may have moved.
            await FetchQuietlyAsync(ct);
            await ReloadLocalAsync(ct);
            bool onMain = _status.Branch == Repo.DefaultBranch;
            bool showsPull = SaveShareRules.ShowsPull(onMain, _status.HasUpstream, _status.BehindUpstream);
            if (!showsPull) { Shell.Announce(string.Format(Strings.Save_PullNothing, _status.Branch)); return; }
            if (!SaveShareRules.CanPull(showsPull, _status.IsClean, Merging)) throw new InvalidOperationException(PullOffReason());

            int pulled = _status.BehindUpstream;
            var branch = _status.Branch;
            try
            {
                await Workspace.Git.MergeUpstreamAsync(_status.Upstream, ct);
                Shell.Announce(string.Format(Strings.Save_Pulled, pulled, branch));
            }
            catch (CommandFailedException)
            {
                if (!await Workspace.Git.IsMergeInProgressAsync(ct)) throw;
                Shell.Announce(Strings.Save_PullConflict);
            }
            await ReloadLocalAsync(ct);
        });
    }
}
