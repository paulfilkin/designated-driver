using DesignatedDriver.Core;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Start work's lines about the picked issue (issue 170): assigned to someone else, and not in the column for
/// issues ready to pick up.
/// </summary>
public static partial class SelfTestRunner
{
    private static void StartNotesChecks(Action<bool, string> check)
    {
        static List<string> Lines(string[] assignees, string login = "paulfilkin", bool hasBoard = true, bool onBoard = true, string column = "Todo", string profile = "")
            => StartNotes.Lines(7, assignees, login, hasBoard, onBoard, column, profile);

        check(Lines([]).Count == 0, "Start notes: an unassigned issue in the ready column gets no line");
        check(Lines(["alice"]).SequenceEqual([string.Format(Strings.StartWork_AssignedElsewhere, 7, "alice")]),
            "Start notes: an issue assigned to someone else says who has it");
        check(Lines(["alice", "Paulfilkin", "bob"]).SequenceEqual([string.Format(Strings.StartWork_AssignedElsewhere, 7, "alice, bob")]),
            "Start notes: with several assignees the line names the others, and not you, whatever the case of your login");
        check(Lines(["alice"], login: "").SequenceEqual([string.Format(Strings.StartWork_AssignedElsewhere, 7, "alice")])
            && Lines(["paulfilkin"], login: "", column: "Backlog").Count == 2,
            "Start notes: with your login unknown every assignee is named, and nothing is taken to be yours");

        check(Lines([], column: "Backlog").SequenceEqual([string.Format(Strings.StartWork_NotReadyColumn, 7, "Backlog", Strings.StartWork_ReadyColumns)])
            && Lines([], column: "In Progress").Count == 1 && Lines([], column: "In review").Count == 1,
            "Start notes: an issue outside the ready column says which column it is in");
        check(Lines([], column: "ready").Count == 0 && Lines([], column: "todo").Count == 0,
            "Start notes: Todo and Ready are both the ready column, without regard to case");
        check(Lines([], column: "Todo", profile: "Up next").SequenceEqual([string.Format(Strings.StartWork_NotReadyColumn, 7, "Todo", "Up next")])
            && Lines([], column: "up next", profile: "Up next").Count == 0,
            "Start notes: a repository that names its own ready column is held to that one");
        check(Lines([], onBoard: false, column: "").SequenceEqual([string.Format(Strings.StartWork_NotOnBoardLine, 7)]),
            "Start notes: an issue that isn't on the board says so");
        check(Lines([], column: "").SequenceEqual([string.Format(Strings.StartWork_NoColumnLine, 7, Strings.StartWork_ReadyColumns)]),
            "Start notes: a card with no column says so");
        check(Lines([], hasBoard: false, onBoard: false, column: "").Count == 0 && Lines(["alice"], hasBoard: false, onBoard: false, column: "").Count == 1,
            "Start notes: with no board, or one that couldn't be read, nothing is said about the column");

        check(Lines(["alice"], column: "In Progress").Count == 2, "Start notes: an issue someone else has in another column gets both lines");
        check(Lines(["paulfilkin"], column: "In Progress").Count == 0 && Lines(["PaulFilkin"], onBoard: false, column: "").Count == 0,
            "Start notes: an issue assigned only to you gets neither line");

        check(StartNotes.OnlyMine(["paulfilkin"], "PAULFILKIN") && !StartNotes.OnlyMine([], "paulfilkin") && !StartNotes.OnlyMine(["paulfilkin", "alice"], "paulfilkin") && !StartNotes.OnlyMine(["paulfilkin"], ""),
            "Start notes: only yours means assigned, to you alone, with your login known");
        check(Strings.StartWork_ReadyColumns.Contains(ConventionBoard.ReadyColumns[0], StringComparison.Ordinal) && Strings.StartWork_ReadyColumns.Contains(ConventionBoard.ReadyColumns[1], StringComparison.Ordinal)
            && StartNotes.ReadyName("") == Strings.StartWork_ReadyColumns && StartNotes.ReadyName(" Up next ") == "Up next",
            "Start notes: the ready column is named as the profile's, else as the convention's two");

        var confirmation = string.Format(Strings.StartWork_Confirm, "main", 7, "fix/7-login").Replace("\r\n", "\n");
        var both = Lines(["alice"], column: "Backlog");
        var asked = StartNotes.Confirm(confirmation, both);
        check(StartNotes.Confirm(confirmation, []) == confirmation, "Start notes: the confirmation is unchanged when there is nothing to say");
        check(asked.StartsWith(confirmation[..confirmation.LastIndexOf("\n\n", StringComparison.Ordinal)], StringComparison.Ordinal)
            && asked.Contains("\n\n" + both[0] + "\n" + both[1] + "\n\n", StringComparison.Ordinal)
            && asked.EndsWith(confirmation[(confirmation.LastIndexOf("\n\n", StringComparison.Ordinal) + 2)..], StringComparison.Ordinal)
            && asked.IndexOf(both[0], StringComparison.Ordinal) > asked.IndexOf("4.", StringComparison.Ordinal),
            "Start notes: the confirmation carries the lines after its four steps and above its closing question");
    }
}
