using System.Text.RegularExpressions;

namespace DesignatedDriver.Core;

/// <summary>What a WordPress folder holds: a plugin, a theme, or WordPress with no folder known (a .wp-env.json alone).</summary>
public enum WordPressKind { Plugin, Theme, Unknown }

/// <summary>
/// A WordPress plugin or theme found near the repository's root (issue 235). Folder is "." for the root and a path with
/// forward slashes otherwise; empty when only a .wp-env.json says the repository is WordPress. Evidence is the file
/// that said so.
/// </summary>
public sealed partial record WordPressProject(WordPressKind Kind, string Folder, string Evidence)
{
    /// <summary>How much of a file the scan reads: WordPress looks for a plugin's header in the first 8 KB.</summary>
    public const int HeadLength = 8192;

    /// <summary>The most .php files the scan reads; composer.json, style.css and .wp-env.json are read whatever the count.</summary>
    public const int MaxPhpHeads = 100;

    /// <summary>
    /// The files the scan reads the start of, up to two folders deep and shallowest first: every composer.json,
    /// style.css and .wp-env.json, and .php files up to MaxPhpHeads. Nothing under vendor or node_modules, which hold
    /// other people's code.
    /// </summary>
    public static IReadOnlyList<string> HeadsWanted(IEnumerable<string> repositoryPaths)
    {
        var near = Near(repositoryPaths).Where(p => !IsDependency(p)).ToList();
        var manifests = near.Where(p => IsNamed(p, "composer.json") || IsNamed(p, "style.css") || IsNamed(p, ".wp-env.json"));
        var php = near.Where(p => p.EndsWith(".php", StringComparison.OrdinalIgnoreCase)).Take(MaxPhpHeads);
        return [.. manifests.Concat(php)];
    }

    /// <summary>
    /// The plugin or theme near the root, in this order: a .php file with a Plugin Name header, a style.css with a Theme
    /// Name, a composer.json of type wordpress-plugin or wordpress-theme, then a .wp-env.json. The first three need the
    /// file's start in heads; without heads only a .wp-env.json is found.
    /// </summary>
    public static WordPressProject? Find(IEnumerable<string> repositoryPaths, IReadOnlyDictionary<string, string>? heads)
    {
        var near = Near(repositoryPaths).Where(p => !IsDependency(p)).ToList();
        if (heads is { Count: > 0 })
        {
            string? Head(string path) => heads.TryGetValue(path, out var text) ? text : null;

            var plugin = near.FirstOrDefault(p => p.EndsWith(".php", StringComparison.OrdinalIgnoreCase) && Head(p) is { } text && PluginHeader().IsMatch(text));
            if (plugin is not null) return new WordPressProject(WordPressKind.Plugin, FolderOf(plugin), plugin);

            var theme = near.FirstOrDefault(p => IsNamed(p, "style.css") && Head(p) is { } text && ThemeHeader().IsMatch(text));
            if (theme is not null) return new WordPressProject(WordPressKind.Theme, FolderOf(theme), theme);

            foreach (var composer in near.Where(p => IsNamed(p, "composer.json")))
            {
                if (Head(composer) is not { } text || ComposerType().Match(text) is not { Success: true } type) continue;
                var kind = type.Groups[1].Value.Equals("theme", StringComparison.OrdinalIgnoreCase) ? WordPressKind.Theme : WordPressKind.Plugin;
                return new WordPressProject(kind, FolderOf(composer), composer);
            }
        }

        var wpEnv = near.FirstOrDefault(p => IsNamed(p, ".wp-env.json"));
        return wpEnv is null ? null : new WordPressProject(WordPressKind.Unknown, "", wpEnv);
    }

    /// <summary>Paths with forward slashes, up to two folders deep, shallowest first, as ProjectLanguage.Detect reads them.</summary>
    private static IEnumerable<string> Near(IEnumerable<string> repositoryPaths)
        => repositoryPaths
            .Select(p => p.Replace('\\', '/').TrimStart('/'))
            .Where(p => p.Count(c => c == '/') <= 2)
            .OrderBy(p => p.Count(c => c == '/'))
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase);

    private static bool IsDependency(string path)
        => path.Split('/').SkipLast(1).Any(s => s.Equals("vendor", StringComparison.OrdinalIgnoreCase) || s.Equals("node_modules", StringComparison.OrdinalIgnoreCase));

    private static bool IsNamed(string path, string name)
        => path[(path.LastIndexOf('/') + 1)..].Equals(name, StringComparison.OrdinalIgnoreCase);

    private static string FolderOf(string path)
        => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : ".";

    // WordPress's own pattern for a header line (get_file_data): optional comment marks, the name, then a value.
    [GeneratedRegex(@"^(?:[ \t]*<\?php)?[ \t/*#@]*Plugin Name:[ \t]*\S", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex PluginHeader();

    [GeneratedRegex(@"^(?:[ \t]*<\?php)?[ \t/*#@]*Theme Name:[ \t]*\S", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ThemeHeader();

    [GeneratedRegex(@"""type""\s*:\s*""wordpress-(plugin|theme)""", RegexOptions.IgnoreCase)]
    private static partial Regex ComposerType();
}
