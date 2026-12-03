using DesignatedDriver.Core;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Files the committed-secrets check allows (issue 94): exact paths from the wizard's box, rendered into ci.yml only
/// when there are some, kept in the manifest's answers, and shown by Scan as worth knowing.
/// </summary>
public static partial class SelfTestRunner
{
    private static void SecretsCheckChecks(Action<bool, string> check)
    {
        var (paths, refused) = SecretsCheck.Parse("plugin\\Key.snk\r\n./certs/test.pem\n\n/it's.key\nplugin/Key.snk\n*.snk\nkeys/[a].key\n");
        check(paths.SequenceEqual(["plugin/Key.snk", "certs/test.pem", "it's.key"]) && refused.SequenceEqual(["*.snk", "keys/[a].key"]),
            "Secrets check: the box gives exact paths with forward slashes, blanks and repeats dropped, and refuses wildcards");

        var board = new BoardReference("paulfilkin", 7);
        var a = DotNetAnswers();
        var ciFile = ConventionContent.FilesFor(a, isPublic: false).Single(f => f.Path == ".github/workflows/ci.yml");
        string Ci(SetupAnswers answers) => ConventionContent.Render(ciFile, answers, ConventionContent.ValuesFor(answers, board, "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"));
        var plain = Ci(a);
        check(SecretsCheck.AllowLines([]) == "" && plain.Contains("(^|/)\\.env$' }\n          if ($bad) {", StringComparison.Ordinal) && !plain.Contains("$allowed", StringComparison.Ordinal),
            "Secrets check: with nothing allowed, ci.yml's check is exactly as before, so existing repositories see no drift");

        var allowing = DotNetAnswers();
        allowing.AllowedSecretFiles = ["plugin/Key.snk", "it's.key"];
        var ci = Ci(allowing);
        check(ci.Contains("(^|/)\\.env$' }\n          $allowed = @('plugin/Key.snk', 'it''s.key')\n          $bad = @($bad | Where-Object { $allowed -notcontains $_ })\n          if ($bad) {", StringComparison.Ordinal)
            && !ConventionContent.HasUnfilled(ci),
            "Secrets check: allowed paths are rendered into ci.yml quoted, and only they are dropped from what the check finds");

        var manifest = ConventionContent.ManifestFor(allowing, board, null, new DateTime(2026, 12, 4));
        var back = Manifest.Parse(manifest.ToJson());
        var older = Manifest.Parse("{\"conventionVersion\":1,\"answers\":{\"description\":\"x\"}}");
        check(back?.Answers?.AllowedSecretFiles.SequenceEqual(["plugin/Key.snk", "it's.key"]) == true && older?.Answers?.AllowedSecretFiles.Count == 0
            && ConventionContent.ManifestReflects(manifest, allowing) && !ConventionContent.ManifestReflects(manifest, a),
            "Secrets check: the allowed files are kept in the manifest's answers, an older manifest has none, and a changed list rewrites the manifest");

        var (facts, _, _) = TidyRepository();
        var withAllowed = Clone(facts);
        withAllowed.Manifest = back;
        var line = ScanRules.Assess(withAllowed).Findings.FirstOrDefault(f => f.Code == ScanCode.SecretsAllowed);
        check(line is { Severity: ScanSeverity.Ok } && line.Text.Contains("plugin/Key.snk", StringComparison.Ordinal)
            && !ScanRules.Assess(facts).Findings.Any(f => f.Code == ScanCode.SecretsAllowed)
            && SetupAnswers.FromManifest(back!, new RepositorySettings { Owner = "paulfilkin", Name = "example" }, facts).AllowedSecretFiles.SequenceEqual(back!.Answers!.AllowedSecretFiles),
            "Secrets check: Scan names the allowed files as worth knowing, not a finding, and a rerun of set-up starts from them");
    }
}
