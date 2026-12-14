using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Screens;

/// <summary>
/// Triage (issue 112): the issues waiting on a decision, from the board's backlog column, the repository's
/// open-questions label and mentions of the user; the picked issue with its comments; and a reply box that posts a
/// comment on it. Record decision and Make ready (issue 113) change the issue's labels and its card, for triage access
/// and above.
/// </summary>
public partial class TriageScreen : ScreenBase
{
    private List<TriageRow> _rows = [];
    private Dictionary<int, TriageActivity> _activity = [];
    // Each row's comment line, so a reply updates its own row without reloading the list.
    private readonly Dictionary<int, TextBlock> _activityLines = [];
    // Each issue's card on the board, for Make ready; an issue not on the board has none.
    private readonly Dictionary<int, string> _itemIds = [];
    private bool _hasBoard;
    private string _pickedUrl = "";
    private int _pickedNumber;
    private GhIssue? _picked;
    // The issue the reply and decision boxes were written for, kept through a refresh that picks it again.
    private int _draftFor;
    // The tick for the issues waiting on your reply (issue 147): kept while the app runs, across screens and
    // repositories, and not saved.
    private static bool _waitingOnly;
    // Set once the list has been read, so the tick doesn't show an empty list or a nought badge before then.
    private bool _listed;
    // Set while the tick rebuilds the list, so putting the pick back doesn't read its comments again.
    private bool _rebuilding;

    public TriageScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
        WaitingBox.IsChecked = _waitingOnly;
    }

    /// <summary>The list shows only the issues waiting on your reply: ticked, and who you are is known.</summary>
    private bool Filtered => _waitingOnly && Workspace.Login.Length > 0;

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunRefreshAsync(RefreshAsync);
    private void OpenIssue_Click(object sender, RoutedEventArgs e) { if (_pickedUrl.Length > 0) Shell.OpenUrl(_pickedUrl); }
    private void OpenBoard_Click(object sender, RoutedEventArgs e) => OpenBoard();

    protected override async Task LoadAsync(CancellationToken ct)
    {
        ShowBoardLink(BoardLink);

        var keep = _pickedNumber;

        // The open issues, the board's columns where there is a board, and the issues that mention the user.
        var issues = await Workspace.GitHub.OpenIssuesAsync(ct);
        var columns = new Dictionary<int, string>();
        _itemIds.Clear();
        string boardNote = "";
        _hasBoard = false;
        // With no open issues the list is empty, so the board and the mentions aren't read (issue 158).
        bool readsMore = Triage.ReadsBoardAndMentions(issues.Count);
        if (!readsMore)
        {
            _hasBoard = Workspace.Board is not null;
            if (!_hasBoard) boardNote = Strings.Triage_NoBoard;
        }
        else if (Workspace.Board is not null)
        {
            try
            {
                foreach (var item in (await Workspace.GitHub.ProjectItemsAsync(ct)).Items.Where(i => i.IsIssue))
                {
                    columns[item.Number] = item.Status;
                    _itemIds[item.Number] = item.Id;
                }
                _hasBoard = true;
            }
            catch (Services.CommandFailedException ex)
            {
                // Without the project scope the board can't be read; the label and mentions are still listed.
                boardNote = string.Format(Strings.Triage_BoardUnavailable, ex.Message);
            }
        }
        else
        {
            boardNote = Strings.Triage_NoBoard;
        }
        List<int> mentioned = readsMore ? await Workspace.GitHub.MentionedIssuesAsync(ct) : [];

        var rows = Triage.Select(issues, columns, Repo.BacklogColumn, Repo.OpenQuestionsLabel, mentioned);
        _activity = await Workspace.GitHub.IssueActivityAsync([.. rows.Select(r => r.Issue.Number)], ct);
        _rows = Triage.Order(rows, _activity);

        var sources = Triage.SourcesText(_hasBoard, Repo.BacklogColumn, Repo.OpenQuestionsLabel);
        SourcesNote.Text = boardNote.Length > 0 ? sources + " " + boardNote : sources;
        if (DecidedByBox.Text.Trim().Length == 0) DecidedByBox.Text = Workspace.Login;
        WaitingBox.IsEnabled = Workspace.Login.Length > 0;
        ShowIssues();
        _listed = true;

        // The issue picked before a refresh stays picked while it is still listed. The pick's own comment read is
        // skipped while this load runs, so the comments are read here.
        if (keep > 0 && FindIssueItem(keep) is { } again)
        {
            IssueList.SelectedItem = again;
            IssueList.ScrollIntoView(again);
            await ReadCommentsAsync(keep, ct);
        }
    }

    /// <summary>The filter box has text in it (issue 202).</summary>
    private bool TextFiltered => FilterBox.Text.Trim().Length > 0;

    /// <summary>
    /// The list, or with the tick only the issues waiting on your reply, and only those matching the filter box's
    /// text (issue 202). The tick's filter is worked out here alone, so a row stays after you reply until the next
    /// Refresh or tick.
    /// </summary>
    private void ShowIssues()
    {
        IssueList.Items.Clear();
        _activityLines.Clear();
        var text = FilterBox.Text;
        foreach (var row in (Filtered ? Triage.WaitingOnYou(_rows, _activity, Workspace.Login) : _rows).Where(r => Triage.MatchesText(r.Issue, text)))
        {
            var item = new ListBoxItem { Content = RowContent(row), Tag = row };
            AutomationProperties.SetName(item, $"#{row.Issue.Number} {row.Issue.Title}");
            IssueList.Items.Add(item);
            ShowActivity(row.Issue.Number);
        }
        ShowEmpty();
    }

    private void ShowEmpty()
    {
        // The navigation's badge follows the list (issue 114), counting every issue whether shown or not (issue 147).
        Shell.ShowCount(Screen.Triage, _rows.Count);
        var shown = IssueList.Items.Count;
        // With text typed, an empty list is the filter's doing; else the tick's (issue 202).
        EmptyText.Text = _rows.Count == 0 ? Strings.Triage_Empty : TextFiltered ? Strings.Triage_NoneMatch : Strings.Triage_EmptyWaiting;
        EmptyText.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        IssueList.Visibility = shown == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowingNote.Text = _rows.Count > 0 ? Triage.ShowingText(shown, _rows.Count, Filtered, TextFiltered) : "";
        ShowingNote.Visibility = ShowingNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Waiting_Changed(object sender, RoutedEventArgs e)
    {
        _waitingOnly = WaitingBox.IsChecked == true;
        if (!IsLoaded || !_listed) return;
        Rebuild();
        if (ShowingNote.Text.Length > 0) Shell.Announce(ShowingNote.Text);
    }

    /// <summary>
    /// Narrows the list as the text is typed (issue 202). The count is announced when it changes, not on every key,
    /// and when the box is cleared the list is whole again.
    /// </summary>
    private void Filter_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || !_listed) return;
        var before = ShowingNote.Text;
        Rebuild();
        if (ShowingNote.Text != before && ShowingNote.Text.Length > 0) Shell.Announce(ShowingNote.Text);
    }

    /// <summary>
    /// Filters the list in place from the comment lines already read and the text typed, with no call to GitHub. The
    /// picked issue stays picked, its card and boxes as they were, while it is still listed.
    /// </summary>
    private void Rebuild()
    {
        var keep = _pickedNumber;
        _rebuilding = true;
        try
        {
            ShowIssues();
            if (keep > 0 && FindIssueItem(keep) is { } again)
            {
                IssueList.SelectedItem = again;
                IssueList.ScrollIntoView(again);
            }
        }
        finally
        {
            _rebuilding = false;
        }
        if (IssueList.SelectedItem is null) ShowIssueCard(null);
    }

    /// <summary>A row: number, title, why it is listed, labels, comment line, and its column on the right.</summary>
    private Grid RowContent(TriageRow row)
    {
        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var number = new TextBlock { Text = $"#{row.Issue.Number}", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = row.Issue.Title, TextWrapping = TextWrapping.Wrap });
        var tags = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        foreach (var reason in Triage.ReasonTexts(row.Reasons)) tags.Children.Add(UiHelpers.Tag(reason, "InfoSoftBrush", "PrimaryStrongBrush"));
        foreach (var label in row.Issue.Labels) tags.Children.Add(UiHelpers.LabelChip(label));
        body.Children.Add(tags);
        var activity = new TextBlock { Style = (Style)FindResource("HelperText"), Margin = new Thickness(0, 3, 0, 0) };
        body.Children.Add(activity);
        _activityLines[row.Issue.Number] = activity;

        var column = UiHelpers.Tag(row.Column.Length > 0 ? row.Column : Strings.StartWork_NotOnBoard);
        column.VerticalAlignment = VerticalAlignment.Top;
        if (!_hasBoard) column.Visibility = Visibility.Collapsed;

        Grid.SetColumn(body, 1); Grid.SetColumn(column, 2);
        panel.Children.Add(number); panel.Children.Add(body); panel.Children.Add(column);
        return panel;
    }

    /// <summary>
    /// Puts a changed row in place of the old one without reloading the list or losing the pick: its item keeps its
    /// place and selection. A row with no reason left to be listed is taken off, which ends the pick.
    /// </summary>
    private void ReplaceRow(TriageRow row)
    {
        var index = _rows.FindIndex(r => r.Issue.Number == row.Issue.Number);
        if (index < 0 || FindIssueItem(row.Issue.Number) is not { } item) return;
        if (row.Reasons == TriageReason.None)
        {
            _rows.RemoveAt(index);
            _activityLines.Remove(row.Issue.Number);
            IssueList.Items.Remove(item);
            ShowEmpty();
            return;
        }
        _rows[index] = row;
        item.Tag = row;
        item.Content = RowContent(row);
        ShowActivity(row.Issue.Number);
        if (row.Issue.Number == _pickedNumber) ShowPicked(row.Issue);
    }

    /// <summary>A row's comment line from what is known of its comments, and the row's help text with its reasons and that line.</summary>
    private void ShowActivity(int number)
    {
        if (!_activityLines.TryGetValue(number, out var line)) return;
        var activity = _activity.GetValueOrDefault(number);
        line.Text = Triage.ActivityText(activity, IssueBodyView.Date(activity?.LastAt ?? default));
        line.Visibility = line.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (FindIssueItem(number) is { Tag: TriageRow row } item)
            AutomationProperties.SetHelpText(item, string.Join(", ", Triage.ReasonTexts(row.Reasons).Append(line.Text).Where(t => t.Length > 0)));
    }

    private ListBoxItem? FindIssueItem(int number)
        => IssueList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is TriageRow row && row.Issue.Number == number);

    private TriageRow? RowOf(int number) => _rows.FirstOrDefault(r => r.Issue.Number == number);

    private void IssueList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rebuilding) return;
        ShowIssueCard(((IssueList.SelectedItem as ListBoxItem)?.Tag as TriageRow)?.Issue);
    }

    /// <summary>The picked issue as Start work's card shows it; its comments follow from one read for it alone.</summary>
    private void ShowIssueCard(GhIssue? issue)
    {
        IssueCard.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
        _pickedUrl = issue?.Url ?? "";
        _pickedNumber = issue?.Number ?? 0;
        _picked = issue;
        // What was written for one issue is never posted on another: picking a different issue clears the boxes.
        if (issue is not null && issue.Number != _draftFor)
        {
            ReplyBox.Text = "";
            DecisionBox.Text = "";
            UpdateTextNotice.Visibility = Visibility.Collapsed;
            _draftFor = issue.Number;
        }
        UpdateButtons();
        if (issue is null) return;

        IssueCardTitle.Text = $"#{issue.Number}  {issue.Title}";
        var opened = IssueBodyView.Date(issue.CreatedAt);
        IssueCardOpened.Text = opened.Length == 0 ? "" : issue.Author is { Login.Length: > 0 } author ? string.Format(Strings.StartWork_OpenedBy, author.Login, opened) : string.Format(Strings.StartWork_OpenedOn, opened);
        IssueCardOpened.Visibility = IssueCardOpened.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        IssueBodyPanel.Children.Clear();
        CommentsPanel.Children.Clear();
        var blocks = IssueBodyView.Elements(issue.Body).ToList();
        if (blocks.Count == 0) IssueBodyPanel.Children.Add(UiHelpers.Text(Strings.StartWork_NoDescription, "HelperText"));
        foreach (var block in blocks) IssueBodyPanel.Children.Add(block);
        IssueBodyScroller.ScrollToTop();
        ShowPicked(issue);

        // As a pick, so a newer pick takes its place; not while an action runs, which would refuse it.
        var number = issue.Number;
        if (!Shell.IsBusy) _ = Shell.RunPickAsync(ct => ReadCommentsAsync(number, ct));
    }

    /// <summary>The parts of the card that follow the issue's labels: its label chips, the actions offered and the priority chosen.</summary>
    private void ShowPicked(GhIssue issue)
    {
        _picked = issue;
        IssueCardTags.Children.Clear();
        foreach (var label in issue.Labels)
        {
            var chip = UiHelpers.LabelChip(label);
            chip.Margin = new Thickness(0, 0, 6, 4);
            IssueCardTags.Children.Add(chip);
        }
        IssueCardTags.Visibility = issue.Labels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Record decision needs the repository's wording; Make ready needs a board that could be read (issue 113).
        bool canTriage = Roles.CanTriage(Workspace.Role);
        DecisionPanel.Visibility = Repo.DecisionWording.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReadyPanel.Visibility = _hasBoard ? Visibility.Visible : Visibility.Collapsed;
        bool offered = DecisionPanel.Visibility == Visibility.Visible || ReadyPanel.Visibility == Visibility.Visible;
        RoleNote.Text = canTriage ? "" : string.Format(Strings.Triage_NeedsTriage, Repo.OwnerAndName, Roles.Name(Workspace.Role));
        RoleNote.Visibility = offered && !canTriage ? Visibility.Visible : Visibility.Collapsed;

        // The priority list starts at the issue's own priority, if it has one.
        PriorityRow.Visibility = Repo.PriorityLabels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var current = IssuePriority.Label(issue.LabelNames, Repo.PriorityLabels);
        PriorityCombo.Items.Clear();
        PriorityCombo.Items.Add(new ComboBoxItem { Content = Strings.Triage_NoPriority, Tag = "" });
        foreach (var label in Repo.PriorityLabels) PriorityCombo.Items.Add(new ComboBoxItem { Content = label, Tag = label });
        PriorityCombo.SelectedItem = PriorityCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => current.Length > 0 && ((string)i.Tag).Equals(current, StringComparison.OrdinalIgnoreCase)) ?? PriorityCombo.Items[0];
        UpdateButtons();
    }

    /// <summary>Reads the issue's comments and shows them, bringing its row's comment line up to date with them.</summary>
    private async Task ReadCommentsAsync(int number, CancellationToken ct)
    {
        var comments = await Workspace.GitHub.IssueCommentsAsync(number, ct);
        _activity[number] = Triage.ActivityOf(comments);
        ShowActivity(number);
        ShowComments(number, comments);
    }

    /// <summary>The issue's comments under its body, oldest first, unless another issue has been picked meanwhile; no section when it has none.</summary>
    private void ShowComments(int number, List<GhIssueComment> comments)
    {
        if (number != _pickedNumber) return;
        CommentsPanel.Children.Clear();
        if (comments.Count == 0) return;
        var heading = new TextBlock { Text = string.Format(Strings.Comment_Section, comments.Count), FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 14, 0, 0) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
        CommentsPanel.Children.Add(heading);
        foreach (var comment in comments.OrderBy(c => c.CreatedAt)) CommentsPanel.Children.Add(IssueBodyView.Comment(comment));
    }

    private void ReplyBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();
    private void DecisionBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();
    private void PriorityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private string ChosenPriority => (PriorityCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    /// <summary>The buttons were worked out while work ran; work them out again now it has ended (issue 141).</summary>
    public override void WorkEnded() => UpdateButtons();

    /// <summary>Each action's button, and why Make ready refuses when it does.</summary>
    private void UpdateButtons()
    {
        if (PostReplyButton is null || RecordDecisionButton is null || MakeReadyButton is null) return;
        // Held only while an action runs: a load or the comments read gives way to the click (issue 141).
        bool picked = _picked is not null && !Shell.IsActionRunning;
        bool canTriage = Roles.CanTriage(Workspace.Role);
        PostReplyButton.IsEnabled = picked && ReplyBox.Text.Trim().Length > 0;
        RecordDecisionButton.IsEnabled = picked && canTriage && Triage.DecisionLines(DecisionBox.Text).Count > 0;
        var refusal = _picked is null ? "" : Triage.MakeReadyRefusal(_picked.LabelNames, Repo.OpenQuestionsLabel, Repo.ReadyNeedsPriority && Repo.PriorityLabels.Count > 0, ChosenPriority);
        ReadyNote.Text = refusal;
        ReadyNote.Visibility = refusal.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MakeReadyButton.IsEnabled = picked && canTriage && refusal.Length == 0;
    }

    // Reply

    private void PostReply_Click(object sender, RoutedEventArgs e)
    {
        var text = ReplyBox.Text.Trim();
        if (_pickedNumber <= 0 || text.Length == 0) return;
        _ = PostReplyAsync(_pickedNumber, text);
    }

    /// <summary>
    /// Posts the reply, then reads the issue's comments again so the card and its row show it, without reloading the
    /// list. The box is cleared and the focus goes back to it.
    /// </summary>
    private async Task PostReplyAsync(int number, string text)
    {
        await Shell.RunAsync(async ct =>
        {
            await Workspace.GitHub.CommentOnIssueAsync(number, text + "\n", ct);
            ReplyBox.Text = "";
            await ReadCommentsAsync(number, ct);
            Shell.Announce(string.Format(Strings.Triage_Replied, number));
        });
        UpdateButtons();
        _ = Dispatcher.BeginInvoke(() => ReplyBox.Focus(), DispatcherPriority.Input);
    }

    // Record decision and Make ready (issue 113)

    /// <summary>Runs an action, then brings the buttons up to date and puts the focus back on the list.</summary>
    private async Task ActAsync(Func<CancellationToken, Task> work)
    {
        await Shell.RunAsync(work);
        UpdateButtons();
        _ = Dispatcher.BeginInvoke(() => { if (IssueList.SelectedItem is ListBoxItem item) item.Focus(); else IssueList.Focus(); }, DispatcherPriority.Input);
    }

    /// <summary>
    /// Posts the decisions as one comment in the repository's wording, removes the open-questions label if the issue
    /// has it, and shows the reminder to update the issue's text.
    /// </summary>
    private void RecordDecision_Click(object sender, RoutedEventArgs e)
    {
        if (_picked is not { } issue) return;
        var comment = Triage.DecisionComment(Repo.DecisionWording, DecidedByBox.Text, DateTime.Now, Triage.DecisionLines(DecisionBox.Text));
        if (comment.Length == 0) return;
        var number = issue.Number;
        var open = Triage.OpenQuestionsOn(issue.LabelNames, Repo.OpenQuestionsLabel);
        _ = ActAsync(async ct =>
        {
            await Workspace.GitHub.CommentOnIssueAsync(number, comment, ct);
            if (open.Length > 0) await Workspace.GitHub.EditLabelsAsync(number, [], [open], ct);
            DecisionBox.Text = "";
            var fresh = await Workspace.GitHub.IssueAsync(number, ct);
            // Still listed until the next load, so Make ready can follow; the label is no longer a reason.
            if (RowOf(number) is { } row) ReplaceRow(row with { Issue = fresh, Reasons = row.Reasons == TriageReason.OpenQuestions ? row.Reasons : row.Reasons & ~TriageReason.OpenQuestions });
            await ReadCommentsAsync(number, ct);
            if (number == _pickedNumber) UpdateTextNotice.Visibility = Visibility.Visible;
            Shell.Announce(string.Format(Strings.Triage_DecisionRecorded, number));
        });
    }

    /// <summary>
    /// Sets the chosen priority, removing any other, and moves the card to the ready column, adding the issue to the
    /// board first if it isn't on it. The issue leaves the list unless it mentions the user.
    /// </summary>
    private void MakeReady_Click(object sender, RoutedEventArgs e)
    {
        if (_picked is not { } issue || Workspace.Board is not { } board) return;
        var chosen = ChosenPriority;
        if (Triage.MakeReadyRefusal(issue.LabelNames, Repo.OpenQuestionsLabel, Repo.ReadyNeedsPriority && Repo.PriorityLabels.Count > 0, chosen).Length > 0) return;
        var number = issue.Number;
        _ = ActAsync(async ct =>
        {
            // The column first, so nothing changes on a board that has none.
            var ready = BoardColumns.ReadyFor(Repo.ReadyColumn, (await Workspace.GitHub.ProjectFieldsAsync(ct)).StatusOptions);
            if (ready.Length == 0) throw new InvalidOperationException(Strings.Triage_NoReadyColumn);
            var (add, remove) = Triage.PriorityChanges(issue.LabelNames, Repo.PriorityLabels, chosen);
            await Workspace.GitHub.EditLabelsAsync(number, add, remove, ct);
            if (!_itemIds.TryGetValue(number, out var itemId) || itemId.Length == 0)
            {
                itemId = await Workspace.GitHub.AddToBoardAsync(board, issue.Url, ct);
                _itemIds[number] = itemId;
            }
            if (!await Workspace.GitHub.MoveCardAsync(issue.Url, itemId, ready, ct)) throw new InvalidOperationException(string.Format(Strings.Triage_ColumnMissing, ready));
            var fresh = await Workspace.GitHub.IssueAsync(number, ct);
            if (RowOf(number) is { } row) ReplaceRow(row with { Issue = fresh, Column = ready, Reasons = row.Reasons & TriageReason.Mentioned });
            Shell.Announce(string.Format(Strings.Triage_MadeReady, number, ready));
        });
    }
}
