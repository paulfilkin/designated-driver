using DesignatedDriver.Core;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Files a project may tailor on the Check screen (issue 246): a changed release workflow is reported unticked, as a
/// changed ci.yml is, and a missing one is still offered.
/// </summary>
public static partial class SelfTestRunner
{
    private static void TailoredFilesChecks(Action<bool, string> check)
    {
        const string release = ".github/workflows/release.yml";
        const string key = "file:" + release;

        // The tidy repository with the release workflow's option on and the workflow as rendered
        var a = DotNetAnswers();
        a.ReleaseWorkflow = true;
        var (facts, expected, actual) = TidyRepository();
        var file = ConventionContent.FilesFor(a, isPublic: false).Single(f => f.Path == release);
        var text = ConventionContent.Render(file, a, ConventionContent.ValuesFor(a, null, "<TargetFramework>net10.0-windows</TargetFramework>"));
        expected[release] = text;
        DriftReport Assess(ScanFacts found, string? workflow)
        {
            var files = new Dictionary<string, string>(actual, StringComparer.OrdinalIgnoreCase);
            if (workflow is not null) files[release] = workflow;
            return DriftRules.Assess(new DriftInput { Facts = found, Manifest = found.Manifest!, Expected = expected, Actual = files, Answers = a });
        }
        var withWorkflow = Clone(facts);
        withWorkflow.Files = [.. facts.Files, release];

        check(Assess(withWorkflow, text).IsClean, "Tailored files: a release.yml as the convention writes it isn't reported (issue 246)");
        check(Assess(withWorkflow, text + "\n      - name: Our own step\n        run: echo ours\n").Actionable.SingleOrDefault() is { Key: key, Kind: DriftKind.Different, TickedByDefault: false },
            "Tailored files: a changed release.yml is reported but unticked (issue 246)");
        check(Assess(facts, null).Actionable.SingleOrDefault() is { Key: key, Kind: DriftKind.Missing, TickedByDefault: true },
            "Tailored files: a missing release.yml is offered, ticked (issue 246)");
    }
}
