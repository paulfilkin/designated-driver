using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Changes that don't need a build (issue 221): the wizard's patterns, the rule rendered into ci.yml, the manifest's
/// list and its default for older manifests, Check's drift, the project-file warning, and the rendered step itself
/// run with pwsh over sample changes in a scratch Git repository. CodeQL's filter from the same list (issue 234).
/// </summary>
public static partial class SelfTestRunner
{
    private static void BuildSkipChecks(Action<bool, string> check)
    {
        // The wizard's box
        var (paths, refused) = BuildSkip.Parse("Docs\\**\r\n./*.md\n\n/LICENSE\nDocs/**\nsite/\n.github/ISSUE_TEMPLATE/**\n.github/workflows/*.yml\n.github/**\n**/*.yml\n**\n");
        check(paths.SequenceEqual(["Docs/**", "*.md", "LICENSE", "site/**", ".github/ISSUE_TEMPLATE/**"])
            && refused.SequenceEqual([".github/workflows/*.yml", ".github/**", "**/*.yml", "**"]),
            "Build skip: the box gives patterns with forward slashes, a folder ending in / as all of it, blanks and repeats dropped, and refuses any that covers the workflows");
        check(BuildSkip.ConventionPaths.SequenceEqual(["Docs/**", "*.md", "LICENSE", ".github/ISSUE_TEMPLATE/**", ".github/pull_request_template.md"])
            && !BuildSkip.ConventionPaths.Any(BuildSkip.CoversWorkflows),
            "Build skip: the convention's list is the documents, the root's Markdown, the licence and the templates, none covering the workflows");

        // The patterns
        check(BuildSkip.Matches("README.md", ["*.md"]) && !BuildSkip.Matches("Docs/guide.md", ["*.md"]) && !BuildSkip.Matches("app/README.md", ["*.md"])
            && BuildSkip.Matches("Docs/images/a.png", ["Docs/**"]) && !BuildSkip.Matches("DocsOld/a.md", ["Docs/**"]) && !BuildSkip.Matches("docs/a.md", ["Docs/**"])
            && BuildSkip.Matches("a.md", ["**/*.md"]) && BuildSkip.Matches("a/b/c.md", ["**/*.md"]) && BuildSkip.Matches("LICENSE", ["LICENSE"]) && !BuildSkip.Matches("LICENSE.txt", ["LICENSE"])
            && BuildSkip.Matches("a1.txt", ["a?.txt"]) && !BuildSkip.Matches("a/.txt", ["a?.txt"]),
            "Build skip: * stays within a folder, ** crosses folders, **/ may match none, ? is one character, and capitals count as Git's do");

        // ci.yml
        var board = new BoardReference("paulfilkin", 7);
        var ciFile = ConventionContent.FilesFor(DotNetAnswers(), isPublic: false).Single(f => f.Path == ".github/workflows/ci.yml");
        string Ci(SetupAnswers answers) => ConventionContent.Render(ciFile, answers, ConventionContent.ValuesFor(answers, board, "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
        var off = DotNetAnswers();
        off.NoBuildPaths = [];
        var plain = Ci(off);
        check(plain.Contains("uses: actions/checkout@v7\n\n      - name: Check that no data", StringComparison.Ordinal)
            && plain.Contains("found.\"\n\n      - name: Set up .NET\n        uses:", StringComparison.Ordinal)
            && !plain.Contains("fetch-depth", StringComparison.Ordinal) && !plain.Contains("steps.changes", StringComparison.Ordinal),
            "Build skip: with an empty list, ci.yml is exactly as before");
        var on = DotNetAnswers();
        check(on.NoBuildPaths.SequenceEqual(BuildSkip.ConventionPaths), "Build skip: new answers start with the convention's list");
        var ci = Ci(on);
        int guarded = ci.Split('\n').Count(l => l == "        if: " + BuildSkip.BuildCondition);
        check(ci.Contains("uses: actions/checkout@v7\n        with:\n          fetch-depth: 2\n", StringComparison.Ordinal)
            && ci.Contains("found.\"\n\n      - name: Find whether the changes need a build\n        id: changes\n", StringComparison.Ordinal)
            && ci.Contains("$noBuild = @('^Docs/.*$', '^[^/]*\\.md$', '^LICENSE$', ", StringComparison.Ordinal)
            && ci.Contains("      - name: Self-test\n        if: steps.changes.outputs.build == 'true'\n        run:", StringComparison.Ordinal)
            && guarded == 4 && !ConventionContent.HasUnfilled(ci),
            $"Build skip: ci.yml fetches the commit before, decides after the secrets check, and runs every build step only when needed ({guarded} guarded)");

        // The manifest
        var manifest = ConventionContent.ManifestFor(on, board, null, new DateTime(2026, 12, 14));
        var back = Manifest.Parse(manifest.ToJson());
        var emptied = Manifest.Parse(ConventionContent.ManifestFor(off, board, null, new DateTime(2026, 12, 14)).ToJson());
        var older = Manifest.Parse("{\"conventionVersion\":1,\"language\":\"dotnet\",\"answers\":{\"description\":\"x\"}}");
        var repo = new RepositorySettings { Owner = "paulfilkin", Name = "example" };
        var (facts, expected, actual) = TidyRepository();
        check(back?.Answers?.NoBuildPaths?.SequenceEqual(BuildSkip.ConventionPaths) == true && emptied?.Answers?.NoBuildPaths is { Count: 0 }
            && older?.Answers?.NoBuildPaths is null
            && SetupAnswers.FromManifest(older!, repo, facts).NoBuildPaths.SequenceEqual(BuildSkip.ConventionPaths)
            && SetupAnswers.FromManifest(emptied!, repo, facts).NoBuildPaths.Count == 0,
            "Build skip: the list is kept in the manifest, an empty one stays empty, and an older manifest without one gets the convention's");
        var olderReflects = ConventionContent.ManifestFor(on, board, null, new DateTime(2026, 12, 14));
        olderReflects.Answers!.NoBuildPaths = null;
        check(ConventionContent.ManifestReflects(manifest, on) && !ConventionContent.ManifestReflects(manifest, off) && ConventionContent.ManifestReflects(olderReflects, on),
            "Build skip: a changed list rewrites the manifest, and an older manifest stands for the convention's list");

        // Check: a repository set up before this has the old ci.yml, so Check offers the new one.
        var oldCi = new Dictionary<string, string>(actual, StringComparer.OrdinalIgnoreCase) { [".github/workflows/ci.yml"] = Ci(off) };
        check(Drift(facts, expected, oldCi).Items.Any(i => i.IsActionable && i.Key.Contains("ci.yml", StringComparison.Ordinal))
            && !Drift(facts, expected, actual).Items.Any(i => i.Key.Contains("ci.yml", StringComparison.Ordinal)),
            "Build skip: Check reports ci.yml as changed for a repository set up before the list, and not once it is taken");

        // The project-file warning
        const string project = "<Project><ItemGroup><None Include=\"..\\Docs\\help.md\" /><EmbeddedResource Include=\"Help\\**\\*\" />"
            + "<Content Update=\"..\\LICENSE;..\\Docs\\**\\*.png\" /><None Include=\"$(SolutionDir)Docs\\x.md\" /><None Include=\"..\\..\\outside.md\" /><None Include=\"Notes.md\" /></ItemGroup></Project>";
        var uses = BuildSkip.ProjectUses("app/Example.csproj", project, BuildSkip.ConventionPaths);
        check(uses.SequenceEqual(["app/Example.csproj: ..\\Docs\\help.md", "app/Example.csproj: ..\\LICENSE", "app/Example.csproj: ..\\Docs\\**\\*.png"])
            && BuildSkip.ProjectUses("app/Example.csproj", project, []).Count == 0 && BuildSkip.ProjectUses("app/Example.csproj", "not xml", BuildSkip.ConventionPaths).Count == 0
            && BuildSkip.IsProjectFile("app/Example.csproj") && BuildSkip.IsProjectFile("Directory.Build.props") && !BuildSkip.IsProjectFile("app/Program.cs"),
            "Build skip: a project file's items inside the list are found, wildcards and Update included, properties and paths outside the repository skipped");

        // CONTRIBUTING.md says which changes skip the build (issue 232), and nothing when none do.
        var contributingFile = ConventionContent.FilesFor(DotNetAnswers(), isPublic: false).Single(f => f.Path == "CONTRIBUTING.md");
        string Contributing(SetupAnswers answers) => ConventionContent.Render(contributingFile, answers, ConventionContent.ValuesFor(answers, board, "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
        const string buildLine = "then runs the tests and the self-test where the project has them.";
        var quiet = Contributing(off);
        var told = Contributing(on);
        var own = Contributing(OverrideAnswers());
        check(quiet.Contains(buildLine + "\n\n**Guard**", StringComparison.Ordinal) && !quiet.Contains("skips the build", StringComparison.Ordinal),
            "Build skip: with an empty list, CONTRIBUTING.md is exactly as before");
        check(told.Contains(buildLine + "\n- It skips the build and the tests when every file the pull request changes is inside `Docs/**`, `*.md`, `LICENSE`, `.github/ISSUE_TEMPLATE/**` or `.github/pull_request_template.md`.  The check for data and keys still runs", StringComparison.Ordinal)
            && told.Contains("the list is kept in `.github/designated-driver.json`.\n\n**Guard**", StringComparison.Ordinal)
            && own.Contains("is inside `site/**`.  The check", StringComparison.Ordinal) && !ConventionContent.HasUnfilled(told),
            "Build skip: CONTRIBUTING.md names the repository's own patterns under the required check, joined with or");
        var oldContributing = new Dictionary<string, string>(actual, StringComparer.OrdinalIgnoreCase) { ["CONTRIBUTING.md"] = quiet };
        check(Drift(facts, expected, oldContributing).Items.Any(i => i.IsActionable && i.Key.Contains("CONTRIBUTING.md", StringComparison.Ordinal)),
            "Build skip: Check reports CONTRIBUTING.md as changed for a repository set up before the line");

        CodeQlSkipChecks(check, board);

        BuildSkipRunChecks(check, Ci(on), Ci(OverrideAnswers()));
    }

    /// <summary>
    /// codeql.yml skips the analysis for pull requests of changes that don't need a build (issue 234): a paths-ignore
    /// filter on the pull request trigger only, from the same list, nothing with an empty list, and Check offers it.
    /// </summary>
    private static void CodeQlSkipChecks(Action<bool, string> check, BoardReference board)
    {
        static SetupAnswers Public(SetupAnswers a) { a.IsPrivate = false; a.CodeQl = true; return a; }
        var off = Public(DotNetAnswers());
        off.NoBuildPaths = [];
        var on = Public(DotNetAnswers());
        var codeqlFile = ConventionContent.FilesFor(on, isPublic: true).Single(f => f.Path == ".github/workflows/codeql.yml");
        string CodeQl(SetupAnswers answers) => ConventionContent.Render(codeqlFile, answers, ConventionContent.ValuesFor(answers, board));
        var plain = CodeQl(off);
        check(plain.Contains("  pull_request:\n    branches: [main]\n  schedule:\n", StringComparison.Ordinal) && !plain.Contains("paths-ignore", StringComparison.Ordinal),
            "CodeQL skip: with an empty list, codeql.yml is exactly as before (issue 234)");
        var filtered = CodeQl(on);
        check(filtered.Contains("  push:\n    branches: [main]\n  pull_request:\n    branches: [main]\n    # Changes only inside these paths don't start the analysis.", StringComparison.Ordinal)
            && filtered.Contains("    paths-ignore:\n      - 'Docs/**'\n      - '*.md'\n      - 'LICENSE'\n      - '.github/ISSUE_TEMPLATE/**'\n      - '.github/pull_request_template.md'\n  schedule:\n    - cron:", StringComparison.Ordinal)
            && filtered.Split('\n').Count(l => l.Trim() == "paths-ignore:") == 1 && !ConventionContent.HasUnfilled(filtered) && !filtered.Contains("${{", StringComparison.Ordinal),
            "CodeQL skip: the pull request trigger ignores the convention's list, and push and the schedule are unfiltered (issue 234)");
        var own = CodeQl(Public(OverrideAnswers()));
        check(own.Contains("    paths-ignore:\n      - 'site/**'\n  schedule:", StringComparison.Ordinal) && !own.Contains("'Docs/**'", StringComparison.Ordinal),
            "CodeQL skip: a repository's own list replaces the convention's (issue 234)");
        check(BuildSkip.ToGitHubFilter("notes/[draft]+c.md") == "notes/\\[draft\\]\\+c.md" && BuildSkip.ToGitHubFilter("!keep.md") == "\\!keep.md" && BuildSkip.ToGitHubFilter("a!b/**/?.md") == "a!b/**/?.md"
            && BuildSkip.CodeQlPathsIgnore(["it's/**"]).EndsWith("\n      - 'it''s/**'", StringComparison.Ordinal) && BuildSkip.CodeQlPathsIgnore([]) == "",
            "CodeQL skip: [, ], + and a leading ! are escaped for GitHub's filter, *, ** and ? are not, and a quote is doubled for YAML (issue 234)");

        // Check: a public repository set up before this has the old codeql.yml, so Check offers the new one.
        var (facts, expected, actual) = TidyRepository();
        facts.Details = GhJson.ParseRest<GhRepositoryDetails>(Sample("repo-details.json").Replace("paulfilkin/tidy", "paulfilkin/example"));
        expected[codeqlFile.Path] = filtered;
        DriftReport Assess(string codeql) => DriftRules.Assess(new DriftInput
        {
            Facts = facts, Manifest = facts.Manifest!, Expected = expected, Rulesets = [], Answers = on,
            Actual = new Dictionary<string, string>(actual, StringComparer.OrdinalIgnoreCase) { [codeqlFile.Path] = codeql },
        });
        check(facts.IsPublic && Assess(plain).Items.Any(i => i.IsActionable && i.Key == "file:" + codeqlFile.Path)
            && !Assess(filtered).Items.Any(i => i.Key == "file:" + codeqlFile.Path),
            "CodeQL skip: Check reports codeql.yml as changed for a public repository set up before the filter, and not once it is taken (issue 234)");
    }

    private static SetupAnswers OverrideAnswers()
    {
        var a = DotNetAnswers();
        a.NoBuildPaths = ["site/**"];
        return a;
    }

    /// <summary>
    /// The rendered step, run with pwsh in a scratch repository whose last commit holds the sample change, as a pull
    /// request's merge commit does. Skipped where pwsh or git can't be started.
    /// </summary>
    private static void BuildSkipRunChecks(Action<bool, string> check, string ci, string overrideCi)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-buildskip-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(root);
            var script = Path.Combine(root, "step.ps1");
            var overrideScript = Path.Combine(root, "override.ps1");
            File.WriteAllText(script, RunBlock(ci));
            File.WriteAllText(overrideScript, RunBlock(overrideCi));

            string? Decide(string name, string scriptPath, string eventName, string before, params string[] changed)
            {
                var repo = Path.Combine(root, name);
                Directory.CreateDirectory(repo);
                RunProgram("git", repo, null, "init", "-q");
                Write(repo, "app/Program.cs", "class P {}");
                Commit(repo, "base");
                foreach (var file in changed) Write(repo, file, "changed " + file);
                Commit(repo, "change");
                var output = Path.Combine(repo, "output.txt");
                File.WriteAllText(output, "");
                // As GitHub sets them: the event's name, and its payload, which carries the commit before a push.
                var payload = Path.Combine(repo, "event.json");
                File.WriteAllText(payload, $"{{\"before\":\"{before}\"}}");
                var env = new Dictionary<string, string> { ["GITHUB_EVENT_NAME"] = eventName, ["GITHUB_EVENT_PATH"] = payload, ["GITHUB_OUTPUT"] = output };
                if (RunProgram("pwsh", repo, env, "-NoProfile", "-NonInteractive", "-File", scriptPath) is null) return null;
                return File.ReadAllLines(output).FirstOrDefault(l => l.StartsWith("build=", StringComparison.Ordinal))?["build=".Length..];
            }

            var docs = Decide("docs", script, "pull_request", "", "Docs/guide.md", "Docs/images/a.png", "README.md", "LICENSE");
            if (docs is null)
            {
                check(true, "Build skip: pwsh or git couldn't be started, so the rendered step wasn't run");
                return;
            }
            check(docs == "false", $"Build skip: the rendered step skips the build for a pull request of documents, root Markdown and the licence ({docs})");
            var mixed = Decide("mixed", script, "pull_request", "", "Docs/guide.md", "app/Program.cs");
            check(mixed == "true", $"Build skip: a pull request that also changes code builds ({mixed})");
            var template = Decide("template", script, "pull_request", "", ".github/ISSUE_TEMPLATE/bug.yml", ".github/pull_request_template.md");
            check(template == "false", $"Build skip: a pull request of the convention's templates only skips the build ({template})");
            var workflow = Decide("workflow", script, "pull_request", "", "Docs/guide.md", ".github/workflows/ci.yml");
            check(workflow == "true", $"Build skip: a pull request that changes a workflow builds ({workflow})");
            var nested = Decide("nested", script, "pull_request", "", "app/README.md");
            check(nested == "true", $"Build skip: Markdown below the root builds, since *.md is the root's only ({nested})");
            var manual = Decide("manual", script, "workflow_dispatch", "", "Docs/guide.md");
            var firstPush = Decide("first", script, "push", "0000000000000000000000000000000000000000", "Docs/guide.md");
            check(manual == "true" && firstPush == "true", $"Build skip: a run started by hand, and a push with nothing to compare against, build in full ({manual}, {firstPush})");
            var own = Decide("own", overrideScript, "pull_request", "", "site/index.html");
            var ownDocs = Decide("own-docs", overrideScript, "pull_request", "", "Docs/guide.md");
            check(own == "false" && ownDocs == "true", $"Build skip: a repository's own list replaces the convention's ({own}, {ownDocs})");
        }
        finally
        {
            try { DeleteTree(root); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The decide step's script from a rendered ci.yml: the lines under its run: |, with the step's indent taken off.</summary>
    private static string RunBlock(string ci)
    {
        var lines = ci.Split('\n');
        int step = Array.FindIndex(lines, l => l == "      - name: Find whether the changes need a build");
        int run = Array.FindIndex(lines, step, l => l == "        run: |");
        return string.Join("\n", lines.Skip(run + 1).TakeWhile(l => l.StartsWith("          ", StringComparison.Ordinal)).Select(l => l[10..])) + "\n";
    }

    private static void Write(string repo, string relative, string text)
    {
        var path = Path.Combine(repo, relative.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void Commit(string repo, string message)
    {
        RunProgram("git", repo, null, "add", "-A");
        RunProgram("git", repo, null, "-c", "user.name=Self-test", "-c", "user.email=self-test@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", message);
    }

    /// <summary>Runs a program and waits; null when it can't be started.</summary>
    private static int? RunProgram(string exe, string folder, IReadOnlyDictionary<string, string>? env, params string[] args)
    {
        var start = new ProcessStartInfo { FileName = exe, WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        if (env is not null) foreach (var (k, v) in env) start.Environment[k] = v;
        try
        {
            using var process = Process.Start(start)!;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Deletes a scratch folder, clearing Git's read-only object files first.</summary>
    private static void DeleteTree(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }
}
