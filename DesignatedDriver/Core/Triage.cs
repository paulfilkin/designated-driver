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
public static class Triage
{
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
