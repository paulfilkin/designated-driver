using System.Windows;
using System.Windows.Controls;
using DesignatedDriver.Core;
using DesignatedDriver.Screens;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The wizard's answers belong to one repository and one language (issue 237): only the chosen language's boxes are
/// kept, a manifest read back drops the others, and Start over, or a new repository from Scan, begins with empty boxes.
/// </summary>
public static partial class SelfTestRunner
{
    private static void WizardAnswersChecks(Action<bool, string> check)
    {
        // The rule
        var other = new SetupAnswers { Language = ProjectLanguage.Other, ProjectFile = @"App\App.csproj", TestProject = @"tests\App.Tests.csproj", BuildCommand = "make", TestCommand = "make test" }.KeepLanguageAnswers();
        check(other.ProjectFile == "" && other.TestProject == "" && other.BuildCommand == "make" && other.TestCommand == "make test",
            "Wizard answers: a language other than .NET keeps its commands and drops the project files (issue 237)");
        var dotnet = new SetupAnswers { Language = ProjectLanguage.DotNet, ProjectFile = @"App\App.csproj", TestProject = @"tests\App.Tests.csproj", BuildCommand = "make", TestCommand = "make test" }.KeepLanguageAnswers();
        check(dotnet.ProjectFile == @"App\App.csproj" && dotnet.TestProject == @"tests\App.Tests.csproj" && dotnet.BuildCommand == "" && dotnet.TestCommand == "",
            "Wizard answers: .NET keeps its project files and drops the commands (issue 237)");

        // A manifest written with the other language's answers, as multifariousWP's was
        var stray = new SetupAnswers { Owner = "example-org", Name = "example-app", Language = ProjectLanguage.Other, ProjectFile = @"App\App.csproj", TestProject = @"tests\App.Tests.csproj", BuildCommand = "make", TestCommand = "make test" };
        var manifest = ConventionContent.ManifestFor(stray, new BoardReference("example-org", 3), null, new DateTime(2026, 12, 16));
        var back = SetupAnswers.FromManifest(manifest, new RepositorySettings { Owner = "example-org", Name = "example-app" }, new ScanFacts());
        check(back.ProjectFile == "" && back.TestProject == "" && back.BuildCommand == "make" && !ConventionContent.ManifestReflects(manifest, back),
            "Wizard answers: a manifest read back drops the other language's answers, so a rerun writes it again without them (issue 237)");

        // The wizard: a second repository from Scan starts from its own answers, not the first one's
        var shell = new StubShell(new Workspace(new Settings(), new RecordingRunner()));
        var wizard = new NewRepositoryScreen(shell);
        var first = new ScanFacts
        {
            Folder = @"C:\Users\example\GIT\first", OwnerAndName = "example-org/first", IsGitRepository = true,
            Files = ["First.sln", "App/App.csproj", "tests/App.Tests/App.Tests.csproj"],
            Details = new Models.GhRepositoryDetails { Private = true, Description = "The first" },
        };
        wizard.Prefill(first.Folder, first.OwnerAndName, first);
        check(wizard.ProjectBox.Text == @"App\App.csproj" && wizard.DescriptionBox.Text == "The first",
            "Wizard answers: from Scan, a .NET repository fills its project file and description");
        wizard.SelfTestBox.Text = "dotnet run -- --self-test";
        wizard.AllowedSecretsBox.Text = "App/Key.snk";
        wizard.NoBuildBox.Text = "";
        var second = new ScanFacts
        {
            Folder = @"C:\Users\example\GIT\second", OwnerAndName = "example-org/second", IsGitRepository = true,
            Files = ["README.md", "Makefile"],
            Details = new Models.GhRepositoryDetails { Private = true, Description = "The second" },
        };
        wizard.Prefill(second.Folder, second.OwnerAndName, second);
        check(wizard.ProjectBox.Text == "" && wizard.TestProjectBox.Text == "" && wizard.SelfTestBox.Text == "" && wizard.AllowedSecretsBox.Text == ""
            && wizard.DescriptionBox.Text == "The second" && wizard.NoBuildBox.Text == string.Join(Environment.NewLine, BuildSkip.ConventionPaths),
            "Wizard answers: a second repository from Scan doesn't keep the first one's answers (issue 237)");

        // Start over empties the boxes and goes back to the first language
        wizard.LanguageCombo.SelectedIndex = wizard.LanguageCombo.Items.Count - 1;
        wizard.BuildBox.Text = "make";
        wizard.DescriptionBox.Text = "Typed";
        wizard.StartOverButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(wizard.BuildBox.Text == "" && wizard.DescriptionBox.Text == "" && wizard.LanguageCombo.SelectedIndex == 0
            && wizard.FindName("WherePage") is FrameworkElement where && where.Visibility == Visibility.Visible,
            "Wizard answers: Start over empties the repository's boxes and goes back to .NET on the first page (issue 237)");
    }
}
