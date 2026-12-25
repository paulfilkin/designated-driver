using DesignatedDriver.Core;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The folders dependabot.yml names for NuGet (issue 247): "/" with a solution at the root, which Dependabot follows to
/// its projects, and the projects' own folders without one, since it doesn't look below the folder it is given.
/// </summary>
public static partial class SelfTestRunner
{
    private static void DependabotFoldersChecks(Action<bool, string> check)
    {
        const string path = ".github/dependabot.yml";
        const string atRoot = "  - package-ecosystem: nuget\n    directory: /\n";
        const string listed = "  - package-ecosystem: nuget\n    directories:\n      - \"/app\"\n      - \"/tests/Example.Tests\"\n";
        string[] projects = ["app/Example.csproj", "tests/Example.Tests/Example.Tests.csproj"];
        string Written(params string[] others) => ConventionContent.Ecosystems(ProjectLanguage.DotNet, [.. projects, .. others]);

        check(Written("Example.sln").Contains(atRoot, StringComparison.Ordinal) && Written("Example.SLNX").Contains(atRoot, StringComparison.Ordinal),
            "Dependabot folders: with a .sln or .slnx at the root, nuget is directory: / (issue 247)");
        check(Written().Contains(listed, StringComparison.Ordinal) && Written("app/Example.sln", @"app\Other.slnx", "Example.sln.txt").Contains(listed, StringComparison.Ordinal),
            "Dependabot folders: with no solution, or one in a subfolder, the project folders are listed (issue 247)");
        var mixed = Written("Example.sln", "web/package.json", "plugin/composer.json");
        check(mixed.Contains(atRoot, StringComparison.Ordinal) && mixed.Contains("  - package-ecosystem: npm\n    directories:\n      - \"/web\"\n", StringComparison.Ordinal)
            && mixed.Contains("  - package-ecosystem: composer\n    directories:\n      - \"/plugin\"\n", StringComparison.Ordinal),
            "Dependabot folders: a root solution changes nuget only; npm and composer still list their folders (issue 247)");

        // Check on a repository with a root solution, whose dependabot.yml has directory: / from before v0.13.0
        var a = DotNetAnswers();
        var (facts, expected, actual) = TidyRepository();
        var file = ConventionContent.FilesFor(a, isPublic: false).Single(f => f.Path == path);
        string Render(IReadOnlyList<string> files) => ConventionContent.Render(file, a, ConventionContent.ValuesFor(a, null, "", files));
        var before = Render([.. projects, "Example.sln"]).Replace("\r\n", "\n");
        DriftItem? Reported(IReadOnlyList<string> files)
        {
            expected[path] = Render(files);
            actual[path] = before;
            return Drift(facts, expected, actual).Actionable.SingleOrDefault();
        }
        check(before.Contains(atRoot, StringComparison.Ordinal) && Reported([.. projects, "Example.sln"]) is null,
            "Dependabot folders: Check reports nothing for directory: / with a root solution (issue 247)");
        check(Reported([.. projects, "app/Example.sln"]) is { Key: "file:" + path, TickedByDefault: true },
            "Dependabot folders: Check still offers the folders where directory: / finds no project (issue 247)");
    }
}
