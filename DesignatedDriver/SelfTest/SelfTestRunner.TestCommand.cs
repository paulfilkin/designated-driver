using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The .NET test command (issue 242): with the Microsoft Testing Platform selected in the root global.json, dotnet test
/// takes the project after --project and warnings as errors from a property; without it, the commands are as they were.
/// </summary>
public static partial class SelfTestRunner
{
    private const string TestingPlatformJson = "{\n  \"test\": {\n    \"runner\": \"Microsoft.Testing.Platform\"\n  }\n}\n";

    private static void TestCommandChecks(Action<bool, string> check)
    {
        // Which global.json selects the platform, as the SDK reads it
        static bool Selects(string json) => ConventionContent.UsesTestingPlatform(Heads(("global.json", json)));
        check(Selects(TestingPlatformJson) && Selects("{\"test\":{\"runner\":\"microsoft.testing.platform\"}}")
            && Selects("{\n  // The runner for dotnet test\n  \"sdk\": { \"version\": \"10.0.100\" }, /* and */ \"test\": { \"runner\": \"Microsoft.Testing.Platform\" }\n}"),
            "Test runner: global.json selects the Microsoft Testing Platform in any capitals, with comments and an SDK version beside it (issue 242)");
        check(!ConventionContent.UsesTestingPlatform(null) && !ConventionContent.UsesTestingPlatform(Heads()) && !Selects("") && !Selects("{ \"test\": { \"runner\": ")
            && !Selects("{\"test\":{\"runner\":\"Microsoft.Testing.Platform\",}}"),
            "Test runner: a global.json that is missing, empty or can't be read doesn't select it (issue 242)");
        check(!Selects("{\"sdk\":{\"version\":\"10.0.100\"}}") && !Selects("{\"test\":{}}") && !Selects("{\"test\":{\"runner\":\"VSTest\"}}") && !Selects("{\"test\":{\"runner\":null}}")
            && !Selects("{\"test\":\"Microsoft.Testing.Platform\"}") && !Selects("[]"),
            "Test runner: a global.json with no runner, or another one, doesn't select it (issue 242)");
        check(!ConventionContent.UsesTestingPlatform(Heads(("tests/global.json", TestingPlatformJson))),
            "Test runner: a global.json in a subfolder doesn't count, since the commands run from the root (issue 242)");

        // The three files that hold the command
        var a = DotNetAnswers();
        a.SelfTestCommand = "";
        var files = ConventionContent.FilesFor(a, isPublic: false);
        string Text(string path, SetupAnswers answers, IReadOnlyDictionary<string, string>? heads)
            => ConventionContent.Render(files.First(f => f.Path == path), answers, ConventionContent.ValuesFor(answers, new BoardReference("example-org", 3), "", null, heads));
        var platform = Heads(("global.json", TestingPlatformJson));

        const string Before = @"dotnet test ""tests\Example.Tests\Example.Tests.csproj""";
        const string After = @"dotnet test --project ""tests\Example.Tests\Example.Tests.csproj""";
        string[] guides = ["CONTRIBUTING.md", "Docs/Working with Git.md"];
        check(guides.All(g => Text(g, a, platform).Contains(After, StringComparison.Ordinal) && !Text(g, a, platform).Contains(Before, StringComparison.Ordinal)),
            "Test command: with the platform, both guides name the project after --project (issue 242)");
        check(guides.All(g => Text(g, a, null).Contains(Before, StringComparison.Ordinal) && !Text(g, a, null).Contains("--project", StringComparison.Ordinal)),
            "Test command: without it, both guides are as they were (issue 242)");

        const string CiPath = ".github/workflows/ci.yml";
        check(Text(CiPath, a, platform).Contains("        run: dotnet test --project \"tests/Example.Tests/Example.Tests.csproj\" -c Release -p:TreatWarningsAsErrors=true\n", StringComparison.Ordinal),
            "Test command: with the platform, ci.yml makes warnings errors with the property, since -warnaserror finds no tests (issue 242)");
        check(Text(CiPath, a, null).Contains("        run: dotnet test \"tests/Example.Tests/Example.Tests.csproj\" -c Release -warnaserror\n", StringComparison.Ordinal)
            && Text(CiPath, a, Heads(("global.json", "{\"sdk\":{\"version\":\"10.0.100\"}}"))) == Text(CiPath, a, null),
            "Test command: without it, ci.yml is as it was (issue 242)");

        // What the runner doesn't change
        var selfTested = DotNetAnswers();
        var node = new SetupAnswers { Owner = "example-org", Name = "example-app", Language = ProjectLanguage.Node, BuildCommand = "npm run build", TestCommand = "npm test" };
        check(ConventionContent.CheckCommand(selfTested, testingPlatform: true) == selfTested.SelfTestCommand && Text(CiPath, node, platform) == Text(CiPath, node, null),
            "Test command: a self-test command still comes first in the guides, and other languages take no notice of global.json (issue 242)");

        // Read from a folder with the other heads, the root's only
        var folder = Path.Combine(Path.GetTempPath(), "designated-driver-runner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "tests"));
        try
        {
            File.WriteAllText(Path.Combine(folder, "global.json"), TestingPlatformJson, new System.Text.UTF8Encoding(true));
            File.WriteAllText(Path.Combine(folder, "tests", "global.json"), "{}");
            var heads = HeadReader.Read(folder, ["app/Example.csproj", "global.json", "tests/global.json"]);
            check(heads.Count == 1 && ConventionContent.UsesTestingPlatform(heads) && HeadReader.Read(folder, ["app/Example.csproj"]).Count == 0,
                "Test runner: set-up and Check read the root global.json from the clone, a byte order mark included (issue 242)");
        }
        finally { Directory.Delete(folder, true); }
    }
}
