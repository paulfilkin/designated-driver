using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>Whether Fix a problem's "Changes made on main" card applies, and why not when it doesn't (issue 157).</summary>
public enum MoveState { Applies, NotOnMain, Merging, NothingToMove }

/// <summary>
/// Fix a problem's "Changes made on main" card (issue 157): it moves uncommitted changes, commits that origin/main
/// lacks, or both, to a new branch. When commits move, local main is put back to match origin/main afterwards, so
/// Tidy up's pull still fast-forwards once the pull request is merged. Pure, so the self-test covers it.
/// </summary>
public static class MoveFromMain
{
    /// <summary>How many commit subjects the card and its confirmation list before "and N more".</summary>
    public const int ListedCommits = 10;

    /// <summary>
    /// The card applies on the default branch when there are uncommitted changes, commits origin/main lacks, or
    /// both; never during a merge or with files in conflict, which the Conflict card deals with first.
    /// </summary>
    public static MoveState State(bool onMain, bool merging, bool hasConflicts, bool hasChanges, int ahead)
        => !onMain ? MoveState.NotOnMain
         : merging || hasConflicts ? MoveState.Merging
         : hasChanges || ahead > 0 ? MoveState.Applies
         : MoveState.NothingToMove;

    /// <summary>Local main goes back to origin/main only when commits moved; uncommitted changes alone leave main as it was.</summary>
    public static bool ResetsMain(int commits) => commits > 0;

    /// <summary>The commit subjects, oldest first, one to a line, the rest counted after the first ten.</summary>
    public static string Listed(IReadOnlyList<string> subjects)
    {
        var lines = subjects.Take(ListedCommits).Select(s => "• " + s).ToList();
        if (subjects.Count > ListedCommits) lines.Add(string.Format(Strings.Save_AndMore, subjects.Count - ListedCommits));
        return string.Join("\n", lines);
    }

    /// <summary>What the card says will move: the changed files, then the commits with their subjects.</summary>
    public static string What(int files, IReadOnlyList<string> commits, string defaultBranch)
    {
        var parts = new List<string>();
        if (files > 0) parts.Add(string.Format(Strings.Fix_MoveFiles, files));
        if (commits.Count > 0) parts.Add(string.Format(Strings.Fix_MoveCommits, commits.Count, defaultBranch) + "\n" + Listed(commits));
        return string.Join("\n", parts);
    }

    /// <summary>The confirmation: the new branch, the commits by subject and the changed files, and main going back to origin/main.</summary>
    public static string Confirm(string branch, int files, IReadOnlyList<string> commits, string defaultBranch)
    {
        if (commits.Count == 0) return string.Format(Strings.Fix_ConfirmMove, branch, files);
        var text = string.Format(Strings.Fix_ConfirmMoveCommits, branch, commits.Count, Listed(commits), defaultBranch);
        return files > 0 ? text + "\n\n" + string.Format(Strings.Fix_ConfirmMoveFilesToo, files) : text;
    }

    /// <summary>What is announced afterwards.</summary>
    public static string Done(string branch, int commits, string defaultBranch)
        => commits > 0 ? string.Format(Strings.Fix_DidMoveCommits, branch, defaultBranch) : string.Format(Strings.Fix_DidMove, branch);
}
