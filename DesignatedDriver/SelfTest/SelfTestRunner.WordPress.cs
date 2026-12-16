using System.Windows;
using DesignatedDriver.Core;
using DesignatedDriver.Screens;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The PHP / WordPress language (issue 235): a plugin or theme is found from its header, a composer.json of a WordPress
/// type or a .wp-env.json, ahead of the package.json a plugin often has; the plugin folder is kept for PHP only.
/// </summary>
public static partial class SelfTestRunner
{
    private const string PluginHead = "<?php\n/**\n * Plugin Name: Example Plugin\n * Version: 1.0.0\n */\n";

    private static void WordPressChecks(Action<bool, string> check)
    {
        // Detection from a plugin header, at the root and in a subfolder
        var root = ProjectLanguage.Detect(["package.json", "example-plugin.php", "readme.txt"], new Dictionary<string, string> { ["example-plugin.php"] = PluginHead });
        check(root is { Language: ProjectLanguage.Php, Evidence: "example-plugin.php" }, "WordPress: a plugin header at the root means PHP / WordPress, ahead of package.json (issue 235)");
        check(WordPressProject.Find(["example-plugin.php"], new Dictionary<string, string> { ["example-plugin.php"] = PluginHead }) is { Kind: WordPressKind.Plugin, Folder: "." },
            "WordPress: a plugin at the root has the folder . (issue 235)");

        var sub = WordPressProject.Find(["README.md", "example-plugin/includes/class-example.php", "example-plugin/example-plugin.php"],
            new Dictionary<string, string> { ["example-plugin/includes/class-example.php"] = "<?php\nclass Example {}\n", ["example-plugin/example-plugin.php"] = PluginHead });
        check(sub is { Kind: WordPressKind.Plugin, Folder: "example-plugin", Evidence: "example-plugin/example-plugin.php" },
            "WordPress: a plugin in a subfolder is found from its main file, and the folder is the subfolder (issue 235)");

        // A theme, and composer.json's type
        var theme = WordPressProject.Find(["example-theme/functions.php", "example-theme/style.css"], new Dictionary<string, string>
        {
            ["example-theme/functions.php"] = "<?php\nadd_action( 'init', 'example_init' );\n",
            ["example-theme/style.css"] = "/*\nTheme Name: Example Theme\nVersion: 1.0\n*/\n",
        });
        check(theme is { Kind: WordPressKind.Theme, Folder: "example-theme" }, "WordPress: a style.css with a Theme Name is a theme (issue 235)");
        check(ProjectLanguage.Detect(["composer.json"], new Dictionary<string, string> { ["composer.json"] = "{\n  \"name\": \"example/plugin\",\n  \"type\": \"wordpress-plugin\"\n}" })?.Language == ProjectLanguage.Php
            && ProjectLanguage.Detect(["composer.json"], new Dictionary<string, string> { ["composer.json"] = "{\n  \"name\": \"example/library\",\n  \"type\": \"library\"\n}" }) is null,
            "WordPress: a composer.json counts only with a WordPress type (issue 235)");

        // File names only: a repository read from GitHub has no heads
        check(ProjectLanguage.Detect(["package.json", ".wp-env.json"]) is { Language: ProjectLanguage.Php, Evidence: ".wp-env.json" }
            && WordPressProject.Find([".wp-env.json"], null) is { Kind: WordPressKind.Unknown, Folder: "" },
            "WordPress: without heads a .wp-env.json still means PHP / WordPress, with no folder known (issue 235)");
        check(ProjectLanguage.Detect(["example-plugin/example-plugin.php", "package.json"])?.Language == ProjectLanguage.Node,
            "WordPress: without heads a plugin's .php files say nothing, so package.json decides (issue 235)");

        // Other people's code is neither read nor counted
        var wanted = WordPressProject.HeadsWanted(["vendor/autoload.php", "node_modules/example/index.php", "example-plugin.php", "composer.json", "a/b/c/deep.php"]);
        check(wanted.SequenceEqual(["composer.json", "example-plugin.php"]), "WordPress: the scan reads composer.json and .php files near the root, nothing under vendor or node_modules (issue 235)");
        check(WordPressProject.Find(["vendor/example/plugin.php"], new Dictionary<string, string> { ["vendor/example/plugin.php"] = PluginHead }) is null,
            "WordPress: a plugin header under vendor doesn't count (issue 235)");

        // The plugin folder is a PHP answer, kept in the manifest
        var php = new SetupAnswers { Owner = "example-org", Name = "example-plugin", Language = ProjectLanguage.Php, BuildCommand = "php -l example-plugin.php", PluginFolder = "example-plugin" }.KeepLanguageAnswers();
        var node = new SetupAnswers { Language = ProjectLanguage.Node, BuildCommand = "npm run build", PluginFolder = "example-plugin" }.KeepLanguageAnswers();
        check(php.PluginFolder == "example-plugin" && node.PluginFolder == "", "WordPress: the plugin folder is kept for PHP / WordPress and dropped for other languages (issue 235)");
        var manifest = ConventionContent.ManifestFor(php, new BoardReference("example-org", 3), null, new DateTime(2026, 12, 16));
        var back = SetupAnswers.FromManifest(manifest, new RepositorySettings { Owner = "example-org", Name = "example-plugin" }, new ScanFacts());
        php.PluginFolder = ".";
        check(back.PluginFolder == "example-plugin" && ConventionContent.ManifestReflects(manifest, back) && !ConventionContent.ManifestReflects(manifest, php),
            "WordPress: the manifest keeps the plugin folder, and a changed folder means the manifest is written again (issue 235)");

        // The wizard: PHP / WordPress chosen and the folder filled from the scan, and Start over empties it
        var shell = new StubShell(new Workspace(new Settings(), new RecordingRunner()));
        var wizard = new NewRepositoryScreen(shell);
        var facts = new ScanFacts
        {
            Folder = @"C:\Users\example\GIT\example-plugin", OwnerAndName = "example-org/example-plugin", IsGitRepository = true,
            Files = ["README.md", "package.json", "example-plugin/example-plugin.php"],
            FileHeads = new(StringComparer.OrdinalIgnoreCase) { ["example-plugin/example-plugin.php"] = PluginHead },
            Details = new Models.GhRepositoryDetails { Private = true },
        };
        wizard.Prefill(facts.Folder, facts.OwnerAndName, facts);
        check((wizard.LanguageCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string == ProjectLanguage.Php
            && wizard.PluginFolderBox.Text == "example-plugin" && wizard.PluginFolderPanel.Visibility == Visibility.Visible,
            "WordPress: from Scan, the wizard picks PHP / WordPress and fills the plugin folder (issue 235)");
        wizard.StartOverButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        check(wizard.PluginFolderBox.Text == "" && wizard.PluginFolderPanel.Visibility == Visibility.Collapsed,
            "WordPress: Start over empties the plugin folder and hides it with .NET (issue 235)");
    }

    private static Dictionary<string, string> Heads(params (string Path, string Text)[] files)
        => files.ToDictionary(f => f.Path, f => f.Text, StringComparer.OrdinalIgnoreCase);

    /// <summary>CI for PHP / WordPress (issue 235): the PHP version, Composer, the defaults, .gitignore, Dependabot's folders and CodeQL.</summary>
    private static void WordPressCiChecks(Action<bool, string> check)
    {
        // The PHP version, in decision 14's order
        check(PhpProject.Version(["composer.json"], Heads(("composer.json", "{\"require\": {\"php\": \"^7.4 || ^8.0\"}}")), "") == "7.4"
            && PhpProject.LowestRequiredPhp("{\"require\": {\"php\": \">=7.4 <8.4\"}}") == "7.4" && PhpProject.LowestRequiredPhp("{\"require\": {\"php\": \"^8\"}}") == "8.0",
            "PHP version: the lowest in composer.json's require.php (issue 235)");
        check(PhpProject.Version(["composer.json"], Heads(("composer.json", "{\"require-dev\": {\"php\": \"8.3\"}, \"require\": {\"ext-json\": \"*\"}}")), "") == PhpProject.DefaultVersion,
            "PHP version: require-dev doesn't count (issue 235)");
        check(PhpProject.Version(["composer.json", "example-plugin/composer.json"],
                Heads(("composer.json", "{\"require\": {\"php\": \">=8.1\"}}"), ("example-plugin/composer.json", "{\"require\": {\"php\": \">=7.4\"}}")), @"example-plugin") == "7.4",
            "PHP version: the plugin folder's composer.json before the shallowest (issue 235)");
        check(PhpProject.Version(["example-plugin/example-plugin.php", ".wp-env.json"],
                Heads(("example-plugin/example-plugin.php", PluginHead + " * Requires PHP: 7.4\n"), (".wp-env.json", "{\"phpVersion\": \"8.2\"}")), "") == "7.4",
            "PHP version: the plugin header's Requires PHP before .wp-env.json (decision 14, issue 235)");
        check(PhpProject.Version([".wp-env.json"], Heads((".wp-env.json", "{\n  \"core\": null,\n  \"phpVersion\": \"8.1\"\n}")), "") == "8.1"
            && PhpProject.Version(["composer.json"], null, "") == PhpProject.DefaultVersion,
            "PHP version: .wp-env.json's phpVersion, else 8.2 (issue 235)");

        // The default test command
        var withTests = Heads(("composer.json", "{\"scripts\": {\"lint\": \"phpcs\", \"test\": \"phpunit\"}}"));
        check(PhpProject.TestCommand(["composer.json"], withTests) == "composer test"
            && PhpProject.TestCommand(["example-plugin/composer.json"], Heads(("example-plugin/composer.json", "{\"scripts\": {\"test\": [\"phpunit\"]}}"))) == "composer --working-dir=example-plugin test"
            && PhpProject.TestCommand(["composer.json"], Heads(("composer.json", "{\"scripts\": {\"lint\": \"phpcs\"}}"))) == ""
            && PhpProject.TestCommand(["composer.json"], null) == "",
            "PHP test command: Composer's test script when there is one, in its folder; empty otherwise (decision 16, issue 235)");

        // ci.yml for a plugin with Composer at the root and in its folder
        var a = new SetupAnswers
        {
            Owner = "example-org", Name = "example-plugin", Language = ProjectLanguage.Php, PluginFolder = "example-plugin",
            BuildCommand = PhpProject.BuildCommand, TestCommand = "composer test",
        };
        string[] files = ["composer.json", "example-plugin/composer.json", "example-plugin/vendor/example/lib/composer.json", "example-plugin/example-plugin.php", "web/package.json"];
        var values = ConventionContent.ValuesFor(a, new BoardReference("example-org", 3), "", files,
            Heads(("example-plugin/composer.json", "{\"require\": {\"php\": \">=7.4\"}}"), ("example-plugin/example-plugin.php", PluginHead)));
        var ci = ConventionContent.Render(ConventionContent.FilesFor(a, false).First(f => f.Path == ".github/workflows/ci.yml"), a, values);
        check(!ConventionContent.HasUnfilled(ci) && !ci.Contains("${{", StringComparison.Ordinal) && ci.Contains("uses: shivammathur/setup-php@v2", StringComparison.Ordinal)
            && ci.Contains("php-version: '7.4'", StringComparison.Ordinal) && ci.Contains("run: " + PhpProject.BuildCommand, StringComparison.Ordinal) && ci.Contains("run: composer test", StringComparison.Ordinal),
            "PHP ci.yml: sets up the PHP version, lints and tests, with no ${{ expression (issue 235)");
        check(ci.Contains("composer install --no-interaction --no-progress\n", StringComparison.Ordinal) && ci.Contains("--working-dir=example-plugin\n", StringComparison.Ordinal)
            && !ci.Contains("vendor/example", StringComparison.Ordinal) && ci.Contains("      - name: Install Composer packages (example-plugin)\n        if: ", StringComparison.Ordinal),
            "PHP ci.yml: a Composer install for each composer.json outside vendor, skipped with the build (issue 235)");
        var gitignore = ConventionContent.Render(ConventionContent.FilesFor(a, false).First(f => f.Path == ".gitignore"), a, values);
        check(gitignore.Contains("vendor/", StringComparison.Ordinal) && gitignore.Contains(".wp-env/", StringComparison.Ordinal) && gitignore.Contains("Releases/", StringComparison.Ordinal),
            "PHP .gitignore: vendor, wp-env and Releases (decision 12, issue 235)");

        // Dependabot: composer, and the folders each ecosystem's manifests are in
        var dependabot = ConventionContent.Ecosystems(ProjectLanguage.Php, ["composer.json", "vendor/example/lib/composer.json", "package.json", "web/package.json", "App/App.csproj"]);
        check(dependabot.Contains("  - package-ecosystem: composer\n    directory: /\n", StringComparison.Ordinal)
            && dependabot.Contains("  - package-ecosystem: npm\n    directories:\n      - \"/\"\n      - \"/web\"\n", StringComparison.Ordinal)
            && dependabot.Contains("  - package-ecosystem: nuget\n    directories:\n      - \"/App\"\n", StringComparison.Ordinal),
            "dependabot.yml: an ecosystem with a manifest in a subfolder lists its folders, vendor left out (decision 15, issue 235)");
        check(ConventionContent.Ecosystems(ProjectLanguage.DotNet, ["Example.csproj"]).Contains("  - package-ecosystem: nuget\n    directory: /\n", StringComparison.Ordinal)
            && ConventionContent.EcosystemsFor(ProjectLanguage.Php, null).SequenceEqual(["github-actions", "composer"]),
            "dependabot.yml: manifests at the root only keep directory: /, and PHP's own ecosystem is composer (issue 235)");

        // The wizard: the PHP defaults, and CodeQL greyed for PHP on a public repository
        var shell = new StubShell(new Workspace(new Settings(), new RecordingRunner()));
        var wizard = new NewRepositoryScreen(shell);
        var facts = new ScanFacts
        {
            Folder = @"C:\Users\example\GIT\example-plugin", OwnerAndName = "example-org/example-plugin", IsGitRepository = true,
            Files = ["composer.json", "example-plugin.php"],
            FileHeads = Heads(("composer.json", "{\"scripts\": {\"test\": \"phpunit\"}}"), ("example-plugin.php", PluginHead)),
            Details = new Models.GhRepositoryDetails { Private = false },
        };
        wizard.Prefill(facts.Folder, facts.OwnerAndName, facts);
        check(wizard.BuildBox.Text == PhpProject.BuildCommand && wizard.TestBox.Text == "composer test" && wizard.PluginFolderBox.Text == ".",
            "PHP wizard: the lint and Composer's test script are filled from the scan (issue 235)");
        check(!wizard.CodeQlBox.IsEnabled && wizard.CodeQlBox.IsChecked != true && wizard.CodeQlNote.Visibility == Visibility.Visible,
            "PHP wizard: CodeQL is greyed and unticked on a public repository, with the note (decision 6, issue 235)");
        foreach (System.Windows.Controls.ComboBoxItem item in wizard.LanguageCombo.Items)
            if ((string)item.Tag == ProjectLanguage.Node) wizard.LanguageCombo.SelectedItem = item;
        check(wizard.CodeQlBox.IsEnabled && wizard.CodeQlBox.IsChecked == true && wizard.CodeQlNote.Visibility == Visibility.Collapsed,
            "PHP wizard: another language on a public repository gets CodeQL back (issue 235)");
    }

    /// <summary>The two ticks (issue 235): Plugin Check on release, and the WordPress.org directory under it.</summary>
    private static void WordPressTickChecks(Action<bool, string> check)
    {
        // The options belong to PHP / WordPress, and the directory's rules to Plugin Check
        var kept = new SetupAnswers { Language = ProjectLanguage.Php, PluginFolder = ".", PluginCheck = true, WordPressOrg = true }.KeepLanguageAnswers();
        var alone = new SetupAnswers { Language = ProjectLanguage.Php, PluginFolder = ".", WordPressOrg = true }.KeepLanguageAnswers();
        var node = new SetupAnswers { Language = ProjectLanguage.Node, PluginCheck = true, WordPressOrg = true }.KeepLanguageAnswers();
        check(kept.PluginCheck && kept.WordPressOrg && !alone.WordPressOrg && !node.PluginCheck && !node.WordPressOrg,
            "Plugin Check: the options are kept for PHP / WordPress, and the directory's only with Plugin Check (issue 235)");
        check(new SetupAnswers { Language = ProjectLanguage.Php, PluginCheck = true }.PluginFolderMissing && !kept.PluginFolderMissing
            && !new SetupAnswers { Language = ProjectLanguage.Php }.PluginFolderMissing,
            "Plugin Check: the wizard stops when it is ticked with no plugin folder (issue 235)");

        // The manifest keeps them
        var a = new SetupAnswers
        {
            Owner = "example-org", Name = "example-repo", Language = ProjectLanguage.Php, PluginFolder = @"example-plugin",
            BuildCommand = PhpProject.BuildCommand, PluginCheck = true,
        };
        var manifest = ConventionContent.ManifestFor(a, new BoardReference("example-org", 3), null, new DateTime(2026, 12, 16));
        var back = SetupAnswers.FromManifest(manifest, new RepositorySettings { Owner = "example-org", Name = "example-repo" }, new ScanFacts());
        back.WordPressOrg = false;
        var withDirectory = SetupAnswers.FromManifest(manifest, new RepositorySettings { Owner = "example-org", Name = "example-repo" }, new ScanFacts());
        withDirectory.WordPressOrg = true;
        check(manifest.Options.PluginCheck && back.PluginCheck && ConventionContent.ManifestReflects(manifest, back) && !ConventionContent.ManifestReflects(manifest, withDirectory),
            "Plugin Check: the manifest keeps the options, and a change to one means it is written again (issue 235)");

        // ci.yml: the plugin in a subfolder, without the directory
        string[] files = ["README.md", "example-plugin/example-plugin.php", "example-plugin/composer.json"];
        string CiFor(SetupAnswers answers) => ConventionContent.Render(ConventionContent.FilesFor(answers, false).First(f => f.Path == ".github/workflows/ci.yml"), answers,
            ConventionContent.ValuesFor(answers, new BoardReference("example-org", 3), "", files));
        var ci = CiFor(a);
        check(!ConventionContent.HasUnfilled(ci) && !ci.Contains("${{", StringComparison.Ordinal) && ci.Contains("folder='example-plugin'", StringComparison.Ordinal)
            && ci.Contains("copy='Releases/example-plugin'", StringComparison.Ordinal) && ci.Contains("build-dir: 'Releases/example-plugin'", StringComparison.Ordinal)
            && ci.Contains("uses: wordpress/plugin-check-action@v1", StringComparison.Ordinal),
            "Plugin Check ci.yml: the shipped copy in Releases/<slug> from the plugin folder, and Plugin Check on it (decision 12, issue 235)");
        check(ci.Contains("          categories: |\n            general\n            security\n            performance\n", StringComparison.Ordinal) && !ci.Contains("plugin_repo", StringComparison.Ordinal)
            && !ci.Contains("plugin header and readme", StringComparison.Ordinal),
            "Plugin Check ci.yml: general, security and performance, without the directory's rules (decision 2, issue 235)");
        check(ci.Contains("rsync -a --exclude-from=\"$folder/.distignore\"", StringComparison.Ordinal) && ci.Contains("Check that nothing from development ships", StringComparison.Ordinal)
            && ci.Contains("'8.2' > .wp-env.json", StringComparison.Ordinal) && ci.Contains("rm -f .wp-env.override.json", StringComparison.Ordinal)
            && ci.Contains("      - name: Plugin Check\n        if: ", StringComparison.Ordinal) && ci.IndexOf("Set aside the repository's wp-env", StringComparison.Ordinal) < ci.IndexOf("name: Plugin Check", StringComparison.Ordinal),
            "Plugin Check ci.yml: rsync reads .distignore, development files are refused, wp-env is set aside first, and the steps skip with the build (decisions 13 and 18, issue 235)");

        // The plugin at the root, with the directory
        var atRoot = new SetupAnswers
        {
            Owner = "example-org", Name = "example-repo", Language = ProjectLanguage.Php, PluginFolder = ".",
            BuildCommand = PhpProject.BuildCommand, PluginCheck = true, WordPressOrg = true,
        };
        var rootCi = CiFor(atRoot);
        check(!ConventionContent.HasUnfilled(rootCi) && !rootCi.Contains("${{", StringComparison.Ordinal) && rootCi.Contains("copy='Releases/example-repo'", StringComparison.Ordinal)
            && rootCi.Contains("--exclude=/Releases/ \"$folder/\" \"$copy/\"", StringComparison.Ordinal) && rootCi.Contains("            plugin_repo\n", StringComparison.Ordinal)
            && rootCi.Contains("$slug = 'example-repo'", StringComparison.Ordinal) && rootCi.IndexOf("plugin header and readme", StringComparison.Ordinal) < rootCi.IndexOf("Build the shipped copy", StringComparison.Ordinal),
            "Plugin Check ci.yml: at the root the slug is the repository's and Releases is left out; the directory adds its rules and the header check first (issue 235)");

        // Without the tick, none of it
        var plain = new SetupAnswers { Owner = "example-org", Name = "example-repo", Language = ProjectLanguage.Php, PluginFolder = "example-plugin", BuildCommand = PhpProject.BuildCommand };
        check(!CiFor(plain).Contains("plugin-check-action", StringComparison.Ordinal) && !ConventionContent.FilesFor(plain, false).Any(f => f.Path.EndsWith(".distignore", StringComparison.Ordinal)),
            "Plugin Check: without the tick, no Plugin Check steps and no .distignore (issue 235)");

        // .distignore in the plugin folder, written only when missing
        var distIgnore = ConventionContent.FilesFor(a, false).FirstOrDefault(f => f.Path == "example-plugin/.distignore");
        var distText = distIgnore is null ? "" : ConventionContent.Render(distIgnore, a, ConventionContent.ValuesFor(a, null, "", files));
        check(distIgnore is { OnlyWhenMissing: true } && ConventionContent.FilesFor(atRoot, false).Any(f => f.Path == ".distignore")
            && distText.Contains("/node_modules\n", StringComparison.Ordinal) && distText.Contains("/Releases\n", StringComparison.Ordinal) && distText.Contains("/.wp-env.json\n", StringComparison.Ordinal)
            && !distText.Contains("/vendor", StringComparison.Ordinal) && !distText.Contains("composer.json", StringComparison.Ordinal) && !distText.Contains("package.json", StringComparison.Ordinal),
            "Plugin Check: .distignore goes in the plugin folder when it has none, and keeps vendor, composer.json and package.json (issue 235)");
        check(distText.Split('\n').Where(l => l.Length > 0 && !l.StartsWith('#')).All(l => l.StartsWith('/')),
            "Plugin Check: every .distignore entry starts with /, so rsync anchors it to the plugin folder (decision 18, issue 235)");

        // The pull request checklist
        var template = ConventionContent.FilesFor(atRoot, false).First(f => f.Path == ".github/pull_request_template.md");
        check(ConventionContent.Render(template, atRoot, ConventionContent.ValuesFor(atRoot, null, "", files)).Contains("- [ ] The `.pot` file is regenerated", StringComparison.Ordinal)
            && !ConventionContent.Render(template, a, ConventionContent.ValuesFor(a, null, "", files)).Contains("`.pot`", StringComparison.Ordinal)
            && !ChecklistItems.All.Any(i => i.Id.StartsWith("wporg-", StringComparison.Ordinal)),
            "Plugin Check: the directory's checklist items come with WordPress.org only, and are never wizard ticks (issue 235)");

        // The wizard: the ticks for a plugin, greyed for a theme
        var shell = new StubShell(new Workspace(new Settings(), new RecordingRunner()));
        var wizard = new NewRepositoryScreen(shell);
        var plugin = new ScanFacts
        {
            Folder = @"C:\Users\example\GIT\example-repo", OwnerAndName = "example-org/example-repo", IsGitRepository = true,
            Files = ["example-plugin/example-plugin.php"], FileHeads = Heads(("example-plugin/example-plugin.php", PluginHead)),
            Details = new Models.GhRepositoryDetails { Private = true },
        };
        wizard.Prefill(plugin.Folder, plugin.OwnerAndName, plugin);
        bool directoryWaited = !wizard.WordPressOrgBox.IsEnabled;
        wizard.PluginCheckBox.IsChecked = true;
        check(wizard.PluginCheckSection.Visibility == Visibility.Visible && wizard.PluginCheckBox.IsEnabled && directoryWaited && wizard.WordPressOrgBox.IsEnabled && wizard.ThemeNote.Visibility == Visibility.Collapsed,
            "Plugin Check wizard: shown for a plugin, the directory tick on offer once Plugin Check is ticked (issue 235)");
        var theme = new ScanFacts
        {
            Folder = @"C:\Users\example\GIT\example-theme", OwnerAndName = "example-org/example-theme", IsGitRepository = true,
            Files = ["example-theme/style.css"], FileHeads = Heads(("example-theme/style.css", "/*\nTheme Name: Example Theme\n*/\n")),
            Details = new Models.GhRepositoryDetails { Private = true },
        };
        wizard.Prefill(theme.Folder, theme.OwnerAndName, theme);
        check(!wizard.PluginCheckBox.IsEnabled && wizard.PluginCheckBox.IsChecked != true && !wizard.WordPressOrgBox.IsEnabled && wizard.ThemeNote.Visibility == Visibility.Visible,
            "Plugin Check wizard: both ticks greyed for a theme, with the note (decision 11, issue 235)");
    }
}
