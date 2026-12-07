using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.Screens;

/// <summary>Submit: open the pull request from the template, then watch the required check.</summary>
public partial class SubmitScreen : ScreenBase
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PollLimit = TimeSpan.FromMinutes(30);

    private GitStatus _status = new();
    private GhPullRequest? _existing;
    private string _issueTitle = "";
    private CancellationTokenSource? _watch;

    public SubmitScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
        ChecksBannerHost.Content = _banner.Element;
        Unloaded += (_, _) => StopWatching();
    }

    // The banner while the pull request's checks run (issue 117), or the ones the rules require haven't started (issue 119).
    private readonly ChecksBanner _banner = new();
    private List<string> _requiredChecks = [];
    private DateTime _waitingSince;

    /// <summary>
    /// The checks the default branch requires, and when the wait for them began, for a pull request with no checks
    /// yet (issue 119). The latest commit is read only while it has none.
    /// </summary>
    private async Task ReadCheckWaitAsync(GhPullRequest pr, CancellationToken ct)
    {
        _requiredChecks = [];
        _waitingSince = pr.CreatedAt;
        if (Repo.OwnerAndName.Length == 0 || pr.StatusCheckRollup.Count > 0) return;
        var (status, rules) = await Workspace.GitHub.BranchRulesAsync(Repo.OwnerAndName, Repo.DefaultBranch, ct);
        _requiredChecks = await Workspace.GitHub.RequiredChecksAsync(status == ApiStatus.Ok ? rules : null, Repo.OwnerAndName, Repo.DefaultBranch, ct);
        if (_requiredChecks.Count > 0) _waitingSince = ReviewRules.WaitingSince(pr.CreatedAt, await Workspace.GitHub.LatestCommitDateAsync(pr.Number, ct));
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);
    private void NextLink_Click(object sender, RoutedEventArgs e) => OpenNextStep(sender, _existing?.Number);
    private void OpenTidyUp_Click(object sender, RoutedEventArgs e) => Shell.Navigate(Screen.TidyUp);
    private void OpenStartWork_Click(object sender, RoutedEventArgs e) => Shell.Navigate(Screen.StartWork);
    private void OpenExisting_Click(object sender, RoutedEventArgs e) { if (_existing is not null) Shell.OpenUrl(_existing.Url); }
    private void CheckNow_Click(object sender, RoutedEventArgs e) { if (_existing is not null) _ = Shell.RunAsync(ct => ShowChecksAsync(_existing.Number, ct)); }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        StopWatching();
        _status = await Workspace.Git.StatusAsync(ct);
        bool onMain = _status.Branch == Repo.DefaultBranch;
        OnMainNotice.Visibility = onMain ? Visibility.Visible : Visibility.Collapsed;
        OnMainText.Text = string.Format(Strings.Submit_OnMain, Repo.DefaultBranch);
        BranchLine.Text = string.Format(Strings.Submit_FromBranch, _status.Branch, Repo.DefaultBranch);

        // An open pull request for this branch means there is nothing to create, only checks to watch. A merged one
        // the branch still stands on means there is nothing to create either: a second pull request would submit
        // the merged work again (issue 167).
        var latest = onMain ? null : await Workspace.GitHub.LatestPullRequestForBranchAsync(_status.Branch, ct);
        _existing = latest is not null && latest.State.Equals("OPEN", StringComparison.OrdinalIgnoreCase) ? latest : null;
        ShowWaiting(_existing);
        // Shown again by the checks, once they have passed (issue 173).
        ShowNextStep(NextNotice, NextText, NextLink, null, "");
        var merged = _existing is null ? await MergedBranchReader.WorkAsync(Workspace.Git, latest, ct) : MergedWorkInfo.None;
        bool mergedHere = MergedBranch.HoldsCreate(merged.Work);
        MergedNotice.Visibility = mergedHere ? Visibility.Visible : Visibility.Collapsed;
        if (mergedHere)
        {
            MergedText.Text = merged.Work == MergedWork.CommitsSince
                ? string.Format(Strings.Work_MergedSince, merged.PullRequest, merged.Since)
                : string.Format(Strings.Work_MergedNothing, merged.PullRequest, Repo.DefaultBranch);
            ExistingNotice.Visibility = Visibility.Collapsed;
            CreateCard.Visibility = Visibility.Collapsed;
            ChecksCard.Visibility = Visibility.Collapsed;
            return;
        }
        if (_existing is not null)
        {
            ExistingText.Text = string.Format(Strings.Submit_Existing, _existing.Number, _existing.Title);
            ExistingNotice.Visibility = Visibility.Visible;
            CreateCard.Visibility = Visibility.Collapsed;
            ChecksCard.Visibility = Visibility.Visible;
            await ReadCheckWaitAsync(_existing, ct);
            await ShowChecksAsync(_existing.Number, ct);
            StartWatching(_existing.Number);
            return;
        }

        ExistingNotice.Visibility = Visibility.Collapsed;
        CreateCard.Visibility = onMain ? Visibility.Collapsed : Visibility.Visible;
        ChecksCard.Visibility = Visibility.Collapsed;
        if (onMain) return;

        // A name Guard would fail the pull request for is said here, while the branch can still be renamed (issue 168).
        bool nameNote = BranchNames.ShowsConventionNote(_status.Branch, OwnConventions.HoldsBranchNames(Workspace.Manifest, Repo));
        BranchNameNote.Text = nameNote ? string.Format(Strings.Submit_BranchName, Strings.StartWork_BranchConvention) : "";
        BranchNameNote.Visibility = nameNote ? Visibility.Visible : Visibility.Collapsed;

        // Issue number from the branch name; title from the issue, or the first commit when there is no issue.
        var number = BranchNames.IssueNumber(_status.Branch);
        IssueBox.Text = number?.ToString() ?? "";
        _issueTitle = "";
        if (number is not null) await LoadIssueTitleAsync(number.Value, ct);

        var commits = await Workspace.Git.CommitSubjectsSinceAsync(Repo.DefaultBranch, ct);
        TitleBox.Text = _issueTitle.Length > 0 ? _issueTitle : commits.FirstOrDefault() ?? "";
        BodyBox.Text = PullRequestBody.Fill(PullRequestBody.LoadTemplate(Repo.Folder), number ?? 0);

        if (commits.Count == 0) PushNote.Text = Strings.Submit_NoCommits;
        // A branch whose copy on GitHub is gone is pushed again as a first push (issue 167).
        else if (!_status.HasLiveUpstream) PushNote.Text = string.Format(Strings.Submit_WillPushFirst, _status.Branch);
        else if (_status.AheadOfUpstream > 0) PushNote.Text = string.Format(Strings.Submit_WillPushAhead, _status.AheadOfUpstream);
        else PushNote.Text = "";
        if (!_status.IsClean) PushNote.Text = (PushNote.Text + "\n" + string.Format(Strings.Submit_Uncommitted, _status.Changes.Count)).Trim();

        // A branch behind main opens no pull request until it is updated, so the checks run on what will be merged.
        await Workspace.Git.FetchAsync(ct);
        var distance = await Workspace.Git.AheadBehindAsync(Repo.DefaultBranch, ct);
        _behind = distance.Behind;
        BehindNotice.Visibility = _behind > 0 ? Visibility.Visible : Visibility.Collapsed;
        BehindText.Text = string.Format(Strings.Submit_Behind, _behind, Repo.DefaultBranch);
        UpdateFromMainButton.Content = string.Format(Strings.Submit_UpdateFromMain, Repo.DefaultBranch);
        AutomationProperties.SetName(UpdateFromMainButton, string.Format(Strings.Submit_UpdateFromMain, Repo.DefaultBranch));
        UpdateFromMainButton.IsEnabled = _status.IsClean;

        UpdateCreateButton(commits.Count > 0);
    }

    private int _behind;

    /// <summary>
    /// What the open pull request is waiting for, above its checks (issue 171): a line for each state that is for
    /// the author to act on, with a link to the screen that deals with it, or one line saying who it waits for.
    /// Nothing more is read for it. With no open pull request the notice is hidden.
    /// </summary>
    private void ShowWaiting(GhPullRequest? pr)
    {
        WaitingPanel.Children.Clear();
        WaitingNotice.Visibility = pr is null ? Visibility.Collapsed : Visibility.Visible;
        if (pr is null) return;

        int commits = _status.AheadOfUpstream, files = _status.Changes.Count;
        var waits = SubmitWaiting.For(pr.ReviewDecision, pr.MergeStateStatus, commits, files);
        WaitingNotice.Style = (Style)FindResource(waits.Any(SubmitWaiting.NeedsAuthor) ? "WarningNoticeStyle" : "NoticeStyle");
        foreach (var wait in waits)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = SubmitWaiting.Text(wait, Repo.DefaultBranch, commits, files), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });

            var link = SubmitWaiting.LinkFor(wait) switch
            {
                SubmitWaitLink.FixProblem => UiHelpers.LinkButton(Strings.Submit_GoToFixProblem, () => Shell.Navigate(Screen.FixProblem)),
                SubmitWaitLink.SaveAndShare => UiHelpers.LinkButton(Strings.StartWork_GoToSaveAndShare, () => Shell.Navigate(Screen.SaveAndShare)),
                _ => null,
            };
            if (link is not null)
            {
                link.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(link, 1);
                row.Children.Add(link);
            }
            WaitingPanel.Children.Add(row);
        }
    }

    /// <summary>Merges origin/main into the branch. Conflicts are left in place for Fix a problem, which knows how to finish or abandon a merge.</summary>
    private void UpdateFromMain_Click(object sender, RoutedEventArgs e)
    {
        if (!_status.IsClean) { Shell.ShowError(string.Format(Strings.Submit_Uncommitted, _status.Changes.Count)); return; }
        _ = Shell.RunAsync(async ct =>
        {
            try
            {
                await Workspace.Git.MergeFromOriginAsync(Repo.DefaultBranch, ct);
            }
            catch (CommandFailedException)
            {
                if (!await Workspace.Git.IsMergeInProgressAsync(ct)) throw;
                // Fix a problem links back here once the merge is finished (issue 173).
                Workspace.MergeStartedOnSubmit = NextStep.MergeKey(Repo.OwnerAndName, _status.Branch);
                Shell.ShowError(string.Format(Strings.Submit_UpdateConflicts, Repo.DefaultBranch));
                Shell.Navigate(Screen.FixProblem);
                return;
            }
            Shell.Announce(string.Format(Strings.Submit_DidUpdate, Repo.DefaultBranch));
            await RefreshAsync(ct);
        });
    }

    private async Task LoadIssueTitleAsync(int number, CancellationToken ct)
    {
        try
        {
            var issue = await Workspace.GitHub.IssueAsync(number, ct);
            _issueTitle = issue.Title;
            IssueNote.Text = $"#{issue.Number}  {issue.Title}";
            IssueNote.Foreground = UiHelpers.Brush("TextTertiaryBrush");
        }
        catch (CommandFailedException)
        {
            _issueTitle = "";
            IssueNote.Text = string.Format(Strings.Submit_IssueNotFound, number);
            IssueNote.Foreground = UiHelpers.Brush("DangerBrush");
        }
    }

    private bool _hasCommits;

    private void UpdateCreateButton(bool? hasCommits = null)
    {
        if (hasCommits is not null) _hasCommits = hasCommits.Value;
        CreateButton.IsEnabled = _hasCommits && _behind == 0 && int.TryParse(IssueBox.Text.Trim(), out var n) && n > 0 && TitleBox.Text.Trim().Length > 0;
    }

    private void IssueBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (int.TryParse(IssueBox.Text.Trim(), out var n) && n > 0)
            BodyBox.Text = PullRequestBody.Fill(BodyBox.Text.Length > 0 ? BodyBox.Text : PullRequestBody.LoadTemplate(Repo.Folder), n);
        UpdateCreateButton();
    }

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCreateButton();

    private void UseIssueTitle_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IssueBox.Text.Trim(), out var n) || n <= 0) return;
        _ = Shell.RunAsync(async ct =>
        {
            await LoadIssueTitleAsync(n, ct);
            if (_issueTitle.Length > 0) TitleBox.Text = _issueTitle;
        });
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(IssueBox.Text.Trim(), out var issueNumber) || issueNumber <= 0) return;
        var title = TitleBox.Text.Trim();
        var body = BodyBox.Text.Replace("\r\n", "\n");
        if (PullRequestBody.IssueNumber(body) != issueNumber)
        {
            Shell.ShowError(string.Format(Strings.Submit_BodyIssueMismatch, issueNumber));
            return;
        }

        bool needsPush = !_status.HasLiveUpstream || _status.AheadOfUpstream > 0;
        var message = string.Format(Strings.Submit_Confirm, title, issueNumber, Repo.DefaultBranch) + (needsPush ? "\n\n" + string.Format(Strings.Submit_ConfirmPush, _status.Branch) : "");
        if (!Shell.Confirm(message, Strings.Submit_Create)) return;

        _ = Shell.RunAsync(async ct =>
        {
            // The branch is counted against GitHub's copy as it is now: a push to a branch that has commits this one
            // lacks is refused by Git, and no pull request would open (issue 165).
            if (needsPush && _status.HasLiveUpstream)
            {
                await Workspace.Git.FetchAsync(ct);
                var now = await Workspace.Git.StatusAsync(ct);
                if (UpstreamSync.HoldsPush(now.BehindUpstream))
                    throw new InvalidOperationException(string.Format(Strings.Submit_BehindGitHub, now.BehindUpstream, now.Upstream));
            }
            if (needsPush) await Workspace.Git.PushAsync(_status.Branch, !_status.HasLiveUpstream, ct);
            var (number, url) = await Workspace.GitHub.CreatePullRequestAsync(title, body, ct);
            Shell.Announce(string.Format(Strings.Submit_Created, number, url));
            // The new pull request waits on Review: its badge is read again (issue 174).
            Shell.RecountAfter(CountedAction.PullRequestOpened);
            // The pull request stays off the board and shows on its issue's card, whose card moves instead (issue 100).
            await MoveToReviewAsync(issueNumber, ct);
            await RefreshAsync(ct);
        });
    }

    /// <summary>
    /// When the repository's profile names an In review column, the issue's card moves there once its pull request
    /// is open. A failure is noted, not raised: the pull request is already open.
    /// </summary>
    private async Task MoveToReviewAsync(int issueNumber, CancellationToken ct)
    {
        var column = Repo.InReviewColumn;
        if (column.Length == 0 || Workspace.Board is null) return;
        try
        {
            // One call by the issue's URL; the board's items are read only when that is refused (issue 125).
            if (await Workspace.GitHub.MoveCardByUrlAsync(GitHubService.IssueUrlOf(Repo.OwnerAndName, issueNumber), column, ct)) return;
            var item = (await Workspace.GitHub.ProjectItemsAsync(ct)).Items.FirstOrDefault(i => i.IsIssue && i.Number == issueNumber);
            if (item is null) { Workspace.Runner.Note(string.Format(Strings.StartWork_IssueNotOnBoard, issueNumber)); return; }
            if (!await Workspace.GitHub.MoveCardAsync(item.Id, column, ct)) Workspace.Runner.Note(string.Format(Strings.Submit_NoReviewColumn, column));
        }
        catch (CommandFailedException ex)
        {
            Workspace.Runner.Note(string.Format(Strings.Submit_ReviewMoveFailed, issueNumber, column, ex.Message));
        }
    }

    // Checks

    private async Task<bool> ShowChecksAsync(int number, CancellationToken ct)
    {
        var checks = await Workspace.GitHub.ChecksAsync(number, ct);
        ChecksPanel.Children.Clear();
        foreach (var check in checks)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock { Text = check.Name, VerticalAlignment = VerticalAlignment.Center, FontWeight = check.Name == Repo.RequiredCheck ? FontWeights.SemiBold : FontWeights.Normal };
            var tag = UiHelpers.ChecksTag(check.Bucket switch { "pass" => "pass", "fail" or "cancel" => "fail", "skipping" => "none", _ => "pending" });
            tag.Margin = new Thickness(8, 0, 8, 0);
            var link = UiHelpers.LinkButton(check.Bucket == "fail" ? Strings.Submit_OpenLog : Strings.Submit_OpenCheck, () => Shell.OpenUrl(check.Link), string.Format(Strings.Submit_OpenCheckFor, check.Name));
            link.IsEnabled = check.Link.Length > 0;

            Grid.SetColumn(tag, 1); Grid.SetColumn(link, 2);
            row.Children.Add(name); row.Children.Add(tag); row.Children.Add(link);
            AutomationProperties.SetName(row, $"{check.Name}: {check.Bucket}");
            ChecksPanel.Children.Add(row);
        }

        var overall = ChecksSummary.Overall(checks.Select(c => c.Bucket switch { "pass" or "skipping" => "pass", "fail" or "cancel" => "fail", _ => "pending" }));
        bool finished = checks.Count > 0 && checks.All(c => c.IsFinished);
        ChecksStatusText.Text = overall switch
        {
            "none" => Strings.Submit_NoChecksYet,
            "pending" => Strings.Submit_ChecksRunning,
            "fail" => Strings.Submit_ChecksFailed,
            _ => Strings.Submit_ChecksPassed,
        };
        ChecksStatusText.Foreground = UiHelpers.Brush(overall switch { "fail" => "DangerBrush", "pass" => "SuccessBrush", _ => "TextSecondaryBrush" });

        // While any check runs the banner names them; it stands in for the status line while nothing has failed (issue 117).
        bool running = checks.Any(c => !c.IsFinished);
        var names = checks.Where(c => !c.IsFinished).Select(c => c.Name.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        // With none at all, the checks the rules require may not have started yet (issue 119).
        var wait = checks.Count == 0 ? ReviewRules.NoChecksWait(new GhPullRequest(), _requiredChecks, _waitingSince, DateTime.UtcNow) : ChecksWait.None;
        var state = running ? ChecksBannerState.Running
                  : wait == ChecksWait.NotStarted ? ChecksBannerState.NotStarted
                  : wait == ChecksWait.NoneAfterLimit ? ChecksBannerState.NoneAfterLimit
                  : ChecksBannerState.Hidden;
        var say = _banner.Update(number, state, names, Strings.Submit_ChecksRunning);
        if (state != ChecksBannerState.Hidden && say.Length > 0) Shell.Announce(say);
        ChecksStatusText.Visibility = overall == "pending" || state != ChecksBannerState.Hidden ? Visibility.Collapsed : Visibility.Visible;

        // With the checks passed, a link to Review, the step that follows, for a role that sees it (issue 173).
        var next = NextStep.SubmitDone(finished, overall) ? NextStep.After(WorkflowStep.ChecksPassed, Workspace.Role) : null;
        ShowNextStep(NextNotice, NextText, NextLink, next, NextStep.Text(WorkflowStep.ChecksPassed, Screen.Review, Repo.DefaultBranch));

        if (finished) Shell.Announce(ChecksStatusText.Text);
        return finished;
    }

    /// <summary>Polls the checks until they finish. Runs outside the busy strip so the rest of the tool stays usable.</summary>
    private void StartWatching(int number)
    {
        StopWatching();
        var cts = _watch = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            var started = DateTime.UtcNow;
            try
            {
                while (!cts.IsCancellationRequested && DateTime.UtcNow - started < PollLimit)
                {
                    await Task.Delay(PollInterval, cts.Token);
                    if (Shell.IsBusy) continue;
                    bool finished = await Dispatcher.InvokeAsync(() => ShowChecksAsync(number, cts.Token)).Task.Unwrap();
                    if (finished) break;
                }
            }
            catch (OperationCanceledException) { }
            catch (CommandFailedException) { /* the next refresh shows the error */ }
        }, cts.Token);
    }

    private void StopWatching()
    {
        _watch?.Cancel();
        _watch = null;
    }
}
