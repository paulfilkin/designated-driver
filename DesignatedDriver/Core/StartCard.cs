using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>What happened to the issue's card when Start work ran (issue 169).</summary>
public enum CardMove { NoBoard, Moved, NoColumn, NotOnBoard, Refused }

/// <summary>
/// Start work's card (issue 169). A card that can't be moved doesn't stop the branch being made: the move reports
/// what happened (GitHubService.MoveCardForStartAsync), and the message at the end of Start says when the card
/// wasn't moved and why. Pure, so the self-test covers it.
/// </summary>
public static class StartCard
{
    /// <summary>
    /// Why the card wasn't moved: the board has no such column, the issue isn't on the board, or GitHub refused the
    /// move, with the command's error. Empty when it was moved, or the repository has no board to move it on.
    /// </summary>
    public static string Note(CardMove move, int issue, string column, string error) => move switch
    {
        CardMove.NoColumn => string.Format(Strings.StartWork_NoInProgressColumn, column),
        CardMove.NotOnBoard => string.Format(Strings.StartWork_IssueNotOnBoard, issue),
        CardMove.Refused => string.Format(Strings.StartWork_CardRefused, issue, column, error.Trim()),
        _ => "",
    };

    /// <summary>The message at the end of Start: the branch and the issue, then the card's note when it wasn't moved.</summary>
    public static string Done(string branch, int issue, string cardNote)
    {
        var done = string.Format(Strings.StartWork_Done, branch, issue);
        return cardNote.Length == 0 ? done : done + "\n\n" + cardNote;
    }
}
