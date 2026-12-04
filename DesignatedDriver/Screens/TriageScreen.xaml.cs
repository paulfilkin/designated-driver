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
/// comment on it.
/// </summary>
public partial class TriageScreen : ScreenBase
{
    private List<TriageRow> _rows = [];
    private Dictionary<int, TriageActivity> _activity = [];
    // Each row's comment line, so a reply updates its own row without reloading the list.
    private readonly Dictionary<int, TextBlock> _activityLines = [];
    private bool _hasBoard;
    private string _pickedUrl = "";
    private int _pickedNumber;

    public TriageScreen(IShell shell) : base(shell)
    {
        InitializeComponent();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = Shell.RunAsync(RefreshAsync);
    private void OpenIssue_Click(object sender, RoutedEventArgs e) { if (_pickedUrl.Length > 0) Shell.OpenUrl(_pickedUrl); }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var keep = _pickedNumber;

        // The open issues, the board's columns where there is a board, and the issues that mention the user.
        var issues = await Workspace.GitHub.OpenIssuesAsync(ct);
        var columns = new Dictionary<int, string>();
        string boardNote = "";
        _hasBoard = false;
        if (Workspace.Board is not null)
        {
            try
            {
                foreach (var item in (await Workspace.GitHub.ProjectItemsAsync(ct)).Items.Where(i => i.IsIssue)) columns[item.Number] = item.Status;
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
        var mentioned = await Workspace.GitHub.MentionedIssuesAsync(ct);

        var rows = Triage.Select(issues, columns, Repo.BacklogColumn, Repo.OpenQuestionsLabel, mentioned);
        _activity = await Workspace.GitHub.IssueActivityAsync([.. rows.Select(r => r.Issue.Number)], ct);
        _rows = Triage.Order(rows, _activity);

        var sources = Triage.SourcesText(_hasBoard, Repo.BacklogColumn, Repo.OpenQuestionsLabel);
        SourcesNote.Text = boardNote.Length > 0 ? sources + " " + boardNote : sources;
        ShowIssues();

        // The issue picked before a refresh stays picked while it is still listed. The pick's own comment read is
        // skipped while this load runs, so the comments are read here.
        if (keep > 0 && FindIssueItem(keep) is { } again)
        {
            IssueList.SelectedItem = again;
            IssueList.ScrollIntoView(again);
            await ReadCommentsAsync(keep, ct);
        }
    }

    private void ShowIssues()
    {
        IssueList.Items.Clear();
        _activityLines.Clear();
        foreach (var row in _rows)
        {
            var panel = new Grid();
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var number = new TextBlock { Text = $"#{row.Issue.Number}", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = row.Issue.Title, TextWrapping = TextWrapping.Wrap });
            var tags = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            var reasons = Triage.ReasonTexts(row.Reasons);
            foreach (var reason in reasons) tags.Children.Add(UiHelpers.Tag(reason, "InfoSoftBrush", "PrimaryStrongBrush"));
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

            var item = new ListBoxItem { Content = panel, Tag = row };
            AutomationProperties.SetName(item, $"#{row.Issue.Number} {row.Issue.Title}");
            IssueList.Items.Add(item);
            ShowActivity(row.Issue.Number);
        }
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        IssueList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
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

    private void IssueList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => ShowIssueCard(((IssueList.SelectedItem as ListBoxItem)?.Tag as TriageRow)?.Issue);

    /// <summary>The picked issue as Start work's card shows it; its comments follow from one read for it alone.</summary>
    private void ShowIssueCard(GhIssue? issue)
    {
        IssueCard.Visibility = issue is null ? Visibility.Collapsed : Visibility.Visible;
        _pickedUrl = issue?.Url ?? "";
        // A reply written for one issue is never posted on another: picking a different issue clears the box.
        if ((issue?.Number ?? 0) != _pickedNumber) ReplyBox.Text = "";
        _pickedNumber = issue?.Number ?? 0;
        UpdateReplyButton();
        if (issue is null) return;

        IssueCardTitle.Text = $"#{issue.Number}  {issue.Title}";
        IssueCardTags.Children.Clear();
        foreach (var label in issue.Labels)
        {
            var chip = UiHelpers.LabelChip(label);
            chip.Margin = new Thickness(0, 0, 6, 4);
            IssueCardTags.Children.Add(chip);
        }
        IssueCardTags.Visibility = issue.Labels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var opened = IssueBodyView.Date(issue.CreatedAt);
        IssueCardOpened.Text = opened.Length == 0 ? "" : issue.Author is { Login.Length: > 0 } author ? string.Format(Strings.StartWork_OpenedBy, author.Login, opened) : string.Format(Strings.StartWork_OpenedOn, opened);
        IssueCardOpened.Visibility = IssueCardOpened.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        IssueBodyPanel.Children.Clear();
        CommentsPanel.Children.Clear();
        var blocks = IssueBodyView.Elements(issue.Body).ToList();
        if (blocks.Count == 0) IssueBodyPanel.Children.Add(UiHelpers.Text(Strings.StartWork_NoDescription, "HelperText"));
        foreach (var block in blocks) IssueBodyPanel.Children.Add(block);
        IssueBodyScroller.ScrollToTop();

        // As a pick, so a newer pick takes its place; not while an action runs, which would refuse it.
        var number = issue.Number;
        if (!Shell.IsBusy) _ = Shell.RunPickAsync(ct => ReadCommentsAsync(number, ct));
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

    // Reply

    private void ReplyBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateReplyButton();

    private void UpdateReplyButton()
    {
        if (PostReplyButton is null) return;
        PostReplyButton.IsEnabled = _pickedNumber > 0 && ReplyBox.Text.Trim().Length > 0 && !Shell.IsBusy;
    }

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
        UpdateReplyButton();
        _ = Dispatcher.BeginInvoke(() => ReplyBox.Focus(), DispatcherPriority.Input);
    }
}
