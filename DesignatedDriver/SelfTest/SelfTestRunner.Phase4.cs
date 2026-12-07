using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Phase 4 checks: the release workflow fills and names the project, Guard exempts Dependabot, Dependabot
/// ecosystems follow the manifests in the repository, and the Status screen's alerts JSON parses from a sample.
/// </summary>
public static partial class SelfTestRunner
{
    private static void Phase4Checks(Action<bool, string> check)
    {
        // The release workflow
        var a = DotNetAnswers();
        a.ReleaseWorkflow = true;
        var files = ConventionContent.FilesFor(a, isPublic: false);
        var release = files.FirstOrDefault(f => f.Path == ".github/workflows/release.yml");
        check(release is not null && files.Count == 19, "Release: a .NET repository with the option on gets the workflow");
        var text = ConventionContent.Render(release!, a, ConventionContent.ValuesFor(a, null, "<TargetFramework>net10.0-windows</TargetFramework>"));
        check(!ConventionContent.HasUnfilled(text) && text.Contains("dotnet publish \"app/Example.csproj\"", StringComparison.Ordinal) && text.Contains("-p:SelfContained=false", StringComparison.Ordinal) && text.Contains("tags: ['v*']", StringComparison.Ordinal) && text.Contains("gh release create", StringComparison.Ordinal), "Release: fills, publishes the project framework-dependent on a version tag and creates the release");
        check(text.Contains("example-${{ github.ref_name }}.zip", StringComparison.Ordinal) && text.Contains("dotnet-version: '10.0.x'", StringComparison.Ordinal), "Release: the zip is named for the repository and the tag, the SDK from the project file");
        var node = new SetupAnswers { Owner = "paulfilkin", Name = "web", Language = ProjectLanguage.Node, ReleaseWorkflow = true, BuildCommand = "npm run build" };
        check(!ConventionContent.FilesFor(node, isPublic: false).Any(f => f.Path.EndsWith("release.yml", StringComparison.Ordinal)), "Release: not written for a Node.js project even with the option on");
        var off = DotNetAnswers();
        check(!ConventionContent.FilesFor(off, isPublic: false).Any(f => f.Path.EndsWith("release.yml", StringComparison.Ordinal)), "Release: not written without the option");

        // Guard and Dependabot templates
        var guard = ConventionContent.Render(files.First(f => f.Path == ".github/workflows/guard.yml"), a, ConventionContent.ValuesFor(a, null));
        check(guard.Contains("github.actor != 'dependabot[bot]'", StringComparison.Ordinal), "Guard: Dependabot's pull requests are exempt from the hygiene checks");
        check(ConventionContent.EcosystemsFor(ProjectLanguage.DotNet, ["README.md", "app/Example.csproj"]).SequenceEqual(["github-actions", "nuget"]), "Ecosystems: a project file brings nuget");
        check(ConventionContent.EcosystemsFor(ProjectLanguage.Python, ["README.md", "main.py"]).SequenceEqual(["github-actions"]), "Ecosystems: no manifest, no pip, whatever the language");
        check(ConventionContent.EcosystemsFor(ProjectLanguage.Node, ["web/package.json", "api/requirements.txt", "go.mod"]).SequenceEqual(["github-actions", "npm", "pip", "gomod"]), "Ecosystems: every manifest found is listed, in a fixed order");
        check(ConventionContent.EcosystemsFor(ProjectLanguage.DotNet, null).SequenceEqual(["github-actions", "nuget"]), "Ecosystems: the language's own when no files are known");
        var dependabot = ConventionContent.Render(files.First(f => f.Path == ".github/dependabot.yml"), a, ConventionContent.ValuesFor(a, null, "", ["README.md"]));
        check(dependabot.Contains("package-ecosystem: github-actions", StringComparison.Ordinal) && !dependabot.Contains("nuget", StringComparison.Ordinal), "dependabot.yml: follows the files, not the language, when files are known");

        var reflected = TidyManifest();
        var changed = DotNetAnswers();
        changed.ReleaseWorkflow = true;
        check(ConventionContent.ManifestReflects(reflected, DotNetAnswers()) && !ConventionContent.ManifestReflects(reflected, changed) && !ConventionContent.ManifestReflects(TidyManifest(withAnswers: false), DotNetAnswers()), "Manifest: reflects the answers it was written from, not changed options or missing answers");

        // Status: alerts
        var alerts = GhJson.ParseRestList<GhDependabotAlert>(Sample("dependabot-alerts.json"));
        check(alerts.Count == 2 && alerts.Count(x => x.SecurityAdvisory?.Severity is "high" or "critical") == 1 && alerts[0].Number == 2, "gh api dependabot/alerts: count and severities");
    }
}
