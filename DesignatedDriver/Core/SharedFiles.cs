namespace DesignatedDriver.Core;

/// <summary>
/// One set of changes on Status (issue 99): an open pull request with its author, or the user's current branch before
/// it has a pull request (no number), and the files it changes.
/// </summary>
public sealed record ChangeSet(int? PullRequest, string Author, string Branch, IReadOnlyCollection<string> Files);

/// <summary>Another set of changes that touches some of the same files, and which files.</summary>
public sealed record SharedWith(int? PullRequest, string Author, string Branch, IReadOnlyList<string> Files);

/// <summary>
/// Which open pull requests change the same files (issue 99), so people can agree an order before the second one
/// conflicts. A shared file doesn't always mean a conflict; it means one may come. Paths are compared exactly, as
/// git gives them. Pure, so the self-test covers it.
/// </summary>
public static class SharedFiles
{
    /// <summary>For each set, in the order given, the others it shares files with, in the order given, each with the shared files sorted.</summary>
    public static List<List<SharedWith>> Find(IReadOnlyList<ChangeSet> sets)
    {
        var result = new List<List<SharedWith>>();
        for (int i = 0; i < sets.Count; i++)
        {
            var mine = sets[i].Files.ToHashSet(StringComparer.Ordinal);
            var with = new List<SharedWith>();
            for (int j = 0; j < sets.Count; j++)
            {
                if (i == j) continue;
                var shared = sets[j].Files.Where(mine.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                if (shared.Count > 0) with.Add(new SharedWith(sets[j].PullRequest, sets[j].Author, sets[j].Branch, shared));
            }
            result.Add(with);
        }
        return result;
    }

    /// <summary>The files a note names, at most this many, and how many more there are.</summary>
    public static (IReadOnlyList<string> Shown, int More) Shorten(IReadOnlyList<string> files, int max = 3)
        => files.Count <= max ? (files, 0) : (files.Take(max).ToList(), files.Count - max);
}
