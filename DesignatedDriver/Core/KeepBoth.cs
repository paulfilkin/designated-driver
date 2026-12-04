namespace DesignatedDriver.Core;

/// <summary>
/// Resolves a conflicted file where both sides only added lines at the same place (issue 132): every pull request
/// adds a paragraph at the end of the design's notes, an entry under a changelog's heading or a string at the end
/// of a resource file, so after one merges the others conflict there, and the answer is always to keep both. The
/// rule reads the file in Git's diff3 form, which shows the original text between ||||||| and =======; a conflict
/// qualifies only when that original is empty, so nothing either side changed or removed is ever chosen between.
/// Main's lines come first, since main's change was merged first, then the branch's. Pure, so the self-test covers it.
/// </summary>
public static class KeepBoth
{
    private const string Ours = "<<<<<<<";
    private const string Base = "|||||||";
    private const string Middle = "=======";
    private const string Theirs = ">>>>>>>";

    private enum Part { Outside, Ours, Base, Theirs }

    /// <summary>
    /// The resolved text of a file in diff3 form whose branch side is between &lt;&lt;&lt;&lt;&lt;&lt;&lt; and |||||||
    /// and whose main side is between ======= and &gt;&gt;&gt;&gt;&gt;&gt;&gt;: each conflict replaced by main's lines then
    /// the branch's, and everything outside the conflicts unchanged, line endings included. Null when there is no
    /// conflict, when any conflict has original text, or when the markers aren't in diff3 form or don't close.
    /// </summary>
    public static string? Resolve(string diff3)
    {
        var result = new System.Text.StringBuilder(diff3.Length);
        var ours = new System.Text.StringBuilder();
        var theirs = new System.Text.StringBuilder();
        var part = Part.Outside;
        int conflicts = 0;

        foreach (var line in Lines(diff3))
        {
            var content = line.TrimEnd('\r', '\n');
            switch (part)
            {
                case Part.Outside:
                    if (IsMarker(content, Ours)) { part = Part.Ours; ours.Clear(); theirs.Clear(); }
                    else if (IsMarker(content, Base) || content == Middle || IsMarker(content, Theirs)) return null;
                    else result.Append(line);
                    break;
                case Part.Ours:
                    if (IsMarker(content, Base)) part = Part.Base;
                    else if (IsMarker(content, Ours) || content == Middle || IsMarker(content, Theirs)) return null;
                    else ours.Append(line);
                    break;
                case Part.Base:
                    // Any original line means one side changed or removed it: not a case for keeping both.
                    if (content == Middle) part = Part.Theirs;
                    else return null;
                    break;
                case Part.Theirs:
                    if (IsMarker(content, Theirs))
                    {
                        result.Append(theirs).Append(ours);
                        conflicts++;
                        part = Part.Outside;
                    }
                    else if (IsMarker(content, Ours) || IsMarker(content, Base) || content == Middle) return null;
                    else theirs.Append(line);
                    break;
            }
        }
        return part == Part.Outside && conflicts > 0 ? result.ToString() : null;
    }

    /// <summary>A marker line: the seven characters alone, or followed by a space and a label.</summary>
    private static bool IsMarker(string content, string marker)
        => content == marker || content.StartsWith(marker + " ", StringComparison.Ordinal);

    /// <summary>The text's lines, each with its own line ending, so the result keeps CRLF and LF as they were.</summary>
    private static IEnumerable<string> Lines(string text)
    {
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            yield return text[start..(i + 1)];
            start = i + 1;
        }
        if (start < text.Length) yield return text[start..];
    }
}
