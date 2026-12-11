namespace DesignatedDriver.Core;

/// <summary>What one side of a conflict did to the original lines (issue 210).</summary>
public enum SideChange
{
    /// <summary>The side has the original lines as they were.</summary>
    Unchanged,
    /// <summary>There were no original lines, and the side added some.</summary>
    Added,
    /// <summary>The side rewrote the original lines.</summary>
    Changed,
    /// <summary>The side removed the original lines.</summary>
    Removed,
    /// <summary>The side still has the original lines and added lines above them.</summary>
    KeptAddedAbove,
    /// <summary>The side still has the original lines and added lines below them.</summary>
    KeptAddedBelow,
    /// <summary>The side still has the original lines and added lines above and below them.</summary>
    KeptAddedAround,
}

/// <summary>One conflict in a file: what main did and what the branch did.</summary>
public sealed record ConflictHunk(SideChange Main, SideChange Branch);

/// <summary>A conflicted file and what each side did there, in words.</summary>
public sealed record ConflictFile(string Path, string Description);

/// <summary>
/// Says in plain words what each side did in a conflict Keep both can't resolve (issue 210). It reads the file in
/// Git's diff3 form, as <see cref="KeepBoth"/> does: the branch's lines between &lt;&lt;&lt;&lt;&lt;&lt;&lt; and |||||||,
/// the original between ||||||| and =======, and main's between ======= and &gt;&gt;&gt;&gt;&gt;&gt;&gt;. Each side is
/// compared with the original: no original means added; the original still there with more lines round it means the
/// side kept the old copy and added lines, which is the case where keeping both would bring back stale text. Blank
/// lines at the edges are ignored in that comparison, since paragraphs carry them. Pure, so the self-test covers it.
/// </summary>
public static class ConflictSides
{
    private const string Ours = "<<<<<<<";
    private const string Base = "|||||||";
    private const string Middle = "=======";
    private const string Theirs = ">>>>>>>";

    private enum Part { Outside, Branch, Original, Main }

    /// <summary>Each conflict in a file in diff3 form, in order; null when there is none or the markers aren't in diff3 form or don't close.</summary>
    public static List<ConflictHunk>? Read(string diff3)
    {
        var hunks = new List<ConflictHunk>();
        var branch = new List<string>();
        var original = new List<string>();
        var main = new List<string>();
        var part = Part.Outside;

        foreach (var raw in diff3.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            switch (part)
            {
                case Part.Outside:
                    if (IsMarker(line, Ours)) { part = Part.Branch; branch.Clear(); original.Clear(); main.Clear(); }
                    else if (IsMarker(line, Base) || line == Middle || IsMarker(line, Theirs)) return null;
                    break;
                case Part.Branch:
                    if (IsMarker(line, Base)) part = Part.Original;
                    else if (IsMarker(line, Ours) || line == Middle || IsMarker(line, Theirs)) return null;
                    else branch.Add(line);
                    break;
                case Part.Original:
                    if (line == Middle) part = Part.Main;
                    else if (IsMarker(line, Ours) || IsMarker(line, Base) || IsMarker(line, Theirs)) return null;
                    else original.Add(line);
                    break;
                case Part.Main:
                    if (IsMarker(line, Theirs))
                    {
                        hunks.Add(new ConflictHunk(Classify(original, main), Classify(original, branch)));
                        part = Part.Outside;
                    }
                    else if (IsMarker(line, Ours) || IsMarker(line, Base) || line == Middle) return null;
                    else main.Add(line);
                    break;
            }
        }
        return part == Part.Outside && hunks.Count > 0 ? hunks : null;
    }

    /// <summary>What a side did to the original lines.</summary>
    public static SideChange Classify(IReadOnlyList<string> original, IReadOnlyList<string> side)
    {
        var before = Trim(original);
        var after = Trim(side);
        if (before.Count == 0) return after.Count == 0 ? SideChange.Unchanged : SideChange.Added;
        if (after.Count == 0) return SideChange.Removed;
        if (after.SequenceEqual(before, StringComparer.Ordinal)) return SideChange.Unchanged;
        for (int start = 0; start + before.Count <= after.Count; start++)
        {
            if (!after.Skip(start).Take(before.Count).SequenceEqual(before, StringComparer.Ordinal)) continue;
            bool above = start > 0;
            bool below = start + before.Count < after.Count;
            return above && below ? SideChange.KeptAddedAround : above ? SideChange.KeptAddedAbove : SideChange.KeptAddedBelow;
        }
        return SideChange.Changed;
    }

    /// <summary>
    /// One conflict in words, main's side first, for example "main changed these lines; your branch still has the old
    /// copy and added lines above it". Where one side changed or removed the lines and the other kept the old copy
    /// and added lines, a sentence says which parts to keep.
    /// </summary>
    public static string Describe(ConflictHunk hunk, string defaultBranch)
    {
        var yours = Resources.Strings.Conflict_YourBranch;
        if (hunk.Main == SideChange.Added && hunk.Branch == SideChange.Added)
            return string.Format(Resources.Strings.Conflict_BothAdded, defaultBranch, yours);
        var text = Side(hunk.Main, defaultBranch) + "; " + Side(hunk.Branch, yours);
        if (IsRewrite(hunk.Main) && IsKept(hunk.Branch)) text += ". " + string.Format(Resources.Strings.Conflict_KeepNewAndAdded, defaultBranch, yours);
        else if (IsRewrite(hunk.Branch) && IsKept(hunk.Main)) text += ". " + string.Format(Resources.Strings.Conflict_KeepNewAndAdded, yours, defaultBranch);
        return text;
    }

    /// <summary>
    /// A file's conflicts in words: each different description once, in the order met, with how many places when
    /// there are several. Null when the text isn't in diff3 form.
    /// </summary>
    public static string? DescribeFile(string diff3, string defaultBranch)
    {
        if (Read(diff3) is not { } hunks) return null;
        var lines = hunks.Select(h => Describe(h, defaultBranch)).Distinct(StringComparer.Ordinal).ToList();
        var text = string.Join(". ", lines) + ".";
        return hunks.Count > 1 ? string.Format(Resources.Strings.Conflict_Places, hunks.Count, text) : text;
    }

    /// <summary>
    /// A conflicted file Git holds without all three versions, in words from its two-letter status: added by both, or
    /// deleted on one side and changed on the other. The branch is ours and main theirs, as in a merge of main into it.
    /// </summary>
    public static string DescribeStatus(string code, string defaultBranch)
    {
        var yours = Resources.Strings.Conflict_YourBranch;
        return code switch
        {
            "AA" => string.Format(Resources.Strings.Conflict_BothAddedFile, defaultBranch, yours),
            "UD" => string.Format(Resources.Strings.Conflict_ChangedDeleted, yours, defaultBranch),
            "DU" => string.Format(Resources.Strings.Conflict_ChangedDeleted, defaultBranch, yours),
            _ => Resources.Strings.Conflict_Other,
        };
    }

    private static bool IsRewrite(SideChange c) => c is SideChange.Changed or SideChange.Removed;

    private static bool IsKept(SideChange c) => c is SideChange.KeptAddedAbove or SideChange.KeptAddedBelow or SideChange.KeptAddedAround;

    private static string Side(SideChange change, string side) => change switch
    {
        SideChange.Added => string.Format(Resources.Strings.Conflict_Added, side),
        SideChange.Changed => string.Format(Resources.Strings.Conflict_Changed, side),
        SideChange.Removed => string.Format(Resources.Strings.Conflict_Removed, side),
        SideChange.KeptAddedAbove => string.Format(Resources.Strings.Conflict_KeptAbove, side),
        SideChange.KeptAddedBelow => string.Format(Resources.Strings.Conflict_KeptBelow, side),
        SideChange.KeptAddedAround => string.Format(Resources.Strings.Conflict_KeptAround, side),
        _ => string.Format(Resources.Strings.Conflict_Unchanged, side),
    };

    /// <summary>A marker line: the seven characters alone, or followed by a space and a label.</summary>
    private static bool IsMarker(string line, string marker)
        => line == marker || line.StartsWith(marker + " ", StringComparison.Ordinal);

    /// <summary>The lines without blank lines at either edge.</summary>
    private static List<string> Trim(IReadOnlyList<string> lines)
    {
        int start = 0, end = lines.Count;
        while (start < end && lines[start].Trim().Length == 0) start++;
        while (end > start && lines[end - 1].Trim().Length == 0) end--;
        return lines.Skip(start).Take(end - start).ToList();
    }
}
