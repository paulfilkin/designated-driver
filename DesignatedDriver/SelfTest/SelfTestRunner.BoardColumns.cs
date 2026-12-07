using System.IO;
using System.Text.Json;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Set-up and Check add Backlog and In review to the board's Status field (issue 154): which columns a board lacks,
/// the list written back, the request, and the board step in a set-up and in an apply from Check.
/// </summary>
public static partial class SelfTestRunner
{
    private static void BoardColumnsChecks(Action<bool, string> check)
    {
        // Which columns a board lacks
        check(ConventionBoard.ColumnsToAdd(["Todo", "In Progress", "Done"]).SequenceEqual(["Backlog", "In review"])
            && ConventionBoard.ColumnsToAdd(["backlog", "Todo", "In Progress", "IN REVIEW", "Done"]).Count == 0
            && ConventionBoard.ColumnsToAdd(["Backlog", "Todo", "In Progress", "Done"]).SequenceEqual(["In review"]),
            "Board columns: GitHub's own three lack Backlog and In review; a column is found whatever its case");
        check(ConventionBoard.ColumnsToAdd(["Todo", "Ready", "In progress", "Done"]).SequenceEqual(["In review"])
            && ConventionBoard.ColumnsToAdd(["To do", "Ready", "In progress", "In review", "Done"]).Count == 0
            && ConventionBoard.ColumnsToAdd(["Ready", "In progress", "Done"]).SequenceEqual(["Backlog", "In review"]),
            "Board columns: a board with both Ready and Todo gets no Backlog, since Todo is its backlog; Ready alone still gets one");

        // The list written back
        StatusOption[] github =
        [
            new("a", "Todo", "GREEN", "This item hasn't been started"),
            new("b", "In Progress", "YELLOW", "This is actively being worked on"),
            new("c", "Done", "PURPLE", "This has been completed"),
        ];
        var made = ConventionBoard.WithAddedColumns(github);
        check(made.Select(o => o.Name).SequenceEqual(["Backlog", "Todo", "In Progress", "In review", "Done"]),
            "Board columns: a new board gets Backlog, Todo, In Progress, In review and Done, in that order");
        check(made.Where(o => o.Id.Length > 0).SequenceEqual(github) && made.Where(o => o.Id.Length == 0).Select(o => o.Name).SequenceEqual(["Backlog", "In review"])
            && made.Where(o => o.Id.Length == 0).All(o => o.Color.Length > 0 && o.Description.Length > 0),
            "Board columns: Todo, In Progress and Done go back with their ids, colours and descriptions; only the new two have no id");

        StatusOption[] extras = [new("1", "Ideas", "PINK", ""), new("2", "todo", "GREEN", ""), new("3", "Blocked", "RED", "Waiting"), new("4", "In progress", "YELLOW", ""), new("5", "QA", "ORANGE", ""), new("6", "Done", "PURPLE", ""), new("7", "Archived", "GRAY", "")];
        var kept = ConventionBoard.WithAddedColumns(extras);
        check(kept.Select(o => o.Name).SequenceEqual(["Backlog", "Ideas", "todo", "Blocked", "In progress", "In review", "QA", "Done", "Archived"])
            && kept.Where(o => o.Id.Length > 0).SequenceEqual(extras),
            "Board columns: columns a board already has, extra ones included, keep their ids, names and order");

        StatusOption[] readyAndTodo = [new("1", "Todo", "GRAY", ""), new("2", "Ready", "BLUE", ""), new("3", "In progress", "YELLOW", ""), new("4", "Done", "GREEN", "")];
        check(ConventionBoard.WithAddedColumns(readyAndTodo).Select(o => o.Name).SequenceEqual(["Todo", "Ready", "In progress", "In review", "Done"]),
            "Board columns: a board with both Ready and Todo gets In review and no Backlog");
        check(ConventionBoard.WithAddedColumns([new("1", "Backlog", "GRAY", ""), new("2", "Todo", "GREEN", ""), new("3", "Done", "PURPLE", "")]).Select(o => o.Name).SequenceEqual(["Backlog", "Todo", "In review", "Done"])
            && ConventionBoard.WithAddedColumns([new("1", "Backlog", "GRAY", ""), new("2", "Todo", "GREEN", "")]).Select(o => o.Name).SequenceEqual(["Backlog", "Todo", "In review"]),
            "Board columns: with no In Progress column In review goes before Done, and with neither it goes last");
        StatusOption[] full = [new("1", "Backlog", "GRAY", ""), .. github, new("9", "In Review", "BLUE", "")];
        check(ConventionBoard.WithAddedColumns(full).SequenceEqual(full), "Board columns: a board with both columns is written back as it is");

        // The request
        using (var body = JsonDocument.Parse(GitHubService.BoardColumnsRequest("PVTSSF_1", made)))
        {
            var input = body.RootElement.GetProperty("variables").GetProperty("input");
            var options = input.GetProperty("singleSelectOptions").EnumerateArray().ToList();
            check(body.RootElement.GetProperty("query").GetString()!.Contains("updateProjectV2Field(input: $input)", StringComparison.Ordinal) && input.GetProperty("fieldId").GetString() == "PVTSSF_1" && options.Count == 5,
                "Board columns request: one updateProjectV2Field call, with the field's id and all five options as variables");
            check(options[1].GetProperty("id").GetString() == "a" && options[2].GetProperty("id").GetString() == "b" && options[4].GetProperty("id").GetString() == "c"
                && !options[0].TryGetProperty("id", out _) && !options[3].TryGetProperty("id", out _)
                && options.All(o => o.GetProperty("name").GetString()!.Length > 0 && o.GetProperty("color").GetString()!.Length > 0 && o.TryGetProperty("description", out _)),
                "Board columns request: the options the board has carry their ids, the new ones carry none, and each has a name, colour and description");
        }

        // The read and the write through gh
        var board = new BoardReference("example-org", 5);
        const string fieldJson = "{\"id\":\"PVTSSF_1\",\"options\":[{\"id\":\"a\",\"name\":\"Todo\",\"color\":\"GREEN\",\"description\":\"Not started\"},{\"id\":\"b\",\"name\":\"In Progress\",\"color\":\"YELLOW\",\"description\":\"\"},{\"id\":\"c\",\"name\":\"Done\",\"color\":\"PURPLE\",\"description\":\"\"}]}";
        const string afterJson = "[{\"id\":\"d\",\"name\":\"Backlog\"},{\"id\":\"a\",\"name\":\"Todo\"},{\"id\":\"b\",\"name\":\"In Progress\"},{\"id\":\"e\",\"name\":\"In review\"},{\"id\":\"c\",\"name\":\"Done\"}]";
        RecordingRunner Gh(string field, string after) => new()
        {
            Respond = (exe, a) => a.Contains("--input") ? RecordingRunner.Ok(exe, a, after) : a.Contains("field=Status") ? RecordingRunner.Ok(exe, a, field) : null,
        };

        var writing = Gh(fieldJson, afterJson);
        var names = GitHubFor(writing, SampleRepository("example-org", "example-app")).AddBoardColumnsAsync(board, CancellationToken.None).GetAwaiter().GetResult();
        var write = writing.Calls.FirstOrDefault(c => c.Arguments.Contains("--input"));
        check(names.SequenceEqual(["Backlog", "Todo", "In Progress", "In review", "Done"]) && writing.Calls.Count == 2 && writing.Calls[0].Arguments.Contains("owner=example-org") && writing.Calls[0].Arguments.Contains("number=5"),
            "Board columns: the Status field is read for the board's owner and number, then written once, and the board's columns come back");
        check(write is not null && write.Is("api", "graphql", "--input", "-") && write.StandardInput is { } sent && sent.Contains("\"fieldId\":\"PVTSSF_1\"", StringComparison.Ordinal)
            && sent.Contains("\"id\":\"a\"", StringComparison.Ordinal) && sent.Contains("\"name\":\"Backlog\"", StringComparison.Ordinal) && !write.Line.Contains("Backlog", StringComparison.Ordinal),
            "Board columns: the query and its variables go in on standard input, not on the command line");

        var nothing = Gh(fieldJson.Replace("\"name\":\"Todo\"", "\"name\":\"Backlog\"").Replace("\"name\":\"Done\"", "\"name\":\"In review\""), afterJson);
        var unchanged = GitHubFor(nothing, SampleRepository("example-org", "example-app")).AddBoardColumnsAsync(board, CancellationToken.None).GetAwaiter().GetResult();
        check(unchanged.SequenceEqual(["Backlog", "In Progress", "In review"]) && nothing.Calls.Count == 1, "Board columns: nothing is written to a board that lacks neither column");

        string Refusal(RecordingRunner runner)
        {
            try { GitHubFor(runner, SampleRepository("example-org", "example-app")).AddBoardColumnsAsync(board, CancellationToken.None).GetAwaiter().GetResult(); return ""; }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        check(Refusal(Gh(fieldJson, afterJson.Replace("\"id\":\"a\"", "\"id\":\"z\""))) == string.Format(Strings.Setup_BoardIdsChanged, 5, "Todo"),
            "Board columns: an option that comes back under another id fails the step and names the column, so the board's workflows are checked");
        check(Refusal(Gh("null", afterJson)) == string.Format(Strings.Setup_BoardNoStatus, 5), "Board columns: a board with no Status field fails the step and says so");

        // Scan and Check
        ScanFacts Facts(IReadOnlyList<string> columns, bool setUp)
        {
            var (facts, _, _) = TidyRepository();
            // A plain github.com origin: the sample's SSH alias is GitHub only where ~/.ssh/config defines it, and the verdict depends on it.
            facts.OriginUrl = "git@github.com:paulfilkin/example.git";
            facts.LinkedBoards = [new ScanBoard(7, "example", "https://github.com/users/paulfilkin/projects/7", columns)];
            if (!setUp) facts.Manifest = null;
            return facts;
        }
        var offer = string.Format(Strings.Board_AddColumns, "Backlog and In review", 7);
        var lacking = ScanRules.Assess(Facts(["Todo", "In Progress", "Done"], setUp: true));
        check(lacking.Findings.SingleOrDefault(f => f.Code == ScanCode.AddBoardColumns) is { Severity: ScanSeverity.Change, Step: SetupStep.Board } finding && finding.Text == offer && offer == "Add Backlog and In review to board 7",
            "Scan: a board in use without Backlog and In review is a Change on the Board step that names the columns and the board");
        check(lacking.Verdict == ScanVerdict.AlreadySetUp && ScanRules.Assess(Facts(["Todo", "In Progress", "Done"], setUp: false)).Verdict == ScanVerdict.Convertible,
            "Scan: the offer alone leaves a repository that is already set up as already set up");
        check(!ScanRules.Assess(Facts(["Backlog", "Todo", "In Progress", "In review", "Done"], setUp: true)).Has(ScanCode.AddBoardColumns)
            && ScanRules.Assess(Facts(["Todo", "Ready", "In progress", "Done"], setUp: true)).Findings.Single(f => f.Code == ScanCode.AddBoardColumns).Text == string.Format(Strings.Board_AddColumns, "In review", 7),
            "Scan: a board with both columns gets no offer, and one with Ready and Todo is offered In review alone");

        var (tidy, expected, actual) = TidyRepository();
        var drifted = Clone(tidy);
        drifted.LinkedBoards = [new ScanBoard(7, "example", "https://github.com/users/paulfilkin/projects/7", ["Todo", "In Progress", "Done"])];
        var report = Drift(drifted, expected, actual);
        check(report.Actionable.SingleOrDefault() is { Key: DriftRules.BoardColumnsKey, Step: SetupStep.Board, Kind: DriftKind.Missing, TickedByDefault: false } item && item.Text == offer
            && Drift(tidy, expected, actual).IsClean,
            "Check: the missing columns are one item under Board, unticked since the board is in use; a board with both has none");
        check(PlanOutline.ForUpdate([DriftRules.BoardColumnsKey], false).SequenceEqual([SetupStep.Board]), "Check: ticking the columns item runs the board step alone");

        // The messages
        check(!Strings.Setup_DoneBoardSteps.Contains("Add Backlog", StringComparison.Ordinal) && Strings.Setup_DoneBoardSteps.Contains("Item added to project", StringComparison.Ordinal) && Strings.Setup_DoneBoardSteps.Contains("Auto-add", StringComparison.Ordinal)
            && Strings.Fix_BoardStep1.Contains("Item added to project", StringComparison.Ordinal) && Strings.Fix_BoardStep2.Contains("Auto-add to project", StringComparison.Ordinal)
            && !(Strings.Fix_BoardStep1 + Strings.Fix_BoardStep2).Contains("Status field", StringComparison.Ordinal),
            "Board steps: the message after set-up and Fix a problem name Item added and Auto-add, and no longer adding columns");

        // An apply from Check on a board in use
        var root = Path.Combine(Path.GetTempPath(), "designated-driver-columns-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "example");
        Directory.CreateDirectory(folder);
        try
        {
            var host = new FakeHost(folder, hasHistory: true) { ProjectCreated = true, Linked = true };
            var settings = new Settings { SavePath = Path.Combine(root, "settings.json") };
            settings.Repositories.Add(new RepositorySettings { Folder = @"C:\elsewhere", Owner = "paulfilkin", Name = "other" });
            settings.Repositories.Add(new RepositorySettings { Folder = folder, Owner = "paulfilkin", Name = "example", BoardOwner = "paulfilkin", BoardNumber = 7, ReadyColumn = "Todo" });
            settings.Current = "paulfilkin/other";
            var setup = new SetupService(new Workspace(settings, host.Runner));
            var answers = DotNetAnswers();
            answers.Source = SetupSource.ExistingFolder; answers.ExistingFolder = folder;
            drifted.Folder = folder;

            // Unticked: the board step isn't in the plan at all.
            check(setup.BuildUpdate(answers, drifted, report, []).Steps.Count == 0, "Check apply: with the columns item unticked there is no board step");

            var plan = setup.BuildUpdate(answers, drifted, report, [DriftRules.BoardColumnsKey]);
            check(plan.Steps.Single() is { Kind: SetupStep.Board } step && step.Detail == string.Format(Strings.Setup_Detail_BoardColumns, "Backlog and In review", 7),
                "Check apply: the board step says which columns it adds, to which board");
            bool ok = setup.RunAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
            var lines = host.Runner.Calls.Select(c => c.Line).ToList();
            check(ok && plan.Steps[0].State == StepState.Applied && host.ColumnsAdded && !lines.Any(l => l.StartsWith("gh project create", StringComparison.Ordinal) || l.StartsWith("gh project link", StringComparison.Ordinal)),
                ok ? "Check apply: the columns are added to the board in use; no board is created or linked" : $"Check apply of the columns failed: {plan.FailedStep?.Message}");
            check(plan.Steps[0].Message == string.Format(Strings.Setup_BoardIs, 7, "example", "Backlog, Todo, In Progress, In review and Done", "Todo", "In Progress"),
                "Check apply: the board step then names all five columns");
            var saved = Settings.Parse(File.ReadAllText(settings.SavePath!));
            check(saved.Find("paulfilkin/example") is { BacklogColumn: "Backlog", InReviewColumn: "In review", ReadyColumn: "Todo", BoardNumber: 7 } && saved.Current == "paulfilkin/other",
                "Check apply: the repository's Backlog and In review settings are filled, and nothing else about it or the current repository changes");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
