using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Screens;

/// <summary>
/// Screen 5 (write access and above; the bypass for admins only): open pull requests with their checks and merge state; for the chosen one its files,
/// approve, request changes, squash and merge, and the bypass merge that posts its reason first.
/// </summary>
public partial class ReviewScreen : ScreenBase
{
    private List<GhPullRequest> _pullRequests = [];
    private GhPullRequest? _selected;
    private int? _selectOnLoad;
    private int _shownNumber;
    private bool _rebuilding;
    // The default branch's rules, read once per load for what Update the branch from main costs; null when they
    // couldn't be read (issue 96).
    private IReadOnlyList<GhBranchRule>? _rules;
    // Each open pull request's files, from one call after the list shows, and each row's text panel for its notes (issue 133).
    private Dictionary<int, List<string>> _filesOf = [];
    private readonly Dictionary<int, StackPanel> _noteHosts = [];
    // The user's other open pull requests named after a merge here, until they are updated, another merge, or Review is left (issue 133).
    private List<AfterMergeRow>? _afterMerge;
    private int _mergedNumber;
    // The pull request merged here, for the link to Tidy up, until another merge or Review is left (issue 173).
    private int? _justMerged;
    // What has happened since the latest changes-requested review on the picked pull request, with its head commit (issue 201).
    private (int Number, SinceReview Since, string HeadOid)? _since;
    // The branch checked out in this folder, read on each load, for where a conflict on the user's own pull request is resolved (issue 210).
    private string _currentBranch = "";

    public ReviewScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
        ChecksBannerHost.Content = _banner.Element;
        _watchTimer.Tick += WatchTick;
        Unloaded += (_, _) =>
        {
            StopWatching();
            _afterMerge = null;
            _justMerged = null;
            ShowAfterMerge();
        };
    }

    private void NextLink_Click(object sender, RoutedEventArgs e) => OpenNextStep(sender);

    // Running checks (issue 117): the banner, and the picked pull request read again every 20 seconds until they finish.

    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(20);
    private readonly ChecksBanner _banner = new();
    private readonly System.Windows.Threading.DispatcherTimer _watchTimer = new() { Interval = WatchInterval };
    private CancellationTokenSource? _watchCts;
    private int _watchNumber;
    private bool _polling;

    private void StartWatching(int number)
    {
        if (_watchNumber == number && _watchTimer.IsEnabled) return;
        StopWatching();
        _watchNumber = number;
        _watchCts = new CancellationTokenSource();
        _watchTimer.Start();
    }

    private void StopWatching()
    {
        _watchTimer.Stop();
        _watchCts?.Cancel();
        _watchCts = null;
        _watchNumber = 0;
    }

    /// <summary>
    /// Reads the picked pull request again, outside the busy strip as Submit's watcher does, and skips a turn while
    /// other work runs. A failed read waits for the next turn.
    /// </summary>
    private async void WatchTick(object? sender, EventArgs e)
    {
        if (_polling || Shell.IsBusy || _watchCts is not { } cts || _selected?.Number != _watchNumber) return;
        _polling = true;
        try
        {
            var fresh = await Workspace.GitHub.PullRequestAsync(_watchNumber, cts.Token);
            await ReadCommitDateAsync(fresh, cts.Token);
            if (cts.IsCancellationRequested || _selected?.Number != fresh.Number) return;
            ApplyFresh(fresh);
        }
        catch (Exception ex) when (ex is OperationCanceledException or Services.CommandFailedException or System.Text.Json.JsonException) { }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>Puts a pull request just read in place of the old one: its row in the list, the card, the buttons and the badge.</summary>
    private void ApplyFresh(GhPullRequest fresh)
    {
        var index = _pullRequests.FindIndex(p => p.Number == fresh.Number);
        if (index >= 0 && index < PullRequestList.Items.Count)
        {
            _pullRequests[index] = fresh;
            _rebuilding = true;
            try
            {
                PullRequestList.Items[index] = BuildRow(fresh);
                PullRequestList.SelectedIndex = index;
            }
            finally
            {
                _rebuilding = false;
            }
        }
        ShowDetail(fresh, keepFiles: true);
        Shell.ShowCount(Screen.Review, Attention.Review(_pullRequests, Workspace.Login, Workspace.Role));
    }

    /// <summary>Selects this pull request on the next load, for a Review link on another screen.</summary>
    public void SelectOnLoad(int number) => _selectOnLoad = number;

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);
    private void OpenOnGitHub_Click(object sender, RoutedEventArgs e) { if (_selected is not null) Shell.OpenUrl(_selected.Url); }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        int keep = _selectOnLoad ?? _selected?.Number ?? 0;
        _selectOnLoad = null;
        // A push since the last load gives a pull request a newer latest commit (issue 119).
        _latestCommits.Clear();
        // What the role allows here: nothing for an admin, no bypass for write and maintain, or that it couldn't be read (issue 81).
        NotAdminText.Text = Roles.ReviewNotice(Workspace.Role);
        NotAdminNotice.Visibility = Workspace.IdentityKnown && NotAdminText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Read again while GitHub is still working a merge state out, as it is for a few seconds after a merge.
        _pullRequests = await Workspace.GitHub.OpenPullRequestsSettledAsync(Services.GitHubService.SettleDelay, ct);
        // Waiting for review first, then the rest, newest first within each group.
        _pullRequests = _pullRequests
            .OrderBy(p => p.IsDraft ? 2 : ReviewRules.CanMerge(p) ? 1 : 0)
            .ThenByDescending(p => p.Number)
            .ToList();
        // The navigation's badge: the pull requests waiting on a reviewer other than their author (issue 114), and an
        // admin's own, which wait on the admin to merge them (issue 130).
        Shell.ShowCount(Screen.Review, Attention.Review(_pullRequests, Workspace.Login, Workspace.Role));

        // The review rules on the default branch, for the confirmation of Update the branch from main (issue 96).
        _rules = null;
        if (Repo.OwnerAndName.Length > 0 && Repo.DefaultBranch.Length > 0)
        {
            var (status, rules) = await Workspace.GitHub.BranchRulesAsync(Repo.OwnerAndName, Repo.DefaultBranch, ct);
            if (status == ApiStatus.Ok) _rules = rules;
        }
        // The checks those rules require, else classic protection's, for a pull request with none yet (issue 119).
        _requiredChecks = await Workspace.GitHub.RequiredChecksAsync(_rules, Repo.OwnerAndName, Repo.DefaultBranch, ct);

        // Only when one of the user's own pull requests is in conflict: whether its branch is checked out here (issue 210).
        _currentBranch = "";
        if (Repo.HasFolder && _pullRequests.Any(p => ReviewRules.HasConflicts(p) && ReviewRules.IsOwn(p, Workspace.Login)))
        {
            try { _currentBranch = (await Workspace.Git.StatusAsync(ct)).Branch; }
            catch (Services.CommandFailedException) { }
        }

        // Rebuilding the list raises SelectionChanged; that is this load reselecting, not the user choosing.
        _rebuilding = true;
        try
        {
            PullRequestList.Items.Clear();
            _noteHosts.Clear();
            foreach (var pr in _pullRequests) PullRequestList.Items.Add(BuildRow(pr));
            NoPullRequestsText.Visibility = _pullRequests.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var stale = ReviewRules.NeedingUpdate(_pullRequests);
            NeedsUpdateText.Text = string.Format(Strings.Review_NeedsUpdate, stale.Count, Repo.DefaultBranch, string.Join(", ", stale.Select(p => $"#{p.Number}")));
            NeedsUpdateText.Visibility = stale.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            var again = _pullRequests.FirstOrDefault(p => p.Number == keep);
            if (again is not null) PullRequestList.SelectedIndex = _pullRequests.IndexOf(again);
            else ShowDetail(null);
            _selected = again;
        }
        finally
        {
            _rebuilding = false;
        }
        // A Refresh after a merge keeps the line, without pull requests that are no longer open (issue 133).
        if (_afterMerge is not null) _afterMerge = AfterMerge.StillOpen(_afterMerge, _pullRequests);
        ShowAfterMerge();
        if (_selected is not null) await ShowDetailAsync(_selected, ct);
        await ShowSharedFilesAsync(ct);
    }

    // Shared files and after a merge (issue 133)

    /// <summary>
    /// Reads every open pull request's files in one call, as Status does (issue 99), and notes under each row the
    /// other open pull requests that change the same files: up to three files and how many more, the full list in
    /// the note's tooltip and in the row's help text.
    /// </summary>
    private async Task ShowSharedFilesAsync(CancellationToken ct)
    {
        _filesOf = [];
        if (_pullRequests.Count == 0) return;
        List<GhPullRequest> withFiles;
        try { withFiles = await Workspace.GitHub.OpenPullRequestFilesAsync(ct); }
        catch (Services.CommandFailedException) { return; }
        _filesOf = withFiles.ToDictionary(p => p.Number, p => p.Files.Select(f => f.Path).ToList());

        var sets = _pullRequests.Select(p => new ChangeSet(p.Number, p.Author?.Login ?? "", p.HeadRefName, _filesOf.TryGetValue(p.Number, out var f) ? f : [])).ToList();
        var shared = SharedFiles.Find(sets);
        for (int i = 0; i < sets.Count; i++)
        {
            if (shared[i].Count == 0 || sets[i].PullRequest is not int number || !_noteHosts.TryGetValue(number, out var host)) continue;
            var full = new List<string>();
            foreach (var other in shared[i])
            {
                if (other.PullRequest is not int otherNumber) continue;
                var (shown, more) = SharedFiles.Shorten(other.Files);
                var list = more > 0 ? string.Format(Strings.Status_SharedMore, string.Join(", ", shown), more) : string.Join(", ", shown);
                var all = string.Format(Strings.Status_SharedWith, otherNumber, other.Author, string.Join(", ", other.Files));
                var text = string.Format(Strings.Status_SharedWith, otherNumber, other.Author, list);
                var note = new TextBlock { Text = text, Style = (Style)FindResource("HelperText"), Foreground = UiHelpers.Brush("WarningBrush"), TextWrapping = TextWrapping.Wrap, ToolTip = all, Margin = new Thickness(0, 2, 0, 0) };
                AutomationProperties.SetName(note, text);
                AutomationProperties.SetHelpText(note, all);
                host.Children.Add(note);
                full.Add(all);
            }
            if (PullRequestList.Items.OfType<ListBoxItem>().FirstOrDefault(item => item.Tag is GhPullRequest p && p.Number == number) is { } row)
                AutomationProperties.SetHelpText(row, string.Join(" ", full));
        }
    }

    /// <summary>
    /// After a merge here: reloads, then names the user's other open pull requests, those sharing files with the merged
    /// one first, and says so once to screen readers. The merged one's files come from the last load, or are read now.
    /// </summary>
    private async Task AfterMergeAsync(GhPullRequest merged, List<string>? knownFiles, CancellationToken ct)
    {
        _selected = null;
        _afterMerge = null;
        _justMerged = merged.Number;
        // The merge leaves a merged branch for Tidy up, and other branches behind: its badge is read again (issue 174).
        Shell.RecountAfter(CountedAction.Merged);
        IReadOnlyCollection<string> mergedFiles = knownFiles ?? [];
        if (knownFiles is null)
        {
            try { mergedFiles = (await Workspace.GitHub.PullRequestFilesAsync(merged.Number, ct)).Files.Select(f => f.Path).ToList(); }
            catch (Services.CommandFailedException) { }
        }
        await RefreshAsync(ct);

        var local = new HashSet<string>(StringComparer.Ordinal);
        var elsewhere = new HashSet<string>(StringComparer.Ordinal);
        if (Repo.HasFolder)
        {
            local = (await Workspace.Git.LocalBranchesAsync(ct)).ToHashSet(StringComparer.Ordinal);
            elsewhere = BranchUpdate.OtherWorktreeBranches(await Workspace.Git.WorktreeListAsync(ct), Repo.Folder);
        }
        _mergedNumber = merged.Number;
        _afterMerge = AfterMerge.Named(merged.Number, mergedFiles, _pullRequests, _filesOf, Workspace.Login, local, elsewhere, Repo.DefaultBranch);
        ShowAfterMerge();
        if (_afterMerge.Count > 0)
        {
            var named = _afterMerge.Select(r => r.SharesFiles ? string.Format(Strings.Review_AfterMergeSaySharing, r.PullRequest) : $"#{r.PullRequest}");
            Shell.Announce(string.Format(Strings.Review_AfterMergeSay, merged.Number, Repo.DefaultBranch, string.Join(", ", named)));
        }
    }

    /// <summary>The line after a merge: one row per pull request, with the files it shares and why it can't be updated here; hidden when there are none.</summary>
    private void ShowAfterMerge()
    {
        // After a merge here, a link to Tidy up, the step that follows, for a repository with a folder (issue 173).
        var next = _justMerged is null ? null : NextStep.After(WorkflowStep.Merged, Workspace.Role, Repo.HasFolder);
        ShowNextStep(NextNotice, NextText, NextLink, next, NextStep.Text(WorkflowStep.Merged, Screen.TidyUp, Repo.DefaultBranch, _justMerged ?? 0));

        var rows = _afterMerge ?? [];
        AfterMergeNotice.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AfterMergeRows.Children.Clear();
        if (rows.Count == 0) return;
        AfterMergeText.Text = string.Format(Strings.Review_AfterMerge, _mergedNumber, Repo.DefaultBranch);
        foreach (var row in rows)
        {
            var (shown, more) = SharedFiles.Shorten(row.Shared);
            var list = more > 0 ? string.Format(Strings.Status_SharedMore, string.Join(", ", shown), more) : string.Join(", ", shown);
            var reason = row.Block switch
            {
                BranchUpdateBlock.NotInClone => Strings.Tidy_UpdateNotInClone,
                BranchUpdateBlock.InOtherWorktree => Strings.Tidy_UpdateInWorktree,
                _ => "",
            };
            string Line(string files) => (row.SharesFiles ? string.Format(Strings.Review_AfterMergeShares, row.PullRequest, row.Branch, files) : string.Format(Strings.Review_AfterMergeRow, row.PullRequest, row.Branch))
                + (reason.Length > 0 ? ". " + reason : "");
            var text = Line(list);
            var all = Line(string.Join(", ", row.Shared));
            var line = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, ToolTip = all, Margin = new Thickness(0, 1, 0, 1) };
            AutomationProperties.SetName(line, text);
            AutomationProperties.SetHelpText(line, all);
            AfterMergeRows.Children.Add(line);
        }
        var label = string.Format(Strings.Review_AfterMergeUpdate, Repo.DefaultBranch);
        AfterMergeButton.Content = label;
        AutomationProperties.SetName(AfterMergeButton, label);
        AfterMergeButton.Visibility = rows.Any(r => r.Block == BranchUpdateBlock.None) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Tidy up's update on the named branches that are in this clone and not checked out in another worktree (issue
    /// 133): the uncommitted-changes check and the confirmation, a fetch, then <see cref="Services.BranchUpdater"/> on
    /// those behind main, ending on main, and each result reported as Tidy up reports it.
    /// </summary>
    private void AfterMergeUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_afterMerge is not { } rows) return;
        var branches = rows.Where(r => r.Block == BranchUpdateBlock.None).Select(r => r.Branch).ToList();
        if (branches.Count == 0) return;
        if (!Shell.Confirm(string.Format(Strings.Tidy_ConfirmUpdate, Repo.DefaultBranch, string.Join("\n", branches)), string.Format(Strings.Review_AfterMergeUpdate, Repo.DefaultBranch))) return;

        _ = Shell.RunAsync(async ct =>
        {
            var status = await Workspace.Git.StatusAsync(ct);
            if (!status.IsClean) { Shell.ShowError(string.Format(Strings.Tidy_UpdateUncommitted, status.Changes.Count)); return; }
            try { await Workspace.Git.FetchAsync(ct); }
            catch (Services.CommandFailedException ex) { Workspace.Runner.Note(string.Format(Strings.Tidy_UpdateFetchFailed, ex.Message)); }

            // Which of them can be updated here now, by Tidy up's rule: in this clone, not in another worktree, behind main.
            var named = _pullRequests.Where(p => rows.Any(r => r.PullRequest == p.Number)).ToList();
            var local = (await Workspace.Git.LocalBranchesAsync(ct)).ToHashSet(StringComparer.Ordinal);
            var elsewhere = BranchUpdate.OtherWorktreeBranches(await Workspace.Git.WorktreeListAsync(ct), Repo.Folder);
            var behind = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pr in named.Where(p => local.Contains(p.HeadRefName)))
                behind[pr.HeadRefName] = await Workspace.Git.BehindCountAsync(pr.HeadRefName, Repo.DefaultBranch, ct);
            var ready = BranchUpdate.Rows(named, local, elsewhere, behind, Repo.DefaultBranch, new UpdateCost(Known: true, LastPushApproval: false, DismissesApprovals: false))
                .Where(r => r.Tickable).Select(r => r.Branch).ToList();

            _afterMerge = null;
            ShowAfterMerge();
            if (ready.Count == 0)
            {
                await RefreshAsync(ct);
                Shell.ShowInfo(string.Format(Strings.Review_AfterMergeNothing, Repo.DefaultBranch));
                return;
            }
            var results = await new Services.BranchUpdater(Workspace.Git).UpdateAsync(ready, Repo.DefaultBranch, ct);
            int updated = results.Count(r => r.Outcome == Services.BranchUpdateOutcome.Updated);
            Shell.Announce(string.Format(Strings.Tidy_UpdateDone, updated, ready.Count));
            await RefreshAsync(ct);
            // Each with its pull request, so a conflict names it (issue 210).
            Shell.ShowInfo(string.Join("\n\n", results.Select(r => Services.BranchUpdater.Describe(r, Repo.DefaultBranch, named.FirstOrDefault(p => p.HeadRefName == r.Branch)?.Number))));
        });
    }

    private ListBoxItem BuildRow(GhPullRequest pr)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = $"#{pr.Number}  {pr.Title}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = string.Format(Strings.Review_By, pr.Author?.Login ?? "", pr.HeadRefName), Style = (Style)FindResource("HelperText"), Margin = new Thickness(0, 2, 0, 0) });
        // The shared-files notes go here once the files are read (issue 133).
        _noteHosts[pr.Number] = text;

        var tags = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        foreach (var tag in TagsFor(pr)) { tag.Margin = new Thickness(4, 2, 0, 2); tags.Children.Add(tag); }

        Grid.SetColumn(tags, 1);
        row.Children.Add(text); row.Children.Add(tags);
        var item = new ListBoxItem { Content = row, Tag = pr, Padding = new Thickness(8, 6, 8, 6) };
        AutomationProperties.SetName(item, $"#{pr.Number} {pr.Title}, {pr.Author?.Login}, {StateText(pr)}");
        return item;
    }

    private IEnumerable<Border> TagsFor(GhPullRequest pr)
    {
        if (pr.IsDraft) yield return UiHelpers.Tag(Strings.Review_Draft);
        if (ReviewRules.IsOwn(pr, Workspace.Login)) yield return UiHelpers.Tag(Strings.Review_Own, "PrimarySofterBrush", "TertiaryBrush");
        yield return UiHelpers.ChecksTag(pr.ChecksBucket);
        yield return UiHelpers.ReviewTag(pr.ReviewDecision);
        yield return StateTag(pr);
    }

    private static Border StateTag(GhPullRequest pr) => pr.MergeStateStatus.ToUpperInvariant() switch
    {
        "CLEAN" => UiHelpers.Tag(Strings.Review_State_Clean, "SuccessSoftBrush", "SuccessBrush"),
        "BEHIND" => UiHelpers.Tag(Strings.Review_State_Behind, "QuaternarySofterBrush", "NeutralMutedBrush"),
        "DIRTY" => UiHelpers.Tag(Strings.Review_State_Dirty, "DangerSoftBrush", "DangerBrush"),
        "BLOCKED" => UiHelpers.Tag(Strings.Review_State_Blocked, "QuaternarySofterBrush", "NeutralMutedBrush"),
        "UNSTABLE" => UiHelpers.Tag(Strings.Review_State_Unstable, "DangerSoftBrush", "DangerBrush"),
        "DRAFT" => UiHelpers.Tag(Strings.Review_Draft),
        "" or "UNKNOWN" => UiHelpers.Tag(Strings.Review_State_Computing, "QuaternarySofterBrush", "NeutralMutedBrush"),
        _ => UiHelpers.Tag(Strings.Review_State_Unknown),
    };

    // Required checks not started yet (issue 119): what the rules require, and each pull request's latest commit, read
    // only while it has no checks.
    private List<string> _requiredChecks = [];
    private readonly Dictionary<int, DateTime?> _latestCommits = [];
    private bool _holdBypass;

    /// <summary>What a pull request with no checks is waiting for, counted from the later of its opening and its latest commit.</summary>
    private ChecksWait WaitFor(GhPullRequest pr)
        => ReviewRules.NoChecksWait(pr, _requiredChecks, ReviewRules.WaitingSince(pr.CreatedAt, _latestCommits.GetValueOrDefault(pr.Number)), DateTime.UtcNow);

    /// <summary>Whether the latest commit's date is still wanted: no checks on it, checks required, and not read yet.</summary>
    private bool NeedsCommitDate(GhPullRequest pr) => pr.StatusCheckRollup.Count == 0 && _requiredChecks.Count > 0 && !pr.IsDraft && !_latestCommits.ContainsKey(pr.Number);

    private async Task ReadCommitDateAsync(GhPullRequest pr, CancellationToken ct)
    {
        if (NeedsCommitDate(pr)) _latestCommits[pr.Number] = await Workspace.GitHub.LatestCommitDateAsync(pr.Number, ct);
    }

    /// <summary>
    /// Why the merge can't go ahead; running checks come first, whatever else is in the way (issue 117), then
    /// required checks not started yet (issue 119).
    /// </summary>
    private string StateText(GhPullRequest pr)
        => pr.IsDraft ? BlockerText(pr)
         : ReviewRules.ChecksRunning(pr) ? Strings.Review_Why_ChecksRunning
         : WaitFor(pr) == ChecksWait.NotStarted ? Strings.Review_Why_NotStarted
         : BlockerText(pr);

    private string BlockerText(GhPullRequest pr) => ReviewRules.Blocker(pr) switch
    {
        MergeBlocker.None => Strings.Review_Why_None,
        MergeBlocker.Draft => Strings.Review_Why_Draft,
        MergeBlocker.NotApproved => Strings.Review_Why_NotApproved,
        MergeBlocker.ChangesRequested => Strings.Review_Why_ChangesRequested,
        MergeBlocker.ChecksFailed => Strings.Review_Why_ChecksFailed,
        MergeBlocker.ChecksRunning => Strings.Review_Why_ChecksRunning,
        // The user's own resolves it here or in a Claude Code session; someone else's only its author can (issue 210).
        MergeBlocker.Conflicts => string.Format(ReviewRules.IsOwn(pr, Workspace.Login) ? Strings.Review_Why_ConflictsOwn : Strings.Review_Why_ConflictsOthers, Repo.DefaultBranch),
        MergeBlocker.Behind => Strings.Review_Why_Behind,
        MergeBlocker.Computing => Strings.Review_Why_Computing,
        _ => Strings.Review_Why_Blocked,
    };

    /// <summary>
    /// Reads the pull request again just before a merge and stops when main has moved under it: the buttons were
    /// set from an earlier read, and a merge on a stale state is what gh would otherwise refuse, or worse, do.
    /// </summary>
    private async Task<bool> StillMergeableAsync(GhPullRequest pr, bool bypass, CancellationToken ct)
    {
        var fresh = await Workspace.GitHub.SettledPullRequestAsync(pr.Number, Services.GitHubService.SettleDelay, ct);
        await ReadCommitDateAsync(fresh, ct);
        if (ReviewRules.MayMerge(fresh, bypass, WaitFor(fresh))) return true;
        var why = StateText(fresh);
        Shell.Announce(string.Format(Strings.Review_StateChanged, pr.Number, why));
        await RefreshAsync(ct);
        Shell.ShowError(string.Format(Strings.Review_StateChanged, pr.Number, why));
        return false;
    }

    private void PullRequestList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rebuilding) return;
        if (PullRequestList.SelectedItem is not ListBoxItem { Tag: GhPullRequest pr }) return;
        if (ReferenceEquals(pr, _selected)) return;
        // Only a load: a newer pick takes its place rather than being turned away.
        _ = Shell.RunPickAsync(ct => ShowDetailAsync(pr, ct));
    }

    private async Task ShowDetailAsync(GhPullRequest pr, CancellationToken ct)
    {
        ShowDetail(pr);
        var withFiles = await Workspace.GitHub.PullRequestFilesAsync(pr.Number, ct);
        if (!ReferenceEquals(_selected, pr)) return;
        FilesPanel.Children.Clear();
        foreach (var file in withFiles.Files)
        {
            var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var path = UiHelpers.Text(file.Path, "MonoText");
            var counts = new TextBlock { Text = string.Format(Strings.Review_FileCounts, file.Additions, file.Deletions), Style = (Style)FindResource("HelperText"), Margin = new Thickness(12, 0, 0, 0) };
            Grid.SetColumn(counts, 1);
            row.Children.Add(path); row.Children.Add(counts);
            AutomationProperties.SetName(row, $"{file.Path} {counts.Text}");
            FilesPanel.Children.Add(row);
        }
        FilesSummary.Text = string.Format(Strings.Review_FilesCount, withFiles.Files.Count, withFiles.Files.Sum(f => f.Additions), withFiles.Files.Sum(f => f.Deletions));

        // A pull request with no checks yet: when its latest commit was made, for how long to wait for them (issue 119).
        if (NeedsCommitDate(pr))
        {
            await ReadCommitDateAsync(pr, ct);
            if (ReferenceEquals(_selected, pr)) ShowDetail(pr, keepFiles: true);
        }

        // With changes requested, what has happened since the review, from one read for this pull request alone (issue 201).
        if (IsChangesRequested(pr))
        {
            (SinceReview Since, string HeadOid)? read;
            try { read = await Workspace.GitHub.ActivitySinceReviewAsync(pr.Number, ct); }
            catch (Services.CommandFailedException) { read = null; }
            if (!ReferenceEquals(_selected, pr)) return;
            _since = read is { } r ? (pr.Number, r.Since, r.HeadOid) : null;
            ShowSince(pr);
        }
    }

    private static bool IsChangesRequested(GhPullRequest pr) => pr.ReviewDecision.Equals(ReviewActivity.ChangesRequested, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The commits and comments since the latest changes-requested review, or that there are none, and the why line
    /// saying so when commits other than merges have been pushed since (issue 201). Hidden for any other pull request,
    /// or once its changes are no longer requested.
    /// </summary>
    private void ShowSince(GhPullRequest pr)
    {
        SinceRows.Children.Clear();
        if (_since is not { } since || since.Number != pr.Number || !IsChangesRequested(pr))
        {
            SincePanel.Visibility = Visibility.Collapsed;
            return;
        }
        var review = since.Since.Review;
        var reviewer = review.Author.Length > 0 ? review.Author : Strings.Comment_UnknownAuthor;
        var intro = string.Format(Strings.Review_SinceIntro, reviewer, IssueBodyView.DateAndTime(review.SubmittedAt));
        SinceText.Text = since.Since.IsEmpty ? intro + " " + Strings.Review_SinceNothing : intro;

        foreach (var commit in since.Since.Commits)
        {
            var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var shortOid = commit.Oid.Length > 7 ? commit.Oid[..7] : commit.Oid;
            var url = ReviewActivity.CommitUrl(pr.Url, commit.Oid);
            var open = new Button { Content = shortOid, Style = (Style)FindResource("LinkButton"), FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 8, 0) };
            open.Click += (_, _) => Shell.OpenUrl(url);
            AutomationProperties.SetName(open, string.Format(Strings.Review_SinceCommitOpen, shortOid));
            var author = commit.Author.Length > 0 ? commit.Author : Strings.Comment_UnknownAuthor;
            var text = new TextBlock { Text = string.Format(Strings.Review_SinceCommit, commit.Headline, author, IssueBodyView.DateAndTime(commit.CommittedAt)), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            row.Children.Add(open); row.Children.Add(text);
            if (commit.IsMerge)
            {
                var tag = UiHelpers.Tag(Strings.Review_SinceMerge, "QuaternarySofterBrush", "NeutralMutedBrush");
                tag.Margin = new Thickness(8, 0, 0, 0);
                tag.VerticalAlignment = VerticalAlignment.Top;
                tag.ToolTip = Strings.Review_SinceMergeHelp;
                Grid.SetColumn(tag, 2);
                row.Children.Add(tag);
                // The row's grid isn't in the automation tree, so the text carries what the tag means.
                AutomationProperties.SetHelpText(text, Strings.Review_SinceMergeHelp);
            }
            SinceRows.Children.Add(row);
        }
        foreach (var comment in since.Since.Comments)
        {
            var who = comment.Author.Length > 0 ? comment.Author : Strings.Comment_UnknownAuthor;
            var when = IssueBodyView.DateAndTime(comment.CreatedAt);
            var first = ReviewActivity.FirstLine(comment.Text);
            var line = comment.Kind switch
            {
                ActivityCommentKind.Line => string.Format(Strings.Review_SinceLineComment, who, when, comment.Path, first),
                ActivityCommentKind.Review => string.Format(Strings.Review_SinceReviewText, who, when, first),
                _ => string.Format(Strings.Review_SinceComment, who, when, first),
            };
            var block = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), ToolTip = comment.Text.Trim() };
            AutomationProperties.SetName(block, line);
            SinceRows.Children.Add(block);
        }
        SinceRows.Visibility = since.Since.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        SinceLink.Visibility = since.Since.Commits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SincePanel.Visibility = Visibility.Visible;

        // The why line says the author has pushed since, once a commit other than a merge follows the review.
        if (since.Since.HasFix && WhyText.Text == Strings.Review_Why_ChangesRequested) WhyText.Text = Strings.Review_Why_ChangesPushed;
    }

    private void SinceLink_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr || _since is not { } since || since.Number != pr.Number) return;
        Shell.OpenUrl(ReviewActivity.ChangesUrl(pr.Url, since.Since.Review.CommitOid, since.HeadOid));
    }

    /// <summary>Fills the detail card from what the list already knows; the files come afterwards.</summary>
    private void ShowDetail(GhPullRequest? pr, bool keepFiles = false)
    {
        _selected = pr;
        DetailCard.Visibility = pr is null ? Visibility.Collapsed : Visibility.Visible;
        SelectPromptText.Visibility = pr is null && _pullRequests.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (pr is null) { StopWatching(); _banner.Update(0, false, [], ""); return; }

        bool own = ReviewRules.IsOwn(pr, Workspace.Login);
        DetailTitle.Text = $"#{pr.Number}  {pr.Title}";
        DetailTags.Children.Clear();
        foreach (var tag in TagsFor(pr)) { tag.Margin = new Thickness(0, 2, 6, 2); DetailTags.Children.Add(tag); }
        WhyText.Text = StateText(pr);
        WhyText.Foreground = UiHelpers.Brush(ReviewRules.CanMerge(pr) ? "SuccessBrush" : "TextSecondaryBrush");
        // What has happened since changes were requested stays through a re-read of the same pull request (issue 201).
        if (_since?.Number != pr.Number) _since = null;
        ShowSince(pr);
        // A re-read while checks run keeps the files already shown; they don't change with the checks.
        if (!keepFiles)
        {
            FilesPanel.Children.Clear();
            FilesSummary.Text = Strings.Review_FilesLoading;
        }

        // The banner while the checks run (issue 117) or the required ones haven't started (issue 119), and the
        // watcher that clears it when they finish.
        bool running = ReviewRules.ChecksRunning(pr);
        var wait = WaitFor(pr);
        var state = running ? ChecksBannerState.Running
                  : wait == ChecksWait.NotStarted ? ChecksBannerState.NotStarted
                  : wait == ChecksWait.NoneAfterLimit ? ChecksBannerState.NoneAfterLimit
                  : ChecksBannerState.Hidden;
        var say = _banner.Update(pr.Number, state, ReviewRules.RunningChecks(pr), state == ChecksBannerState.NoneAfterLimit ? Strings.Review_NoneAfterLimit : Strings.Review_ChecksWait);
        if (say.Length > 0) Shell.Announce(say);
        if (running || wait == ChecksWait.NotStarted) StartWatching(pr.Number); else StopWatching();
        _holdBypass = ReviewRules.HoldsBypass(pr, wait);
        BypassWaitsText.Visibility = _holdBypass ? Visibility.Visible : Visibility.Collapsed;

        OwnNote.Visibility = own && !pr.IsDraft ? Visibility.Visible : Visibility.Collapsed;
        // A reload of the same pull request keeps what the user has typed; a different one starts clean.
        if (pr.Number != _shownNumber)
        {
            CommentBox.Clear();
            ReasonBox.Clear();
        }
        _shownNumber = pr.Number;
        ApproveButton.IsEnabled = ReviewRules.CanApprove(pr, Workspace.Login);
        UpdateCommentButtons();
        MergeButton.IsEnabled = ReviewRules.CanMerge(pr);
        UpdateBranchButton.Visibility = ReviewRules.OffersUpdateBranch(pr) ? Visibility.Visible : Visibility.Collapsed;
        AskAuthorButton.Visibility = ReviewRules.OffersAskAuthor(pr, Workspace.Login) ? Visibility.Visible : Visibility.Collapsed;
        ShowConflictLink(pr);
        // The bypass needs admin rights as well as the repository's setting (issues 74 and 81); where either rules it
        // out, a line says which.
        bool roleAllows = Roles.CanBypass(Workspace.Role);
        bool offered = Repo.OffersBypass && roleAllows;
        BypassPanel.Visibility = ReviewRules.OffersBypass(pr, Workspace.Login, offered) ? Visibility.Visible : Visibility.Collapsed;
        BypassOffText.Visibility = ReviewRules.BypassTurnedOff(pr, Workspace.Login, offered) ? Visibility.Visible : Visibility.Collapsed;
        BypassOffText.Text = roleAllows ? Strings.Review_BypassOff : Roles.NeedsAdmin(Workspace.Role, Repo.OwnerAndName, Strings.Review_BypassNeedsAdmin);
        BypassOwnText.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        UpdateBypassButton();
    }

    /// <summary>
    /// The link under the why line for the user's own pull request in conflict (issue 210): to Fix a problem when its
    /// branch is checked out here, else to Tidy up, whose Local branches switches to it. Hidden otherwise.
    /// </summary>
    private void ShowConflictLink(GhPullRequest pr)
    {
        var route = ReviewRules.ConflictRouteFor(pr, Workspace.Login, Repo.HasFolder, _currentBranch);
        var label = route switch
        {
            ConflictRoute.FixProblem => Strings.Review_ConflictsFix,
            ConflictRoute.TidyUp => string.Format(Strings.Review_ConflictsSwitch, pr.HeadRefName),
            _ => "",
        };
        ConflictLink.Content = label;
        ConflictLink.Tag = route == ConflictRoute.FixProblem ? Screen.FixProblem : Screen.TidyUp;
        AutomationProperties.SetName(ConflictLink, label);
        ConflictLink.Visibility = route == ConflictRoute.None ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ConflictLink_Click(object sender, RoutedEventArgs e) => OpenNextStep(sender);

    private void CommentBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCommentButtons();
    private void ReasonBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateBypassButton();

    private void UpdateCommentButtons()
        => RequestChangesButton.IsEnabled = _selected is not null && ReviewRules.CanRequestChanges(_selected, Workspace.Login) && CommentBox.Text.Trim().Length > 0;

    // Merge with bypass waits for running checks too (issue 117).
    private void UpdateBypassButton() => BypassButton.IsEnabled = _selected is not null && ReasonBox.Text.Trim().Length > 0 && !_holdBypass;

    // Actions

    /// <summary>
    /// Review's confirmation for an action on a pull request: the repository across the top in large type, the
    /// action in words, a button that names the repository, and for a merge the name typed first unless the
    /// repository's settings turn that off (issue 66). True only when the named button was pressed.
    /// </summary>
    private bool ConfirmAction(ReviewAction action, string actionText)
    {
        var notes = new List<string>();
        if (Workspace.Login.Length > 0 && Repo.Owner.Length > 0 && !Repo.Owner.Equals(Workspace.Login, StringComparison.OrdinalIgnoreCase))
            notes.Add(string.Format(Strings.Confirm_OwnedBy, Repo.Owner));
        if (Repo.KeepsOwnConventions) notes.Add(Strings.Confirm_KeepsOwn);
        var window = new Windows.ConfirmActionWindow(action, Repo.OwnerAndName, actionText, string.Join("  ", notes),
            ReviewConfirm.NeedsTypedName(action, Repo.TypeNameToMerge));
        return Shell.ShowDialog(window);
    }

    private void Approve_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr) return;
        if (!ConfirmAction(ReviewAction.Approve, string.Format(Strings.Review_ConfirmApprove, pr.Number, pr.Title))) return;
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.GitHub.ApproveAsync(pr.Number, ct);
            Shell.Announce(string.Format(Strings.Review_DidApprove, pr.Number));
            await RefreshAsync(ct);
        });
    }

    private void RequestChanges_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr) return;
        var comment = CommentBox.Text.Trim();
        if (comment.Length == 0) { Shell.ShowError(Strings.Review_CommentNeeded); return; }
        if (!ConfirmAction(ReviewAction.RequestChanges, string.Format(Strings.Review_ConfirmRequestChanges, pr.Number, comment))) return;
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.GitHub.RequestChangesAsync(pr.Number, comment, ct);
            Shell.Announce(string.Format(Strings.Review_DidRequestChanges, pr.Number));
            await RefreshAsync(ct);
        });
    }

    private void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr) return;
        if (!ConfirmAction(ReviewAction.Merge, string.Format(Strings.Review_ConfirmMerge, pr.Number, pr.Title, Repo.DefaultBranch, pr.HeadRefName))) return;
        _ = Shell.RunAsync(async ct =>
        {
            if (!await StillMergeableAsync(pr, bypass: false, ct)) return;
            var files = _filesOf.TryGetValue(pr.Number, out var known) ? known : null;
            await Workspace.GitHub.MergeAsync(pr.Number, ct);
            Shell.Announce(string.Format(Strings.Review_DidMerge, pr.Number));
            await AfterMergeAsync(pr, files, ct);
        });
    }

    /// <summary>
    /// On someone else's pull request: pushing a merge commit to their branch makes the reviewer its last pusher,
    /// so the confirmation says what that costs under the branch's rules first (issue 96).
    /// </summary>
    private void UpdateBranch_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr) return;
        if (ReviewRules.ConfirmsUpdateBranch(pr, Workspace.Login))
        {
            var text = string.Format(Strings.Review_ConfirmUpdateBranch, pr.Number, pr.Title, Repo.DefaultBranch, pr.Author?.Login ?? "", pr.HeadRefName)
                + "\n\n" + ReviewConfirm.CostText(ReviewRules.CostOfUpdate(_rules), Repo.DefaultBranch);
            if (!ConfirmAction(ReviewAction.UpdateBranch, text)) return;
        }
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.GitHub.UpdateBranchAsync(pr.Number, ct);
            Shell.Announce(string.Format(await PullAfterUpdateAsync(pr.HeadRefName, ct), pr.Number));
            await RefreshAsync(ct);
        });
    }

    /// <summary>
    /// The update pushed a merge commit to the branch on GitHub, so a copy checked out here is now behind it (issue
    /// 165). With a clean working tree and no commits of its own it is fast-forwarded; otherwise the announcement
    /// says it wasn't pulled and where the pull is. Returns the announcement's text. A branch that isn't checked out
    /// here is left: the updater and Save and share bring it level when it is next used.
    /// </summary>
    private async Task<string> PullAfterUpdateAsync(string branch, CancellationToken ct)
    {
        try
        {
            var before = await Workspace.Git.StatusAsync(ct);
            if (before.Branch != branch) return Strings.Review_DidUpdateBranch;
            await Workspace.Git.FetchAsync(ct);
            var status = await Workspace.Git.StatusAsync(ct);
            if (UpstreamSync.PullsAfterUpdate(true, status.IsClean, status.AheadOfUpstream, status.BehindUpstream))
            {
                await Workspace.Git.FastForwardToOriginAsync(branch, ct);
                return Strings.Review_DidUpdateBranchPulled;
            }
            return UpstreamSync.SaysNotPulled(true, status.IsClean, status.AheadOfUpstream, status.BehindUpstream) ? Strings.Review_DidUpdateBranchNotPulled : Strings.Review_DidUpdateBranch;
        }
        catch (Services.CommandFailedException ex)
        {
            // The update itself went through on GitHub; only the pull here didn't.
            Workspace.Runner.Note(ex.Message);
            return Strings.Review_DidUpdateBranchNotPulled;
        }
    }

    /// <summary>Posts a comment naming the author and asking them to merge main into their branch; nothing is pushed (issue 96).</summary>
    private void AskAuthor_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr || pr.Author?.Login is not { Length: > 0 } author) return;
        var comment = ReviewRules.AskAuthorComment(author, Repo.DefaultBranch, ReviewRules.HasConflicts(pr));
        if (!ConfirmAction(ReviewAction.AskAuthor, string.Format(Strings.Review_ConfirmAskAuthor, pr.Number, comment.Trim()))) return;
        _ = Shell.RunAsync(async ct =>
        {
            await Workspace.GitHub.CommentOnPullRequestAsync(pr.Number, comment, ct);
            Shell.Announce(string.Format(Strings.Review_DidAskAuthor, author, pr.Number));
            await RefreshAsync(ct);
        });
    }

    private void Bypass_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } pr) return;
        // The repository's settings may have turned the bypass off since the card was shown (issue 74).
        if (!Repo.OffersBypass) { Shell.ShowError(Strings.Review_BypassOff); return; }
        if (!Roles.CanBypass(Workspace.Role)) { Shell.ShowError(Roles.NeedsAdmin(Workspace.Role, Repo.OwnerAndName, Strings.Review_BypassNeedsAdmin)); return; }
        var reason = ReasonBox.Text.Trim();
        if (reason.Length == 0) { Shell.ShowError(Strings.Review_ReasonNeeded); return; }
        if (!ConfirmAction(ReviewAction.Bypass, string.Format(Strings.Review_ConfirmBypass, pr.Number, reason, pr.HeadRefName))) return;
        _ = Shell.RunAsync(async ct =>
        {
            if (!await StillMergeableAsync(pr, bypass: true, ct)) return;
            var files = _filesOf.TryGetValue(pr.Number, out var known) ? known : null;
            await Workspace.GitHub.BypassMergeAsync(pr.Number, reason, ct);
            Shell.Announce(string.Format(Strings.Review_DidBypass, pr.Number));
            await AfterMergeAsync(pr, files, ct);
        });
    }
}
