namespace DesignatedDriver.Core;

/// <summary>
/// The Repositories screen's filter: text matched against owner, name and folder without regard to case, and a
/// starred-only switch judged against the starred set read from GitHub; and the order repositories are listed in.
/// Pure, so the self-test covers it.
/// </summary>
public static class RepositoryFilter
{
    /// <summary>True when the text is empty or every word of it appears in the owner, the name or the folder.</summary>
    public static bool MatchesText(RepositorySettings repo, string text)
        => MatchesWords(repo.OwnerAndName + " " + repo.Folder, text);

    /// <summary>
    /// The matching rule every filter box uses: true when the text is empty or every word of it appears in the
    /// haystack, without regard to case. Triage's filter uses it too (issue 202).
    /// </summary>
    public static bool MatchesWords(string haystack, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 0 || words.All(w => haystack.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the repository is in the starred set; the set holds owner/name as GitHub gives it.</summary>
    public static bool IsStarred(RepositorySettings repo, IReadOnlySet<string> starred)
        => repo.OwnerAndName.Length > 0 && starred.Contains(repo.OwnerAndName);

    public static bool Matches(RepositorySettings repo, string text, bool starredOnly, IReadOnlySet<string> starred)
        => MatchesText(repo, text) && (!starredOnly || IsStarred(repo, starred));

    /// <summary>A set for the starred names that ignores case, as GitHub does for owner and name.</summary>
    public static HashSet<string> StarredSet(IEnumerable<string> names) => new(names, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The repositories as the header's dropdown and the Repositories screen list them (issue 104): by owner, then by
    /// name, without regard to case. Only the order shown; the settings keep the order they were added in.
    /// </summary>
    public static List<RepositorySettings> InOrder(IEnumerable<RepositorySettings> repositories)
        => [.. repositories.OrderBy(r => r.Owner, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
}
