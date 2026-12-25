using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Screens;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Check's sections (issue 249): what to put right, what is the user's choice and what is for information are listed and
/// counted apart, and Tick all leaves the user's choices alone.
/// </summary>
public static partial class SelfTestRunner
{
    private static void CheckSectionsChecks(Action<bool, string> check)
    {
        const string hook = "file:.githooks/pre-push", guide = "file:CONTRIBUTING.md", form = "file:.github/ISSUE_TEMPLATE/feature.yml";
        var (facts, expected, actual) = TidyRepository();

        // Something to put right: an edited hook and a missing label
        var toPutRight = new Dictionary<string, string>(actual, StringComparer.OrdinalIgnoreCase) { [".githooks/pre-push"] = actual[".githooks/pre-push"].Replace("exit 1", "exit 0") };
        var fewerLabels = Clone(facts);
        fewerLabels.Labels = facts.Labels.Where(l => l.Name != "blocked").ToList();

        // Something that is the project's choice: an edited CONTRIBUTING.md and a missing issue form
        var choices = new Dictionary<string, string>(actual, StringComparer.OrdinalIgnoreCase) { ["CONTRIBUTING.md"] = actual["CONTRIBUTING.md"] + "\n## 11. Our own rules\n" };
        choices.Remove(".github/ISSUE_TEMPLATE/feature.yml");
        var noForm = Clone(facts);
        noForm.Files = facts.Files.Where(f => f != ".github/ISSUE_TEMPLATE/feature.yml").ToList();

        // Both at once
        var all = new Dictionary<string, string>(choices, StringComparer.OrdinalIgnoreCase) { [".githooks/pre-push"] = toPutRight[".githooks/pre-push"] };
        var allFacts = Clone(noForm);
        allFacts.Labels = fewerLabels.Labels;

        var both = Drift(allFacts, expected, all);
        var onlyRight = Drift(fewerLabels, expected, toPutRight);
        var onlyChoice = Drift(noForm, expected, choices);
        var clean = Drift(facts, expected, actual);

        static IEnumerable<string> Keys(DriftReport report, DriftSection section) => report.Sections.Where(s => s.Section == section).SelectMany(s => s.Steps).SelectMany(g => g).Select(i => i.Key).OrderBy(k => k);
        check(both.Sections.Select(s => s.Section).SequenceEqual([DriftSection.PutRight, DriftSection.YourChoice, DriftSection.Information])
            && Keys(both, DriftSection.PutRight).SequenceEqual(new[] { hook, "label:blocked" }.OrderBy(k => k))
            && Keys(both, DriftSection.YourChoice).SequenceEqual(new[] { form, guide }.OrderBy(k => k))
            && Keys(both, DriftSection.Information).SequenceEqual(["pushprotection", "ruleset"]),
            "Check sections: ticked items are to put right, unticked ones are your choice, and those that can't be applied are for information (issue 249)");
        check(both.Sections[0].Steps.Select(g => g.Key).SequenceEqual([SetupStep.Labels, SetupStep.Files]) && both.Sections[1].Steps.Select(g => g.Key).SequenceEqual([SetupStep.Files]),
            "Check sections: the set-up steps stay as headings inside each section, in order (issue 249)");
        check(both.Items.Count == both.Sections.Sum(s => s.Steps.Sum(g => g.Count())) && both.PutRightCount + both.YourChoiceCount == both.Count,
            "Check sections: every item is in one section, and the two counts add up to the differences (issue 249)");
        check(clean.Sections.Select(s => s.Section).SequenceEqual([DriftSection.Information]) && !onlyRight.Sections.Any(s => s.Section == DriftSection.YourChoice) && !onlyChoice.Sections.Any(s => s.Section == DriftSection.PutRight),
            "Check sections: an empty section isn't listed (issue 249)");

        check(both.Summary == "2 to put right, 2 your choice" && onlyRight.Summary == "2 to put right" && onlyChoice.Summary == "Nothing to put right, 2 your choice" && clean.Summary == "In step with convention v1",
            $"Check sections: the summary counts what to put right and your choice apart ({both.Summary}; {onlyChoice.Summary}) (issue 249)");
        check(onlyChoice.NothingToPutRight && !onlyChoice.IsClean && clean.NothingToPutRight && !both.NothingToPutRight && !onlyRight.NothingToPutRight,
            "Check sections: with only your choice left there is nothing to put right, but the repository isn't in step (issue 249)");

        // An older convention: the counts follow when there are any
        var older = TidyManifest();
        older.ConventionVersion = 0;
        var olderBoth = Drift(allFacts, expected, all, older);
        var olderOnly = Drift(facts, expected, actual, older);
        check(olderBoth.Summary == "On convention v0; v1 is available. 2 to put right, 2 your choice" && olderOnly.Summary == "On convention v0; v1 is available" && !olderOnly.NothingToPutRight,
            "Check sections: an older convention is named first, then the counts when there are any (issue 249)");

        if (Application.Current is null)
        {
            check(true, "Check sections: no WPF application, so the screen checks were skipped");
            return;
        }
        var current = new RepositorySettings { Owner = "example-org", Name = "example-app" };
        var workspace = new Workspace(new Settings { Current = "example-org/example-app", Repositories = [current] }, new RecordingRunner());
        var screen = new CheckScreen(new StubShell(workspace));
        IEnumerable<string> Headings(AutomationHeadingLevel level) => screen.ItemsPanel.Children.OfType<TextBlock>().Where(t => AutomationProperties.GetHeadingLevel(t) == level).Select(t => t.Text);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        bool Selected(params string[] keys) => screen.SelectedKeys.OrderBy(k => k).SequenceEqual(keys.OrderBy(k => k));

        screen.ShowReport(both);
        check(Headings(AutomationHeadingLevel.Level2).SequenceEqual([Strings.Check_Section_PutRight, Strings.Check_Section_YourChoice, Strings.Check_Section_Information])
            && Headings(AutomationHeadingLevel.Level3).Count() == both.Sections.Sum(s => s.Steps.Count),
            "Check sections: the screen shows each section and step as a heading a screen reader can move to (issue 249)");
        check(Selected(hook, "label:blocked"), "Check sections: the screen starts with what to put right ticked and nothing else (issue 249)");

        Click(screen.UntickAllButton);
        bool cleared = Selected();
        Click(screen.TickAllButton);
        check(cleared && Selected(hook, "label:blocked"), "Check sections: Tick all to put right leaves your choice unticked (issue 249)");

        var guideText = both.Items.Single(i => i.Key == guide).Text;
        screen.ItemsPanel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<CheckBox>()).Single(b => AutomationProperties.GetName(b) == guideText).IsChecked = true;
        Click(screen.TickAllButton);
        bool kept = Selected(hook, "label:blocked", guide);
        Click(screen.UntickAllButton);
        check(kept && Selected() && !screen.ApplyButton.IsEnabled, "Check sections: a choice ticked by hand stays ticked after Tick all, and Untick all clears every box (issue 249)");

        screen.ShowReport(onlyChoice);
        check(ReferenceEquals(screen.SummaryNotice.Style, Application.Current.FindResource("SuccessNoticeStyle")) && screen.SummaryTitle.Text == onlyChoice.Summary && screen.SummaryText.Text == Strings.Check_ChoiceText
            && screen.ApplyPanel.Visibility == Visibility.Visible && !screen.ApplyButton.IsEnabled,
            "Check sections: with only your choice left the notice is green and Apply waits for a tick (issue 249)");

        // Tick all to put right shows only when there is something for it to tick
        bool hiddenForChoices = screen.TickAllButton.Visibility == Visibility.Collapsed && screen.UntickAllButton.Visibility == Visibility.Visible;
        screen.ShowReport(olderOnly);
        bool hiddenForOlder = screen.TickAllButton.Visibility == Visibility.Collapsed && screen.ApplyPanel.Visibility == Visibility.Visible;
        screen.ShowReport(onlyRight);
        check(hiddenForChoices && hiddenForOlder && screen.TickAllButton.Visibility == Visibility.Visible,
            "Check sections: Tick all to put right is hidden when nothing is to put right, and back when something is (issue 251)");
        check(Strings.Check_Cli_Usage.Contains("--all ticks what is under " + Strings.Check_Section_YourChoice, StringComparison.Ordinal),
            "Check sections: the usage text of --check names the section --all ticks (issue 251)");
    }
}
