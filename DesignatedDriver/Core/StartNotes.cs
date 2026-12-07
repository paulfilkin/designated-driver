using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>
/// What Start work says about the picked issue before the branch is made (issue 170): that it is assigned to
/// someone else, and that it isn't in the column for issues ready to pick up. The lines show under the branch name
/// and in the confirmation; they warn, and Start stays on. An issue assigned only to the user gets neither: it is
/// their own work being picked up again. Pure, so the self-test covers it.
/// </summary>
public static class StartNotes
{
    /// <summary>
    /// The assignees other than the user, compared without regard to case. With the user's login unknown, all of them.
    /// </summary>
    public static List<string> OtherAssignees(IEnumerable<string> assignees, string login)
        => [.. assignees.Where(a => a.Length > 0 && !(login.Length > 0 && a.Equals(login, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>True when the issue is assigned, and to nobody but the user.</summary>
    public static bool OnlyMine(IEnumerable<string> assignees, string login)
    {
        var named = assignees.Where(a => a.Length > 0).ToList();
        return login.Length > 0 && named.Count > 0 && named.All(a => a.Equals(login, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The name of the column for issues ready to pick up: the profile's, else the convention's two.</summary>
    public static string ReadyName(string profileColumn) => profileColumn.Trim().Length > 0 ? profileColumn.Trim() : Strings.StartWork_ReadyColumns;

    /// <summary>
    /// The lines for the picked issue, none when there is nothing to say. The column is only looked at when the
    /// board was read (hasBoard); onBoard says whether the issue has a card on it.
    /// </summary>
    public static List<string> Lines(int issue, IReadOnlyList<string> assignees, string login, bool hasBoard, bool onBoard, string column, string profileReadyColumn)
    {
        var lines = new List<string>();
        if (OnlyMine(assignees, login)) return lines;

        var others = OtherAssignees(assignees, login);
        if (others.Count > 0) lines.Add(string.Format(Strings.StartWork_AssignedElsewhere, issue, string.Join(", ", others)));

        if (!hasBoard) return lines;
        if (!onBoard) lines.Add(string.Format(Strings.StartWork_NotOnBoardLine, issue));
        else if (column.Trim().Length == 0) lines.Add(string.Format(Strings.StartWork_NoColumnLine, issue, ReadyName(profileReadyColumn)));
        else if (!BoardColumns.IsPickUp(column, profileReadyColumn)) lines.Add(string.Format(Strings.StartWork_NotReadyColumn, issue, column.Trim(), ReadyName(profileReadyColumn)));
        return lines;
    }

    /// <summary>The confirmation with the lines above its closing question, or as it is when there are none.</summary>
    public static string Confirm(string confirmation, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return confirmation;
        var text = confirmation.Replace("\r\n", "\n");
        int last = text.LastIndexOf("\n\n", StringComparison.Ordinal);
        var notes = string.Join("\n", lines);
        return last < 0 ? text + "\n\n" + notes : text[..last] + "\n\n" + notes + text[last..];
    }
}
