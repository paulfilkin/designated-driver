using System.Globalization;
using System.Text.RegularExpressions;

namespace DesignatedDriver.Core;

/// <summary>
/// What CI needs for a PHP / WordPress repository (issue 235): the PHP version, the folders with a composer.json, and
/// the wizard's default commands. Works from the file list and the heads the scan read, so the self-test can run it.
/// </summary>
public static partial class PhpProject
{
    /// <summary>The version CI sets up when nothing in the repository names one.</summary>
    public const string DefaultVersion = "8.2";

    /// <summary>Lints every PHP file outside other people's code; -r so an empty list doesn't run php -l with no file.</summary>
    public const string BuildCommand = "find . -name '*.php' -not -path '*/vendor/*' -not -path '*/node_modules/*' -print0 | xargs -0 -r -n1 php -l";

    /// <summary>The folders with a tracked composer.json, outside vendor and node_modules, "." for the root, shallowest first.</summary>
    public static IReadOnlyList<string> ComposerFolders(IEnumerable<string> repositoryPaths)
        => repositoryPaths
            .Select(Normalise)
            .Where(p => NameOf(p).Equals("composer.json", StringComparison.OrdinalIgnoreCase) && !IsDependency(p))
            .Select(FolderOf)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f == "." ? 0 : f.Count(c => c == '/') + 1)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// The PHP version CI sets up (decisions 8 and 14 on issue 235): the lowest version in require.php of the plugin
    /// folder's composer.json, else of the shallowest one; then Requires PHP in the plugin or theme header; then
    /// phpVersion in .wp-env.json; then DefaultVersion. A file whose head wasn't read says nothing.
    /// </summary>
    public static string Version(IEnumerable<string> repositoryPaths, IReadOnlyDictionary<string, string>? heads, string pluginFolder)
    {
        if (heads is not { Count: > 0 }) return DefaultVersion;
        var paths = repositoryPaths.Select(Normalise).ToList();
        string? Head(string path) => heads.TryGetValue(path, out var text) ? text : null;

        var folder = Normalise(pluginFolder);
        if (folder.Length == 0) folder = WordPressProject.Find(paths, heads)?.Folder ?? "";

        var composerFolders = ComposerFolders(paths);
        var composerFolder = composerFolders.FirstOrDefault(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase)) ?? composerFolders.FirstOrDefault();
        if (composerFolder is not null && Head(Join(composerFolder, "composer.json")) is { } composer && LowestRequiredPhp(composer) is { } required) return required;

        if (folder.Length > 0)
        {
            foreach (var path in paths.Where(p => FolderOf(p).Equals(folder, StringComparison.OrdinalIgnoreCase) && (p.EndsWith(".php", StringComparison.OrdinalIgnoreCase) || NameOf(p).Equals("style.css", StringComparison.OrdinalIgnoreCase))).Order(StringComparer.OrdinalIgnoreCase))
                if (Head(path) is { } text && RequiresPhp().Match(text) is { Success: true } header) return MajorMinor(header);
        }

        var wpEnv = paths.Where(p => NameOf(p).Equals(".wp-env.json", StringComparison.OrdinalIgnoreCase) && !IsDependency(p)).OrderBy(p => p.Count(c => c == '/')).FirstOrDefault();
        if (wpEnv is not null && Head(wpEnv) is { } env && WpEnvPhp().Match(env) is { Success: true } php) return MajorMinor(php);

        return DefaultVersion;
    }

    /// <summary>The lowest version named in composer.json's require.php, such as 7.4 from "^7.4 || ^8.0"; null when it names none.</summary>
    public static string? LowestRequiredPhp(string composerJson)
    {
        var constraint = RequirePhp().Match(composerJson);
        if (!constraint.Success) return null;
        return VersionNumber().Matches(constraint.Groups[1].Value)
            .Select(m => (Major: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Minor: m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0))
            .OrderBy(v => v.Major).ThenBy(v => v.Minor)
            .Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Major}.{v.Minor}"))
            .FirstOrDefault();
    }

    /// <summary>
    /// The default test command (decision 16 on issue 235): Composer's test script in the shallowest composer.json,
    /// when that file has one; empty otherwise, so CI has no test step.
    /// </summary>
    public static string TestCommand(IEnumerable<string> repositoryPaths, IReadOnlyDictionary<string, string>? heads)
    {
        var folder = ComposerFolders(repositoryPaths).FirstOrDefault();
        if (folder is null || heads is null || !heads.TryGetValue(Join(folder, "composer.json"), out var composer) || !TestScript().IsMatch(composer)) return "";
        return folder == "." ? "composer test" : $"composer --working-dir={Quoted(folder)} test";
    }

    /// <summary>One CI step per folder with a composer.json, in the shape ci-steps.yml expects; nothing when there is none.</summary>
    public static string InstallSteps(IEnumerable<string> repositoryPaths)
    {
        var steps = ComposerFolders(repositoryPaths).Select(f => f == "."
            ? "\n      - name: Install Composer packages\n        run: composer install --no-interaction --no-progress\n"
            : $"\n      - name: Install Composer packages ({f})\n        run: composer install --no-interaction --no-progress --working-dir={Quoted(f)}\n");
        return string.Concat(steps);
    }

    /// <summary>"8" and "1" as 8.1 from a match's two groups; a missing minor is 0.</summary>
    private static string MajorMinor(Match m) => $"{m.Groups[1].Value}.{(m.Groups[2].Success ? m.Groups[2].Value : "0")}";

    private static string Quoted(string folder) => folder.Contains(' ', StringComparison.Ordinal) ? $"\"{folder}\"" : folder;

    private static string Normalise(string path) => path.Replace('\\', '/').Trim().Trim('/');

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static string FolderOf(string path) => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : ".";

    private static string Join(string folder, string name) => folder == "." ? name : $"{folder}/{name}";

    private static bool IsDependency(string path)
        => path.Split('/').SkipLast(1).Any(s => s.Equals("vendor", StringComparison.OrdinalIgnoreCase) || s.Equals("node_modules", StringComparison.OrdinalIgnoreCase));

    // "require": { ... "php": ">=7.4" ... }; "require-dev" doesn't match, since its key goes on past "require".
    [GeneratedRegex(@"""require""\s*:\s*\{[^}]*?""php""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex RequirePhp();

    [GeneratedRegex(@"(\d+)(?:\.(\d+))?")]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"^(?:[ \t]*<\?php)?[ \t/*#@]*Requires PHP:[ \t]*(\d+)(?:\.(\d+))?", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex RequiresPhp();

    [GeneratedRegex(@"""phpVersion""\s*:\s*""(\d+)(?:\.(\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex WpEnvPhp();

    [GeneratedRegex(@"""scripts""\s*:\s*\{[^}]*?""test""\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex TestScript();
}
