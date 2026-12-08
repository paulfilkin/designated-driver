using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>Why an issue is on the Triage screen's list; an issue can have more than one reason.</summary>
[Flags]
public enum TriageReason
{
    None = 0,
    /// <summary>Its card is in the board's backlog column.</summary>
    Backlog = 1,
    /// <summary>It has the repository's open-questions label.</summary>
    OpenQuestions = 2,
    /// <summary>It mentions the signed-in user.</summary>
    Mentioned = 4,
}

/// <summary>An issue's comments in brief: how many, and who made the last one and when. LastAt is default when it has none.</summary>
public sealed record TriageActivity(int Count, string LastAuthor, DateTime LastAt);

/// <summary>One issue on the Triage list: the issue, its board column (empty when not on the board) and why it is listed.</summary>
public sealed record TriageRow(GhIssue Issue, string Column, TriageReason Reasons);

/// <summary>
/// The Triage screen's list (issue 112): the open issues in the board's backlog column, those with the repository's
/// open-questions label and those that mention the signed-in user, each once, with why it is listed, most recent
/// activity first. Pure, so the self-test covers it.
/// </summary>
public static partial class Triage
{
    /// <summary>
    /// Whether to read the board's items and the issues that mention the user (issue 158). Both only add reasons to
    /// open issues, so with none open the list is empty without them, and the board read costs about 100 GraphQL points.
    /// </summary>
    public static bool ReadsBoardAndMentions(int openIssues) => openIssues > 0;

    /// <summary>
    /// The issues waiting on triage. The backlog column is the profile's, else Backlog; the label matches without
    /// regard to case, and an empty one lists no issue by label. An issue given twice is kept once.
    /// </summary>
    public static List<TriageRow> Select(IEnumerable<GhIssue> issues, IReadOnlyDictionary<int, string> columns, string backlogColumn,
        string openQuestionsLabel, IReadOnlyCollection<int> mentioned)
    {
        var backlog = BoardColumns.BacklogFor(backlogColumn).Trim();
        var label = openQuestionsLabel.Trim();
        var rows = new List<TriageRow>();
        var seen = new HashSet<int>();
        foreach (var issue in issues)
        {
            if (!seen.Add(issue.Number)) continue;
            var column = columns.TryGetValue(issue.Number, out var c) ? c : "";
            var reasons = TriageReason.None;
            if (column.Trim().Equals(backlog, StringComparison.OrdinalIgnoreCase)) reasons |= TriageReason.Backlog;
            if (label.Length > 0 && issue.LabelNames.Any(l => l.Trim().Equals(label, StringComparison.OrdinalIgnoreCase))) reasons |= TriageReason.OpenQuestions;
            if (mentioned.Contains(issue.Number)) reasons |= TriageReason.Mentioned;
            if (reasons != TriageReason.None) rows.Add(new TriageRow(issue, column, reasons));
        }
        return rows;
    }

    /// <summary>When an issue last moved: its last comment, or else when it was opened.</summary>
    public static DateTime LastActivity(GhIssue issue, TriageActivity? activity)
        => activity is { Count: > 0 } a && a.LastAt != default ? a.LastAt : issue.CreatedAt;

    /// <summary>Most recent activity first, then by number; an issue whose comments weren't read counts from when it was opened.</summary>
    public static List<TriageRow> Order(IEnumerable<TriageRow> rows, IReadOnlyDictionary<int, TriageActivity> activity)
        => [.. rows.OrderByDescending(r => LastActivity(r.Issue, activity.GetValueOrDefault(r.Issue.Number))).ThenBy(r => r.Issue.Number)];

    /// <summary>
    /// The rows waiting on the user's reply (issue 147): the last comment is by someone else, logins compared without
    /// regard to case. A row with no comments isn't kept; one whose comments weren't read is, since it can't be ruled
    /// out. With no login known, every row is kept. Order is kept.
    /// </summary>
    public static List<TriageRow> WaitingOnYou(IEnumerable<TriageRow> rows, IReadOnlyDictionary<int, TriageActivity> activity, string login)
        => [.. rows.Where(r => login.Length == 0
            || activity.GetValueOrDefault(r.Issue.Number) is not { } a
            || a.Count > 0 && !a.LastAuthor.Equals(login, StringComparison.OrdinalIgnoreCase))];

    /// <summary>
    /// Whether an issue matches the filter box (issue 202): every word typed appears in its number, written with #,
    /// its title or its labels, without regard to case, by the Repositories filter's rule. Empty text matches all.
    /// </summary>
    public static bool MatchesText(GhIssue issue, string text)
        => RepositoryFilter.MatchesWords($"#{issue.Number} {issue.Title} {string.Join(" ", issue.LabelNames)}", text);

    /// <summary>
    /// The line under the list's sources while a filter is on (issue 202): how many of the listed issues are shown,
    /// and which filter narrows them. Empty when neither is on.
    /// </summary>
    public static string ShowingText(int shown, int total, bool waitingOnly, bool textFilter)
        => (waitingOnly, textFilter) switch
        {
            (true, true) => string.Format(Strings.Triage_ShowingBoth, shown, total),
            (true, false) => string.Format(Strings.Triage_Showing, shown, total),
            (false, true) => string.Format(Strings.Triage_ShowingMatches, shown, total),
            _ => "",
        };

    /// <summary>A row's comment line, with the date already written as the screen writes dates; empty when the comments weren't read.</summary>
    public static string ActivityText(TriageActivity? activity, string lastDate)
    {
        if (activity is null) return "";
        if (activity.Count == 0) return Strings.Triage_NoComments;
        var author = activity.LastAuthor.Length > 0 ? activity.LastAuthor : Strings.Comment_UnknownAuthor;
        return activity.Count == 1 ? string.Format(Strings.Triage_OneComment, author, lastDate) : string.Format(Strings.Triage_Comments, activity.Count, author, lastDate);
    }

    /// <summary>The comment line's facts from an issue's comments as read on a pick.</summary>
    public static TriageActivity ActivityOf(IReadOnlyList<GhIssueComment> comments)
    {
        if (comments.Count == 0) return new TriageActivity(0, "", default);
        var last = comments.MaxBy(c => c.CreatedAt)!;
        return new TriageActivity(comments.Count, last.Author?.Login ?? "", last.CreatedAt);
    }

    /// <summary>What the list is made of, for the line above it: the backlog column only when the board was read, the label only when one is set.</summary>
    public static string SourcesText(bool boardRead, string backlogColumn, string openQuestionsLabel)
    {
        var column = BoardColumns.BacklogFor(backlogColumn).Trim();
        var label = openQuestionsLabel.Trim();
        return (boardRead, label.Length > 0) switch
        {
            (true, true) => string.Format(Strings.Triage_FromBoardAndLabel, column, label),
            (true, false) => string.Format(Strings.Triage_FromBoardNoLabel, column),
            (false, true) => string.Format(Strings.Triage_FromLabel, label),
            _ => Strings.Triage_FromMentions,
        };
    }

    // Record decision and Make ready (issue 113)

    /// <summary>The decisions from the box, one per line: blank lines dropped, and a number already written at the start removed so it isn't numbered twice.</summary>
    public static List<string> DecisionLines(string text)
        => [.. text.Replace("\r\n", "\n").Split('\n').Select(l => LeadingNumber().Replace(l.Trim(), "").Trim()).Where(l => l.Length > 0)];

    /// <summary>
    /// The comment Record decision posts: "{wording} ({names}, {date}):", or "{wording} ({date}):" with no names, the
    /// date as 2026-12-04, then the decisions numbered. Empty when there is no wording or no decision.
    /// </summary>
    public static string DecisionComment(string wording, string names, DateTime date, IReadOnlyList<string> decisions)
    {
        if (wording.Trim().Length == 0 || decisions.Count == 0) return "";
        var when = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var heading = names.Trim().Length > 0 ? $"{wording.Trim()} ({names.Trim()}, {when}):" : $"{wording.Trim()} ({when}):";
        return heading + "\n\n" + string.Join("\n", decisions.Select((d, i) => $"{i + 1}. {d}")) + "\n";
    }

    /// <summary>The issue's own spelling of the open-questions label when it has it, else empty.</summary>
    public static string OpenQuestionsOn(IEnumerable<string> issueLabels, string openQuestionsLabel)
    {
        var label = openQuestionsLabel.Trim();
        return label.Length == 0 ? "" : issueLabels.FirstOrDefault(l => l.Trim().Equals(label, StringComparison.OrdinalIgnoreCase)) ?? "";
    }

    /// <summary>Why Make ready refuses, or empty when it may go ahead: the open-questions label is still on, or a priority is needed and none is chosen.</summary>
    public static string MakeReadyRefusal(IEnumerable<string> issueLabels, string openQuestionsLabel, bool needsPriority, string chosenPriority)
    {
        var open = OpenQuestionsOn(issueLabels, openQuestionsLabel);
        if (open.Length > 0) return string.Format(Strings.Triage_RefuseOpenQuestions, open);
        if (needsPriority && chosenPriority.Trim().Length == 0) return Strings.Triage_RefuseNoPriority;
        return "";
    }

    /// <summary>
    /// The labels Make ready adds and removes: the chosen priority, unless the issue has it, and every other priority
    /// label the issue has, in the issue's spelling, so it ends with one priority. No choice changes nothing.
    /// </summary>
    public static (List<string> Add, List<string> Remove) PriorityChanges(IEnumerable<string> issueLabels, IReadOnlyList<string> priorityLabels, string chosenPriority)
    {
        var chosen = chosenPriority.Trim();
        if (chosen.Length == 0) return ([], []);
        var have = issueLabels.ToList();
        var remove = have.Where(l => !l.Trim().Equals(chosen, StringComparison.OrdinalIgnoreCase)
            && priorityLabels.Any(p => p.Trim().Equals(l.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
        var add = have.Any(l => l.Trim().Equals(chosen, StringComparison.OrdinalIgnoreCase)) ? new List<string>() : [chosen];
        return (add, remove);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d+[.)]\s+")]
    private static partial System.Text.RegularExpressions.Regex LeadingNumber();

    /// <summary>The reasons as the row's tags, in a fixed order.</summary>
    public static List<string> ReasonTexts(TriageReason reasons)
    {
        var texts = new List<string>();
        if (reasons.HasFlag(TriageReason.Backlog)) texts.Add(Strings.Triage_InBacklog);
        if (reasons.HasFlag(TriageReason.OpenQuestions)) texts.Add(Strings.Triage_OpenQuestions);
        if (reasons.HasFlag(TriageReason.Mentioned)) texts.Add(Strings.Triage_MentionsYou);
        return texts;
    }
}
