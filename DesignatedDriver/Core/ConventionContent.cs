using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DesignatedDriver.Core;

/// <summary>
/// The convention's section on how a change gets in: section 2 of its CONTRIBUTING.md, and added to the end of a
/// repository's own CONTRIBUTING.md that lacks it, so a contributor finds the rules Guard enforces.
/// </summary>
public static class WorkflowSection
{
    public const string FragmentPath = "fragments/workflow-section.md";
    public const string ContributingPath = "CONTRIBUTING.md";
    /// <summary>The Check item for a kept CONTRIBUTING.md without the section. A file: key, so applying it runs the files step.</summary>
    public const string DriftKey = "file:CONTRIBUTING.md#workflow-section";

    /// <summary>The section, its heading line first and without the heading's #s, filled for the repository.</summary>
    public static string Text(IReadOnlyDictionary<string, string> values)
        => ConventionContent.Fill(ConventionResources.Read(FragmentPath), values).TrimEnd('\n');

    /// <summary>True when the Markdown has the section's heading, numbered or not, at any level.</summary>
    public static bool IsIn(string markdown)
        => Regex.IsMatch(markdown, @"^#{1,6}\s+(\d+\.\s+)?How a change gets into\b", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>The file with the section added at the end as a level-two heading, in the file's own line endings; the rest is untouched.</summary>
    public static string AppendTo(string existing, IReadOnlyDictionary<string, string> values)
    {
        var nl = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return existing.TrimEnd('\r', '\n') + nl + nl + ("## " + Text(values)).Replace("\n", nl) + nl;
    }
}

/// <summary>
/// The convention's files as embedded resources, one folder per version (section 3.6 of the design). A file
/// name that starts with an underscore stands for a dot file, so the tool's own repository is not affected by
/// a .gitignore or .gitattributes meant for someone else's.
/// </summary>
public static class ConventionResources
{
    private const string Prefix = "Convention/v1/";

    private static readonly Lazy<Dictionary<string, string>> Names = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in typeof(ConventionResources).Assembly.GetManifestResourceNames())
        {
            var normalised = name.Replace('\\', '/');
            if (!normalised.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
            map[normalised[Prefix.Length..]] = name;
        }
        return map;
    });

    /// <summary>Every resource path under the version folder, with forward slashes and the underscore names as stored.</summary>
    public static IReadOnlyCollection<string> All => Names.Value.Keys;

    public static bool Exists(string path) => Names.Value.ContainsKey(ToResourcePath(path));

    /// <summary>The text of a resource, with LF line endings whatever the working tree had.</summary>
    public static string Read(string path)
    {
        if (!Names.Value.TryGetValue(ToResourcePath(path), out var name)) throw new FileNotFoundException($"Convention resource {path} is not embedded.");
        using var stream = typeof(ConventionResources).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    /// <summary>A repository path to its resource path: forward slashes, and a leading dot on the file name becomes an underscore.</summary>
    public static string ToResourcePath(string repositoryPath)
    {
        var p = repositoryPath.Replace('\\', '/').TrimStart('/');
        int slash = p.LastIndexOf('/');
        var file = p[(slash + 1)..];
        if (file.StartsWith('.') && file.Length > 1 && !file.Contains('/', StringComparison.Ordinal))
        {
            // Only files with no extension of their own (.gitignore, .editorconfig) are stored underscored.
            if (file.IndexOf('.', 1) < 0) file = "_" + file[1..];
        }
        return slash < 0 ? file : p[..(slash + 1)] + file;
    }
}

/// <summary>
/// Fills the convention's placeholders. A placeholder is {{name}} with letters only, so GitHub's own
/// ${{ expressions }} in the workflows are left alone. Pure, so the self-test can fill every file.
/// </summary>
public static partial class ConventionContent
{
    public const string ConventionBranchSuffix = "designated-driver-v1";
    /// <summary>The set-up branch's suffix before the app was renamed; a resumed set-up also finds a branch with it.</summary>
    public const string OldConventionBranchSuffix = "repo-starter-v1";
    public const string SetupIssueTitle = "Set up the repository to convention v1";
    public const string UpdateBranchSuffix = "convention-update";
    public const string UpdateIssueTitle = "Update the repository to the convention";

    [GeneratedRegex(@"(?<!\$)\{\{([A-Za-z]+)\}\}")]
    public static partial Regex Placeholder();

    public static string Fill(string template, IReadOnlyDictionary<string, string> values)
        => Placeholder().Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : throw new InvalidOperationException($"No value for the placeholder {m.Value}."));

    public static IEnumerable<string> PlaceholdersIn(string template) => Placeholder().Matches(template).Select(m => m.Groups[1].Value).Distinct();

    public static bool HasUnfilled(string text) => Placeholder().IsMatch(text);

    /// <summary>
    /// Every placeholder value for a repository, from the wizard's answers. The board may be null before the
    /// board step has run; the files are rendered after it, so by then it is known. Heads are the start of the files
    /// HeadReader reads, for the PHP version (issue 235) and the .NET test runner (issue 242).
    /// </summary>
    public static Dictionary<string, string> ValuesFor(SetupAnswers a, BoardReference? board, string projectFileText = "", IReadOnlyList<string>? files = null, IReadOnlyDictionary<string, string>? heads = null)
    {
        // The test commands depend on the runner global.json selects (issue 242).
        bool testingPlatform = UsesTestingPlatform(heads);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = a.Name,
            ["description"] = a.Description.Length > 0 ? a.Description : "<!-- One line on what it is for. -->",
            ["owner"] = a.Owner,
            ["ownerAndName"] = a.OwnerAndName,
            ["defaultBranch"] = a.DefaultBranch,
            ["requiredCheck"] = a.RequiredCheck,
            ["selfTestCommand"] = a.SelfTestCommand,
            ["checkCommand"] = CheckCommand(a, testingPlatform),
            ["languageName"] = ProjectLanguage.DisplayName(a.Language),
            ["projectFile"] = a.ProjectFile.Replace('\\', '/'),
            ["dotnetVersion"] = DotNetVersion(projectFileText),
            ["buildCommand"] = a.UsesProjectFile ? DotNetBuildCommand(a.ProjectFile) : a.BuildCommand,
            ["testCommand"] = a.TestCommand,
            ["boardOwner"] = board?.Owner ?? a.Owner,
            ["boardNumber"] = (board?.Number ?? 0).ToString(CultureInfo.InvariantCulture),
            ["boardUrl"] = board is null ? $"https://github.com/{a.Owner}?tab=projects" : $"https://github.com/users/{board.Owner}/projects/{board.Number}",
            ["behindLimit"] = a.BehindLimit.ToString(CultureInfo.InvariantCulture),
            ["runner"] = LanguageDefaults.Runner(a.Language),
            ["checklist"] = ChecklistItems.Render(a.Checklist, a.WordPressOrg),
            // The files the secrets check allows (issue 94); nothing at all when there are none.
            ["secretsAllowed"] = SecretsCheck.AllowLines(a.AllowedSecretFiles),
            ["ecosystems"] = Ecosystems(a.Language, files),
            ["codeqlLanguage"] = CodeQlLanguage(a.Language),
            ["codeqlBuildMode"] = a.Language == ProjectLanguage.Go ? "autobuild" : "none",
            // PHP / WordPress (issue 235): the version to set up, and a Composer install for each composer.json.
            ["phpVersion"] = PhpProject.Version(files ?? [], heads, a.PluginFolder),
            ["composerInstallSteps"] = PhpProject.InstallSteps(files ?? []),
        };
        values["testStep"] = TestStep(a, testingPlatform);
        values["selfTestStep"] = a.SelfTestCommand.Length > 0 ? Step("Self-test", a.SelfTestCommand) : "";
        // Changes that don't need a build (issue 221): the step that decides, and the build's steps made to wait on it.
        // With no list, ci.yml is as it always was.
        values["checkoutDepth"] = BuildSkip.CheckoutLines(a.NoBuildPaths);
        values["buildChangesStep"] = BuildSkip.StepLines(a.NoBuildPaths);
        // CONTRIBUTING.md says which changes skip the build (issue 232); nothing when none do.
        values["buildSkipLine"] = BuildSkip.ContributingLine(a.NoBuildPaths);
        // codeql.yml skips the analysis for pull requests of those changes (issue 234); nothing when none do.
        values["codeqlPathsIgnore"] = BuildSkip.CodeQlPathsIgnore(a.NoBuildPaths);
        // Plugin Check on release (issue 235): the shipped copy in Releases/<slug>, checked, and Plugin Check run on it.
        values["pluginFolder"] = PluginFolderPath(a);
        values["slug"] = PluginSlug(a);
        values["pluginCheckCategories"] = string.Join("\n", PluginCheckCategories(a).Select(c => "            " + c));
        values["headerReadmeStep"] = a.WordPressOrg ? Fill(ConventionResources.Read("languages/php/header-readme-step.yml"), values).TrimEnd('\n') + "\n\n" : "";
        var languageSteps = Fill(ConventionResources.Read($"languages/{LanguageFolder(a.Language)}/ci-steps.yml"), values).TrimEnd('\n');
        if (a.PluginCheck) languageSteps += "\n\n" + Fill(ConventionResources.Read("languages/php/plugin-check-steps.yml"), values).TrimEnd('\n');
        values["languageSteps"] = BuildSkip.GuardSteps(languageSteps, a.NoBuildPaths);
        values["workflowSection"] = WorkflowSection.Text(values);
        return values;
    }

    /// <summary>The plugin folder with forward slashes, "." for the root or when none is named (issue 235).</summary>
    public static string PluginFolderPath(SetupAnswers a)
        => a.PluginFolder.Replace('\\', '/').Trim().Trim('/') is { Length: > 0 } folder ? folder : ".";

    /// <summary>The plugin's slug (decision 12 on issue 235): the plugin folder's name, or the repository's when the plugin is at the root.</summary>
    public static string PluginSlug(SetupAnswers a)
        => PluginFolderPath(a) is var folder && folder != "." ? folder[(folder.LastIndexOf('/') + 1)..] : a.Name;

    /// <summary>Plugin Check's categories: general, security and performance, and the directory's rules with WordPress.org (decision 2 on issue 235).</summary>
    public static IReadOnlyList<string> PluginCheckCategories(SetupAnswers a)
        => a.WordPressOrg ? ["general", "security", "performance", "plugin_repo"] : ["general", "security", "performance"];

    /// <summary>Where the plugin's .distignore goes: in the plugin folder.</summary>
    public static string DistIgnorePath(SetupAnswers a)
        => PluginFolderPath(a) is var folder && folder != "." ? folder + "/.distignore" : ".distignore";

    private static bool IsDistIgnore(string path) => path == ".distignore" || path.EndsWith("/.distignore", StringComparison.Ordinal);

    /// <summary>The CI build for a .NET project: the project when one is named, else whatever the root holds.</summary>
    public static string DotNetBuildCommand(string projectFile)
        => projectFile.Length > 0 ? $"dotnet build \"{projectFile.Replace('\\', '/')}\" -c Release -warnaserror" : "dotnet build -c Release -warnaserror";

    /// <summary>The file that selects the runner for dotnet test; the root's, since the commands run from the root (issue 242).</summary>
    public const string GlobalJsonPath = "global.json";

    /// <summary>
    /// True when the root global.json selects the Microsoft Testing Platform for dotnet test (issue 242). Read as the
    /// .NET SDK reads it: the runner's name in any capitals, comments allowed, trailing commas not. A file that is
    /// missing, can't be read or names no runner doesn't select it.
    /// </summary>
    public static bool UsesTestingPlatform(IReadOnlyDictionary<string, string>? heads)
    {
        if (heads is null || !heads.TryGetValue(GlobalJsonPath, out var text)) return false;
        try
        {
            using var json = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("test", out var test) && test.ValueKind == JsonValueKind.Object
                && test.TryGetProperty("runner", out var runner) && runner.ValueKind == JsonValueKind.String
                && string.Equals(runner.GetString(), "Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// The one command the documents tell a newcomer to run: the self-test, else the tests, else the build. With the
    /// Microsoft Testing Platform, dotnet test takes the project only after --project (issue 242).
    /// </summary>
    public static string CheckCommand(SetupAnswers a, bool testingPlatform = false)
    {
        if (a.SelfTestCommand.Length > 0) return a.SelfTestCommand;
        if (a.UsesProjectFile) return a.TestProject.Length > 0 ? DotNetTestCommand(a.TestProject, testingPlatform) : a.ProjectFile.Length > 0 ? $"dotnet build \"{a.ProjectFile}\" -warnaserror" : "dotnet build -warnaserror";
        return a.TestCommand.Length > 0 ? a.TestCommand : a.BuildCommand.Length > 0 ? a.BuildCommand : "the build";
    }

    private static string TestStep(SetupAnswers a, bool testingPlatform)
    {
        // -warnaserror finds no tests with the Microsoft Testing Platform, so warnings are made errors by the property (issue 242).
        if (a.UsesProjectFile) return a.TestProject.Length > 0 ? Step("Unit tests", DotNetTestCommand(a.TestProject.Replace('\\', '/'), testingPlatform) + " -c Release " + (testingPlatform ? "-p:TreatWarningsAsErrors=true" : "-warnaserror")) : "";
        return a.TestCommand.Length > 0 ? Step("Test", a.TestCommand) : "";
    }

    private static string DotNetTestCommand(string testProject, bool testingPlatform)
        => testingPlatform ? $"dotnet test --project \"{testProject}\"" : $"dotnet test \"{testProject}\"";

    private static string Step(string name, string run) => $"\n      - name: {name}\n        run: {run}\n";

    /// <summary>
    /// The Dependabot update blocks: github-actions always, and a package ecosystem only when its manifest is in
    /// the repository, so Dependabot is never pointed at a file that isn't there. Without a file list the
    /// language's ecosystem is assumed. An ecosystem with a manifest in a subfolder lists its folders (issue 235);
    /// one with its manifests at the root only keeps directory: /.
    /// </summary>
    public static string Ecosystems(string language, IReadOnlyList<string>? files = null)
    {
        var sb = new StringBuilder();
        foreach (var (ecosystem, folders) in EcosystemFolders(language, files))
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append("  - package-ecosystem: ").Append(ecosystem).Append('\n');
            if (folders.Count == 1 && folders[0] == "/") sb.Append("    directory: /\n");
            else
            {
                sb.Append("    directories:\n");
                foreach (var folder in folders) sb.Append("      - \"").Append(folder).Append("\"\n");
            }
            sb.Append("    schedule:\n")
              .Append("      interval: weekly");
        }
        return sb.ToString();
    }

    /// <summary>The ecosystems whose manifest is among the files; the language's own when no files are known.</summary>
    public static IReadOnlyList<string> EcosystemsFor(string language, IReadOnlyList<string>? files)
    {
        if (files is null) return LanguageDefaults.Ecosystems(language);
        var names = files.Select(f => f.Replace('\\', '/')).Select(f => f[(f.LastIndexOf('/') + 1)..]).ToList();
        var list = new List<string> { "github-actions" };
        list.AddRange(PackageEcosystems.Where(e => names.Any(n => IsManifestOf(e, n))));
        return list;
    }

    /// <summary>
    /// Each ecosystem with the folders its manifests are in, "/" first and then by name (issue 235), leaving out
    /// vendor and node_modules. github-actions, and any ecosystem when no files are known, is "/" alone. So is nuget with a
    /// solution at the root: Dependabot looks only in the folder it is given, then follows a solution to its projects (issue 247).
    /// </summary>
    public static IReadOnlyList<(string Ecosystem, IReadOnlyList<string> Folders)> EcosystemFolders(string language, IReadOnlyList<string>? files)
    {
        var list = new List<(string, IReadOnlyList<string>)>();
        foreach (var ecosystem in EcosystemsFor(language, files))
        {
            List<string> folders = [];
            if (files is not null && ecosystem != "github-actions" && !(ecosystem == "nuget" && files.Any(IsRootSolution)))
            {
                folders = files.Select(f => f.Replace('\\', '/').TrimStart('/'))
                    .Where(f => IsManifestOf(ecosystem, f[(f.LastIndexOf('/') + 1)..]) && !IsDependencyPath(f))
                    .Select(f => f.Contains('/') ? "/" + f[..f.LastIndexOf('/')] : "/")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(f => f == "/" ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            list.Add((ecosystem, folders.Count > 0 ? folders : ["/"]));
        }
        return list;
    }

    private static bool IsRootSolution(string path)
        => !path.Replace('\\', '/').TrimStart('/').Contains('/')
            && (path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase));

    /// <summary>The package ecosystems in the order dependabot.yml lists them; composer last, so earlier files keep their order.</summary>
    private static readonly string[] PackageEcosystems = ["nuget", "npm", "pip", "gomod", "cargo", "maven", "gradle", "composer"];

    private static bool IsManifestOf(string ecosystem, string fileName) => ecosystem switch
    {
        "nuget" => fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase) || fileName.Equals("packages.config", StringComparison.OrdinalIgnoreCase) || fileName.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase),
        "npm" => fileName.Equals("package.json", StringComparison.OrdinalIgnoreCase),
        "pip" => fileName.Equals("requirements.txt", StringComparison.OrdinalIgnoreCase) || fileName.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase) || fileName.Equals("Pipfile", StringComparison.OrdinalIgnoreCase),
        "gomod" => fileName.Equals("go.mod", StringComparison.OrdinalIgnoreCase),
        "cargo" => fileName.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase),
        "maven" => fileName.Equals("pom.xml", StringComparison.OrdinalIgnoreCase),
        "gradle" => fileName.Equals("build.gradle", StringComparison.OrdinalIgnoreCase) || fileName.Equals("build.gradle.kts", StringComparison.OrdinalIgnoreCase),
        "composer" => fileName.Equals("composer.json", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>True for a path inside vendor or node_modules: other people's manifests, which Dependabot doesn't update.</summary>
    private static bool IsDependencyPath(string path)
        => path.Split('/').SkipLast(1).Any(s => s.Equals("vendor", StringComparison.OrdinalIgnoreCase) || s.Equals("node_modules", StringComparison.OrdinalIgnoreCase));

    /// <summary>net10.0 in the project file gives 10.0.x; 10.0.x when the project file cannot be read or says nothing.</summary>
    public static string DotNetVersion(string projectFileText)
    {
        var m = TargetFramework().Match(projectFileText);
        return m.Success ? $"{m.Groups[1].Value}.0.x" : "10.0.x";
    }

    [GeneratedRegex(@"<TargetFrameworks?>\s*net(\d+)\.\d", RegexOptions.IgnoreCase)]
    private static partial Regex TargetFramework();

    public static string LanguageFolder(string language)
        => ConventionResources.Exists($"languages/{language}/ci-steps.yml") ? language : "other";

    /// <summary>
    /// The files set-up writes for these answers: public-only files on public repositories, optional ones when
    /// chosen, and only files the tool has a template for, so a workflow that arrives in a later phase is not
    /// promised before it exists.
    /// </summary>
    public static IReadOnlyList<ConventionFile> FilesFor(SetupAnswers a, bool isPublic)
    {
        var list = new List<ConventionFile>();
        foreach (var file in ConventionFiles.All)
        {
            if (file.PublicOnly && !isPublic) continue;
            if ((file.Optional || file.PublicOnly) && !IsChosen(file, a)) continue;
            if (!HasTemplate(file)) continue;
            list.Add(file);
        }
        // Plugin Check on release: the plugin folder's .distignore, written only when it has none (issue 235).
        if (a.PluginCheck && a.UsesPluginFolder)
        {
            int manifest = list.FindIndex(f => f.Path == ManifestPath);
            list.Insert(manifest < 0 ? list.Count : manifest, new ConventionFile(DistIgnorePath(a), OnlyWhenMissing: true));
        }
        return list;
    }

    private static bool IsChosen(ConventionFile file, SetupAnswers a) => file.Path switch
    {
        ".github/workflows/release.yml" => a.ReleaseWorkflow && a.UsesProjectFile,
        ".github/workflows/codeql.yml" => a.CodeQl && CodeQlLanguage(a.Language).Length > 0,
        _ => true,
    };

    /// <summary>The CodeQL language for a project language; empty when CodeQL has none for it.</summary>
    public static string CodeQlLanguage(string language) => language switch
    {
        ProjectLanguage.DotNet => "csharp",
        ProjectLanguage.Node => "javascript-typescript",
        ProjectLanguage.Python => "python",
        ProjectLanguage.Go => "go",
        ProjectLanguage.Rust => "rust",
        ProjectLanguage.Java => "java-kotlin",
        _ => "",
    };

    public static bool HasTemplate(ConventionFile file)
        => file.Path == ManifestPath || file.Path == ".gitignore" || IsDistIgnore(file.Path) || ConventionResources.Exists(file.Path);

    public static string ManifestPath => Manifest.RelativePath.Replace('\\', '/');

    /// <summary>The text of one convention file for these answers. The manifest is rendered by the caller from its model.</summary>
    public static string Render(ConventionFile file, SetupAnswers a, IReadOnlyDictionary<string, string> values)
    {
        if (file.Path == ManifestPath) throw new InvalidOperationException("The manifest is written from its model, not a template.");
        var resource = file.Path == ".gitignore" ? $"languages/{GitIgnoreFolder(a.Language)}/_gitignore"
            : IsDistIgnore(file.Path) ? "languages/php/_distignore"
            : file.Path;
        var text = Fill(ConventionResources.Read(resource), values);
        return text.EndsWith('\n') ? text : text + "\n";
    }

    private static string GitIgnoreFolder(string language)
        => ConventionResources.Exists($"languages/{language}/_gitignore") ? language : "other";

    /// <summary>True when a manifest records these answers and options, so a rerun with changed answers knows to rewrite it.</summary>
    public static bool ManifestReflects(Manifest m, SetupAnswers a)
    {
        if (m.Answers is not { } r) return false;
        return m.Language == a.Language && m.SelfTestCommand == a.SelfTestCommand && m.RequiredCheck == a.RequiredCheck
            && m.Options.ReleaseWorkflow == a.ReleaseWorkflow && m.Options.CodeQl == a.CodeQl && m.Options.Discussions == a.Discussions && m.Options.ReviewRequired == a.ReviewRequired
            && m.Options.PluginCheck == a.PluginCheck && m.Options.WordPressOrg == a.WordPressOrg
            && r.Description == a.Description && r.ProjectFile == a.ProjectFile && r.TestProject == a.TestProject && r.BuildCommand == a.BuildCommand && r.TestCommand == a.TestCommand
            && r.PluginFolder == a.PluginFolder
            && r.BehindLimit == a.BehindLimit && r.Checklist.SequenceEqual(a.Checklist) && r.Topics.SequenceEqual(a.Topics)
            && r.AllowedSecretFiles.SequenceEqual(a.AllowedSecretFiles)
            && (r.NoBuildPaths ?? BuildSkip.ConventionPaths).SequenceEqual(a.NoBuildPaths);
    }

    /// <summary>The manifest for these answers, the board and what this plan did not allow.</summary>
    public static Manifest ManifestFor(SetupAnswers a, BoardReference? board, Capabilities? capabilities, DateTime now, Manifest? existing = null)
    {
        var notAvailable = new List<string>();
        if (capabilities is not null)
        {
            if (!capabilities.Rulesets) notAvailable.Add(SetupStep.Ruleset.ToString());
            if (!capabilities.CodeOwners) notAvailable.Add("CodeOwners");
            if (!capabilities.PushProtection) notAvailable.Add("PushProtection");
            if (!capabilities.CodeScanning) notAvailable.Add("CodeScanning");
        }
        return new Manifest
        {
            ConventionVersion = Manifest.CurrentConventionVersion,
            // The set-up date is the first one; an update keeps it.
            SetUp = existing is { SetUp.Length: > 0 } ? existing.SetUp : now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Language = a.Language,
            Options = new ManifestOptions { ReleaseWorkflow = a.ReleaseWorkflow, CodeQl = a.CodeQl, Discussions = a.Discussions, ReviewRequired = a.ReviewRequired, PluginCheck = a.PluginCheck, WordPressOrg = a.WordPressOrg },
            Board = board,
            SelfTestCommand = a.SelfTestCommand,
            RequiredCheck = a.RequiredCheck,
            NotAvailable = notAvailable,
            Answers = new ManifestAnswers
            {
                Description = a.Description, ProjectFile = a.ProjectFile, TestProject = a.TestProject, BuildCommand = a.BuildCommand, TestCommand = a.TestCommand,
                PluginFolder = a.PluginFolder,
                Checklist = [.. a.Checklist], BehindLimit = a.BehindLimit, Topics = [.. a.Topics],
                AllowedSecretFiles = [.. a.AllowedSecretFiles],
                NoBuildPaths = [.. a.NoBuildPaths],
            },
        };
    }
}
