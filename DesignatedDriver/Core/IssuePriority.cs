namespace DesignatedDriver.Core;

/// <summary>
/// Orders issues by the repository's priority labels, highest first, then by number (issue 97). Labels match
/// without regard to case; an issue with two priority labels ranks by the higher, and one with none comes last.
/// With no priority labels set, the order is by number alone. Pure, so the self-test covers it.
/// </summary>
public static class IssuePriority
{
    /// <summary>The position of the issue's highest priority label in the list, or the list's length when it has none.</summary>
    public static int Rank(IEnumerable<string> issueLabels, IReadOnlyList<string> priorityLabels)
    {
        var have = issueLabels.Select(l => l.Trim()).ToList();
        for (int i = 0; i < priorityLabels.Count; i++)
            if (have.Any(l => l.Equals(priorityLabels[i].Trim(), StringComparison.OrdinalIgnoreCase))) return i;
        return priorityLabels.Count;
    }

    /// <summary>The issue's highest priority label in the issue's own spelling, or empty when it has none.</summary>
    public static string Label(IEnumerable<string> issueLabels, IReadOnlyList<string> priorityLabels)
    {
        var have = issueLabels.ToList();
        foreach (var wanted in priorityLabels)
            if (have.FirstOrDefault(l => l.Trim().Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        return "";
    }

    /// <summary>The items ordered by priority, then by number.</summary>
    public static List<T> Order<T>(IEnumerable<T> items, Func<T, IEnumerable<string>> labels, Func<T, int> number, IReadOnlyList<string> priorityLabels)
        => [.. items.OrderBy(i => Rank(labels(i), priorityLabels)).ThenBy(number)];

    /// <summary>
    /// The labels from the Settings window's box, one per line: blank lines and surrounding spaces dropped, and a
    /// label given twice kept once, in its first place.
    /// </summary>
    public static List<string> Parse(string text)
        => [.. text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
}
