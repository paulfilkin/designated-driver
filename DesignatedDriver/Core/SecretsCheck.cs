namespace DesignatedDriver.Core;

/// <summary>
/// The files a repository lets CI's committed-secrets check allow (issue 94), such as a strong-name key that must stay
/// stable. Exact paths only, so the exemption can't quietly widen; every other match still fails. Kept in the
/// manifest's answers and rendered into ci.yml. Pure, so the self-test covers it.
/// </summary>
public static class SecretsCheck
{
    private static readonly char[] Wildcards = ['*', '?', '['];

    /// <summary>
    /// The paths from the wizard's box, one per line: backslashes made forward slashes, a leading ./ or / dropped,
    /// blanks and repeats dropped; and the lines refused because they hold a wildcard.
    /// </summary>
    public static (List<string> Paths, List<string> Refused) Parse(string text)
    {
        var paths = new List<string>();
        var refused = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.IndexOfAny(Wildcards) >= 0) { refused.Add(line); continue; }
            var path = line.Replace('\\', '/');
            while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            path = path.TrimStart('/');
            if (path.Length > 0 && !paths.Contains(path, StringComparer.Ordinal)) paths.Add(path);
        }
        return (paths, refused);
    }

    /// <summary>
    /// What follows the check's "$bad = git ls-files ..." line in ci.yml: nothing when no file is allowed, so the
    /// workflow is as it always was; else the allowed paths, single-quoted with a quote doubled, and a filter that
    /// drops them from what the check found.
    /// </summary>
    public static string AllowLines(IReadOnlyList<string> allowed)
    {
        if (allowed.Count == 0) return "";
        var list = string.Join(", ", allowed.Select(p => "'" + p.Replace("'", "''") + "'"));
        return $"\n          $allowed = @({list})\n          $bad = @($bad | Where-Object {{ $allowed -notcontains $_ }})";
    }
}
