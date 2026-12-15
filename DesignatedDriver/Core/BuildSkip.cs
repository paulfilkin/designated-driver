using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DesignatedDriver.Core;

/// <summary>
/// Changes that don't need a build (issue 221). A pull request, or a push to the default branch, whose changed files
/// are all inside these paths skips the build and the tests in CI, while the job still runs and reports the required
/// check. Kept in the manifest's answers, edited in the set-up wizard, and rendered into ci.yml. A manifest without the
/// list gets the convention's; an empty list turns skipping off and leaves ci.yml as it always was. Pure, so the
/// self-test covers it.
/// </summary>
public static class BuildSkip
{
    /// <summary>The convention's list, from the standard layout: the documents, the Markdown at the root, the licence and the issue and pull request templates.</summary>
    public static readonly IReadOnlyList<string> ConventionPaths = ["Docs/**", "*.md", "LICENSE", ".github/ISSUE_TEMPLATE/**", ".github/pull_request_template.md"];

    /// <summary>Workflow files a pattern is tried against: a pattern that matches any of them is refused, since a workflow change always needs a run.</summary>
    private static readonly string[] WorkflowSamples =
        [".github/workflows/ci.yml", ".github/workflows/guard.yml", ".github/workflows/release.yml", ".github/workflows/codeql.yml", ".github/workflows/board.yml", ".github/workflows/x.yaml", ".github/workflows/x/y.yml"];

    /// <summary>The id of the CI step that decides, and the condition the build's steps run on.</summary>
    public const string StepId = "changes";
    public const string BuildCondition = "steps.changes.outputs.build == 'true'";

    /// <summary>
    /// The patterns from the wizard's box, one per line: backslashes made forward slashes, a leading ./ or / dropped,
    /// a folder ending in / taken as everything in it, blanks and repeats dropped; and the lines refused because they
    /// would cover the workflows.
    /// </summary>
    public static (List<string> Paths, List<string> Refused) Parse(string text)
    {
        var paths = new List<string>();
        var refused = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var path = line.Replace('\\', '/');
            while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            path = path.TrimStart('/');
            if (path.EndsWith('/')) path += "**";
            if (path.Length == 0) continue;
            if (CoversWorkflows(path)) { refused.Add(line); continue; }
            if (!paths.Contains(path, StringComparer.Ordinal)) paths.Add(path);
        }
        return (paths, refused);
    }

    /// <summary>True when the pattern names the workflows folder or matches a file in it.</summary>
    public static bool CoversWorkflows(string pattern)
    {
        if (pattern.StartsWith(".github/workflows", StringComparison.OrdinalIgnoreCase)) return true;
        var regex = new Regex(ToRegex(pattern), RegexOptions.CultureInvariant);
        return WorkflowSamples.Any(regex.IsMatch);
    }

    /// <summary>
    /// The regular expression for a pattern, matched against a whole path from the repository's root, with capitals
    /// as Git has them: <c>**/</c> is any folders or none, <c>**</c> anything, <c>*</c> anything within one folder and
    /// <c>?</c> one character other than /. Everything else is literal.
    /// </summary>
    public static string ToRegex(string pattern)
    {
        var sb = new StringBuilder("^");
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                if (i + 2 < pattern.Length && pattern[i + 2] == '/') { sb.Append("(?:.*/)?"); i += 2; }
                else { sb.Append(".*"); i += 1; }
            }
            else if (c == '*') sb.Append("[^/]*");
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(Regex.Escape(c.ToString()));
        }
        return sb.Append('$').ToString();
    }

    /// <summary>True when a path from the repository's root is inside one of the patterns.</summary>
    public static bool Matches(string path, IReadOnlyList<string> patterns)
        => patterns.Any(p => Regex.IsMatch(path, ToRegex(p), RegexOptions.CultureInvariant));

    /// <summary>What follows actions/checkout in ci.yml: the commit before, for the pull request's base. Nothing when skipping is off.</summary>
    public static string CheckoutLines(IReadOnlyList<string> patterns)
        => patterns.Count == 0 ? "" : "\n        with:\n          fetch-depth: 2";

    /// <summary>
    /// The CI step that decides whether the build runs, followed by a blank line; nothing when skipping is off. It
    /// lists the changed files against the pull request's base (the merge commit's first parent) or, for a push, the
    /// commit before the push, and sets build=false only when every changed file is inside a pattern. A run started
    /// by hand, a push with nothing to compare against, a failed read or an empty list builds in full.
    /// </summary>
    public static string StepLines(IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0) return "";
        var list = string.Join(", ", patterns.Select(p => "'" + ToRegex(p).Replace("'", "''") + "'"));
        return
            $"      - name: Find whether the changes need a build\n" +
            $"        id: {StepId}\n" +
            "        shell: pwsh\n" +
            "        run: |\n" +
            "          # Changes only inside these paths don't need a build. The list is kept in .github/designated-driver.json.\n" +
            $"          $noBuild = @({list})\n" +
            "          $base = $null\n" +
            "          if ($env:GITHUB_EVENT_NAME -eq 'pull_request') { $base = 'HEAD^1' }\n" +
            "          elseif ($env:GITHUB_EVENT_NAME -eq 'push') {\n" +
            "            $before = (Get-Content -Raw $env:GITHUB_EVENT_PATH | ConvertFrom-Json).before\n" +
            "            if ($before -and $before -notmatch '^0+$') {\n" +
            "              git fetch --quiet --depth=1 origin $before\n" +
            "              if ($LASTEXITCODE -eq 0) { $base = $before }\n" +
            "            }\n" +
            "          }\n" +
            "          $build = 'true'\n" +
            "          if ($base) {\n" +
            "            $changed = @(git -c core.quotePath=false diff --name-only $base HEAD)\n" +
            "            if ($LASTEXITCODE -eq 0 -and $changed.Count -gt 0) {\n" +
            "              $needs = @($changed | Where-Object { $path = $_; -not @($noBuild | Where-Object { $path -cmatch $_ }) })\n" +
            "              if ($needs.Count -eq 0) { $build = 'false' }\n" +
            "            }\n" +
            "          }\n" +
            "          \"build=$build\" >> $env:GITHUB_OUTPUT\n" +
            "          if ($build -eq 'true') { Write-Host 'The changes need a build.' } else { Write-Host \"Only changes that don't need a build, so the build is skipped.\" }\n" +
            "\n";
    }

    /// <summary>
    /// What follows the required check's build line in CONTRIBUTING.md (issue 232): a bullet naming the patterns and
    /// saying which pull requests pass without a build. Nothing when skipping is off, so the file is as it always was.
    /// The convention's files are English, so the list is joined here rather than from the app's strings.
    /// </summary>
    public static string ContributingLine(IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0) return "";
        var quoted = patterns.Select(p => "`" + p + "`").ToList();
        var list = quoted.Count == 1 ? quoted[0] : string.Join(", ", quoted.Take(quoted.Count - 1)) + " or " + quoted[^1];
        return $"\n- It skips the build and the tests when every file the pull request changes is inside {list}.  "
            + "The check for data and keys still runs, and the check passes, so a change to the documents doesn't wait for a build.  "
            + "`*` matches within a folder and `**` across folders; the list is kept in `.github/designated-driver.json`.";
    }

    /// <summary>
    /// What follows the pull request trigger's branches line in codeql.yml (issue 234): a paths-ignore filter with the
    /// patterns, so a pull request that changes only files inside them doesn't start the analysis. Nothing when
    /// skipping is off, so the file is as it always was. The push and schedule triggers are left unfiltered, so every
    /// commit on the default branch keeps an analysis for pull requests to be compared with.
    /// </summary>
    public static string CodeQlPathsIgnore(IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0) return "";
        var sb = new StringBuilder("\n    # Changes only inside these paths don't start the analysis. The list is kept in .github/designated-driver.json.\n    paths-ignore:");
        foreach (var p in patterns) sb.Append("\n      - '").Append(ToGitHubFilter(p).Replace("'", "''")).Append('\'');
        return sb.ToString();
    }

    /// <summary>
    /// A pattern as GitHub's path filters read it. *, ** and ? mean the same there; [, ], + and a leading ! are
    /// special there but literal here, so they are escaped with a backslash and both workflows agree on what a pattern
    /// covers.
    /// </summary>
    public static string ToGitHubFilter(string pattern)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c is '[' or ']' or '+' || (c == '!' && i == 0)) sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The language's build steps, each made to run only when the changes need a build; unchanged when skipping is off.</summary>
    public static string GuardSteps(string steps, IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0) return steps;
        return Regex.Replace(steps, @"(?m)^(      - name: [^\n]*)$", $"$1\n        if: {BuildCondition}");
    }

    /// <summary>
    /// The items a .NET project file (or a .props or .targets file) includes from inside the patterns, as
    /// "project: item": a change to one of them would skip a build that needs it. Items with MSBuild properties or
    /// item references are skipped, wildcards are tried as one file, and a path that leaves the repository is
    /// ignored. A file that isn't XML gives nothing.
    /// </summary>
    public static List<string> ProjectUses(string projectPath, string projectXml, IReadOnlyList<string> patterns)
    {
        var found = new List<string>();
        if (patterns.Count == 0) return found;
        XDocument doc;
        try { doc = XDocument.Parse(projectXml); }
        catch (XmlException) { return found; }
        var project = projectPath.Replace('\\', '/');
        var folder = project.Contains('/') ? project[..project.LastIndexOf('/')] : "";
        foreach (var attribute in doc.Descendants().Attributes().Where(a => a.Name.LocalName is "Include" or "Update"))
        {
            foreach (var raw in attribute.Value.Split(';'))
            {
                var item = raw.Trim();
                if (item.Length == 0 || item.Contains("$(", StringComparison.Ordinal) || item.Contains("@(", StringComparison.Ordinal) || item.Contains("%(", StringComparison.Ordinal)) continue;
                var path = FromRoot(folder, item.Replace('\\', '/'));
                if (path is null) continue;
                var sample = path.Replace("**", "x").Replace('*', 'x').Replace('?', 'x');
                var entry = $"{project}: {item}";
                if (Matches(sample, patterns) && !found.Contains(entry, StringComparer.Ordinal)) found.Add(entry);
            }
        }
        return found;
    }

    /// <summary>A path relative to a folder, from the repository's root; null when it leaves the repository or is rooted.</summary>
    private static string? FromRoot(string folder, string relative)
    {
        if (relative.StartsWith('/') || (relative.Length > 1 && relative[1] == ':')) return null;
        var parts = new List<string>(folder.Length > 0 ? folder.Split('/') : []);
        foreach (var part in relative.Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return string.Join('/', parts);
    }

    /// <summary>The project files a .NET project's build reads, from a list of the repository's files.</summary>
    public static bool IsProjectFile(string path)
        => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)
           || path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
           || path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase);
}
