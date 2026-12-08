using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// The Triage screen (issue 112): which issues it lists and why, their order, the comment line, the line saying what
/// the list is made of, and the gh calls behind the mentions, the comment lines and a reply.
/// </summary>
public static partial class SelfTestRunner
{
    private static void TriageChecks(Action<bool, string> check)
    {
        static GhIssue Issue(int n, DateTime opened, params string[] labels)
            => new() { Number = n, Title = $"Issue {n}", CreatedAt = opened, Labels = [.. labels.Select(l => new GhLabel { Name = l })] };
        var day = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        var issues = new List<GhIssue>
        {
            Issue(1, day, "bug"),                           // in Backlog only
            Issue(2, day.AddDays(1), "Needs Decision"),     // the label, in another spelling
            Issue(3, day.AddDays(2)),                       // mentions you only
            Issue(4, day.AddDays(3), "needs decision"),     // in Backlog, labelled and mentioning you
            Issue(5, day.AddDays(4)),                       // in Todo, nothing else: not listed
            Issue(1, day, "bug"),                           // given twice
        };
        var columns = new Dictionary<int, string> { [1] = "Backlog", [4] = "backlog", [5] = "Todo" };
        int[] mentioned = [3, 4];

        var rows = Triage.Select(issues, columns, "", "needs decision", mentioned);
        check(rows.Select(r => r.Issue.Number).SequenceEqual([1, 2, 3, 4]),
            "Triage: lists the backlog column, the open-questions label and mentions, each issue once, and nothing else");
        check(rows[0].Reasons == TriageReason.Backlog && rows[1].Reasons == TriageReason.OpenQuestions && rows[2].Reasons == TriageReason.Mentioned
            && rows[3].Reasons == (TriageReason.Backlog | TriageReason.OpenQuestions | TriageReason.Mentioned),
            "Triage: each row records every reason it is listed, the column and label matched without regard to case");
        check(rows[0].Column == "Backlog" && rows[2].Column == "", "Triage: a row carries its board column, empty when not on the board");

        var noLabel = Triage.Select(issues, columns, "", "", mentioned);
        check(noLabel.Select(r => r.Issue.Number).SequenceEqual([1, 3, 4]) && noLabel.All(r => !r.Reasons.HasFlag(TriageReason.OpenQuestions)),
            "Triage: with no open-questions label set, the list is the backlog column and mentions only");
        var ownColumn = Triage.Select(issues, columns, "Todo", "", []);
        check(ownColumn.Select(r => r.Issue.Number).SequenceEqual([5]), "Triage: the profile's backlog column is used when it names one");
        check(Triage.Select(issues, new Dictionary<int, string>(), "", "", []).Count == 0, "Triage: no board read, no label and no mentions lists nothing");

        // Most recent activity first: the last comment, else when the issue was opened; then by number.
        var activity = new Dictionary<int, TriageActivity>
        {
            [1] = new(2, "alice", day.AddDays(10)),
            [2] = new(0, "", default),
        };
        check(Triage.Order(rows, activity).Select(r => r.Issue.Number).SequenceEqual([1, 4, 3, 2]),
            "Triage: ordered by the last comment, or else when opened, newest first");

        // Waiting on you (issue 147): the last comment by someone else; none isn't kept, not read is.
        var waiting = new Dictionary<int, TriageActivity>
        {
            [1] = new(2, "alice", day.AddDays(10)),     // someone else last: kept
            [2] = new(0, "", default),                  // no comments: not kept
            [3] = new(1, "Carol", day.AddDays(5)),      // your own, in another case: not kept
        };                                              // 4 not read: kept
        var ordered = Triage.Order(rows, waiting);
        check(Triage.WaitingOnYou(ordered, waiting, "carol").Select(r => r.Issue.Number).SequenceEqual([1, 4]),
            "Triage: the filter keeps issues whose last comment is someone else's and those not read, in the list's order");
        check(Triage.WaitingOnYou(ordered, waiting, "").Count == ordered.Count && Triage.WaitingOnYou([], waiting, "carol").Count == 0,
            "Triage: with no login known the filter keeps every issue, and an empty list stays empty");

        // The filter box (issue 202): number, title or labels, every word, without regard to case.
        var filtered = new GhIssue { Number = 42, Title = "Export the feedback report", Labels = [new GhLabel { Name = "needs decision" }, new GhLabel { Name = "feature" }] };
        check(Triage.MatchesText(filtered, "") && Triage.MatchesText(filtered, "   "), "Triage filter: empty text matches every issue");
        check(Triage.MatchesText(filtered, "FEEDBACK") && Triage.MatchesText(filtered, "port"), "Triage filter: a word in the title matches, without regard to case");
        check(Triage.MatchesText(filtered, "decision") && Triage.MatchesText(filtered, "Feature"), "Triage filter: a word in a label matches");
        check(Triage.MatchesText(filtered, "42") && Triage.MatchesText(filtered, "#42") && !Triage.MatchesText(filtered, "#43"),
            "Triage filter: the number matches with or without #");
        check(Triage.MatchesText(filtered, "export decision #42") && !Triage.MatchesText(filtered, "export bug"),
            "Triage filter: every word typed must match, in the title, the labels or the number");
        check(!Triage.MatchesText(filtered, "import") && !Triage.MatchesText(Issue(7, day), "feature"), "Triage filter: an issue without the text is left out");
        check(Triage.ShowingText(3, 8, false, false) == "" && Triage.ShowingText(3, 8, true, false) == string.Format(Strings.Triage_Showing, 3, 8)
            && Triage.ShowingText(3, 8, false, true) == string.Format(Strings.Triage_ShowingMatches, 3, 8) && Triage.ShowingText(0, 8, true, true) == string.Format(Strings.Triage_ShowingBoth, 0, 8),
            "Triage filter: the line under the list says how many of how many are shown, and by which filter");

        check(Triage.ActivityText(null, "") == "" && Triage.ActivityText(new(0, "", default), "") == Strings.Triage_NoComments
            && Triage.ActivityText(new(1, "bob", day), "1 December 2026") == "1 comment, last by bob on 1 December 2026"
            && Triage.ActivityText(new(3, "", day), "1 December 2026") == "3 comments, last by Someone on 1 December 2026",
            "Triage: the comment line counts the comments and names the last author and date, and is empty when not read");
        var replied = Triage.ActivityOf([new GhIssueComment { Author = new GhUser { Login = "alice" }, CreatedAt = day }, new GhIssueComment { Author = new GhUser { Login = "bob" }, CreatedAt = day.AddHours(2) }]);
        check(replied == new TriageActivity(2, "bob", day.AddHours(2)) && Triage.ActivityOf([]) == new TriageActivity(0, "", default),
            "Triage: a reply's fresh read gives the row its new count and last author");

        check(Triage.SourcesText(true, "", "needs decision").Contains("Backlog", StringComparison.Ordinal) && Triage.SourcesText(true, "", "needs decision").Contains("needs decision", StringComparison.Ordinal)
            && Triage.SourcesText(true, "Inbox", "").Contains("Inbox", StringComparison.Ordinal) && Triage.SourcesText(true, "Inbox", "").Contains("Settings", StringComparison.Ordinal)
            && !Triage.SourcesText(false, "", "needs decision").Contains("column", StringComparison.Ordinal) && Triage.SourcesText(false, "", "") == Strings.Triage_FromMentions,
            "Triage: the line above the list names the column only when the board was read, and points to Settings when no label is set");
        check(Triage.ReasonTexts(TriageReason.Mentioned | TriageReason.Backlog).SequenceEqual([Strings.Triage_InBacklog, Strings.Triage_MentionsYou]),
            "Triage: the reason tags come in a fixed order");

        // The gh calls.
        var repo = SampleRepository("example-org", "example-app");
        var mentions = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "[{\"number\":3},{\"number\":4}]") };
        var found = GitHubFor(mentions, repo).MentionedIssuesAsync(CancellationToken.None).GetAwaiter().GetResult();
        check(found.SequenceEqual([3, 4]) && mentions.Calls.Count == 1 && mentions.Calls[0].Is("issue", "list", "--search", "mentions:@me", "--state", "open")
            && mentions.Calls[0].Arguments.SkipWhile(a => a != "-R").Skip(1).FirstOrDefault() == "example-org/example-app",
            "Triage: mentions come from one gh issue list --search mentions:@me call in the repository");

        const string graphql = """
            {"i3":{"comments":{"totalCount":0,"nodes":[]}},
             "i4":{"comments":{"totalCount":5,"nodes":[{"createdAt":"2026-12-03T16:05:00Z","author":{"login":"bob"}}]}},
             "i9":null}
            """;
        var reads = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, graphql) };
        var read = GitHubFor(reads, repo).IssueActivityAsync([3, 4, 9], CancellationToken.None).GetAwaiter().GetResult();
        var query = reads.Calls.FirstOrDefault()?.Arguments.FirstOrDefault(a => a.StartsWith("query=", StringComparison.Ordinal)) ?? "";
        check(reads.Calls.Count == 1 && reads.Calls[0].Is("api", "graphql") && reads.Calls[0].Arguments.Contains("owner=example-org") && reads.Calls[0].Arguments.Contains("name=example-app")
            && query.Contains("i3: issue(number: 3)", StringComparison.Ordinal) && query.Contains("i9: issue(number: 9)", StringComparison.Ordinal) && query.Contains("comments(last: 1)", StringComparison.Ordinal),
            "Triage: the comment lines come from one GraphQL call with an alias per listed issue, reading the last comment only");
        check(read.Count == 2 && read[3] == new TriageActivity(0, "", default) && read[4] == new TriageActivity(5, "bob", new DateTime(2026, 12, 3, 16, 5, 0, DateTimeKind.Utc)),
            "Triage: each issue's count and last comment are read, and an issue GitHub gives no answer for is left out");
        var many = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "{}") };
        GitHubFor(many, repo).IssueActivityAsync([.. Enumerable.Range(1, Services.GitHubService.ActivityBatch + 1)], CancellationToken.None).GetAwaiter().GetResult();
        var none = new RecordingRunner();
        GitHubFor(none, repo).IssueActivityAsync([], CancellationToken.None).GetAwaiter().GetResult();
        var failed = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Fail(exe, a, "HTTP 502") };
        check(many.Calls.Count == 2 && none.Calls.Count == 0 && GitHubFor(failed, repo).IssueActivityAsync([1], CancellationToken.None).GetAwaiter().GetResult().Count == 0,
            "Triage: a long list is read in batches, an empty one not at all, and a failed read leaves the lines out rather than stopping the list");

        var reply = new RecordingRunner();
        GitHubFor(reply, repo).CommentOnIssueAsync(4, "Option two, please.\n\nWith \"quotes\".\n", CancellationToken.None).GetAwaiter().GetResult();
        check(reply.Calls.Count == 1 && reply.Calls[0].Is("issue", "comment", "4", "--body-file") && reply.Calls[0].FileContent == "Option two, please.\n\nWith \"quotes\".\n"
            && reply.Calls[0].Arguments.SkipWhile(a => a != "-R").Skip(1).FirstOrDefault() == "example-org/example-app",
            "Triage: a reply is posted with gh issue comment --body-file, as written, in the repository");
    }

    /// <summary>Record decision and Make ready (issue 113): the comment, the refusals, the priority labels, the ready column and the role.</summary>
    private static void TriageDecisionChecks(Action<bool, string> check)
    {
        var lines = Triage.DecisionLines("1. Option two\r\n\r\n2) The label stays   \n  Docs follow later  \n");
        check(lines.SequenceEqual(["Option two", "The label stays", "Docs follow later"]),
            "Decision: one decision per line, blank lines dropped and a number already written removed");
        var date = new DateTime(2026, 12, 4, 18, 30, 0);
        check(Triage.DecisionComment("Decided", " alice and bob ", date, lines) == "Decided (alice and bob, 2026-12-04):\n\n1. Option two\n2. The label stays\n3. Docs follow later\n",
            "Decision: the comment is the wording, the names and the date, then the decisions numbered");
        check(Triage.DecisionComment("Agreed", "", date, ["One"]) == "Agreed (2026-12-04):\n\n1. One\n",
            "Decision: with no names the heading has the date alone, in the repository's wording");
        check(Triage.DecisionComment("Decided", "alice", date, []) == "" && Triage.DecisionComment(" ", "alice", date, ["One"]) == "" && Triage.DecisionLines(" \n\n").Count == 0,
            "Decision: an empty decision, or no wording, gives no comment, so nothing is posted");

        check(Triage.OpenQuestionsOn(["bug", "Needs Decision"], "needs decision") == "Needs Decision" && Triage.OpenQuestionsOn(["bug"], "needs decision") == ""
            && Triage.OpenQuestionsOn(["needs decision"], "") == "",
            "Decision: the open-questions label is found in the issue's own spelling, and only when one is set");

        check(Triage.MakeReadyRefusal(["needs decision"], "needs decision", false, "P1") == string.Format(Strings.Triage_RefuseOpenQuestions, "needs decision"),
            "Make ready: refuses while the open-questions label is on the issue, naming it");
        check(Triage.MakeReadyRefusal(["bug"], "needs decision", true, "") == Strings.Triage_RefuseNoPriority
            && Triage.MakeReadyRefusal(["bug"], "needs decision", true, "P1") == "" && Triage.MakeReadyRefusal(["bug"], "", false, "") == "",
            "Make ready: refuses with no priority only where one is needed, and otherwise goes ahead");

        IReadOnlyList<string> priorities = ["P1", "P2", "P3"];
        var (add, remove) = Triage.PriorityChanges(["bug", "p2"], priorities, "P1");
        check(add.SequenceEqual(["P1"]) && remove.SequenceEqual(["p2"]), "Make ready: the chosen priority is added and the issue's other priority removed, in its spelling");
        var (same, none) = Triage.PriorityChanges(["P1"], priorities, "p1");
        var (nothing, untouched) = Triage.PriorityChanges(["P2"], priorities, "");
        check(same.Count == 0 && none.Count == 0 && nothing.Count == 0 && untouched.Count == 0,
            "Make ready: a priority the issue already has, or no choice, changes no label");

        check(BoardColumns.ReadyFor("Ready to go", ["Todo"]) == "Ready to go" && BoardColumns.ReadyFor("", ["Backlog", "Todo", "ready"]) == "ready"
            && BoardColumns.ReadyFor("", ["Backlog", "To do"]) == "To do" && BoardColumns.ReadyFor("", ["Backlog", "Done"]) == "",
            "Make ready: the card goes to the profile's ready column, else the board's Ready, Todo or To do, and nowhere on a board with none");

        check(!Roles.CanTriage(Role.Read) && Roles.CanTriage(Role.Triage) && Roles.CanTriage(Role.Write) && Roles.CanTriage(Role.Admin) && Roles.CanTriage(Role.Unknown),
            "Triage: Record decision and Make ready need triage access or above; a role not read greys out nothing");

        var repo = SampleRepository("example-org", "example-app");
        var edit = new RecordingRunner();
        GitHubFor(edit, repo).EditLabelsAsync(7, ["P1"], ["P2", "needs decision"], CancellationToken.None).GetAwaiter().GetResult();
        var idle = new RecordingRunner();
        GitHubFor(idle, repo).EditLabelsAsync(7, [], [], CancellationToken.None).GetAwaiter().GetResult();
        check(edit.Calls.Count == 1 && edit.Calls[0].Arguments.SequenceEqual(["issue", "edit", "7", "--add-label", "P1", "--remove-label", "P2", "--remove-label", "needs decision", "-R", "example-org/example-app"])
            && idle.Calls.Count == 0,
            "Triage: labels change in one gh issue edit call in the repository, and not at all when nothing changes");

        var older = Settings.Parse("""{"repositories":[{"owner":"o","name":"n"}]}""").Repositories[0];
        var newer = Settings.Parse("""{"repositories":[{"owner":"o","name":"n","decisionWording":"Decided","readyNeedsPriority":true,"openQuestionsLabel":"needs decision"}]}""").Repositories[0];
        check(older.DecisionWording == "" && !older.ReadyNeedsPriority && older.OpenQuestionsLabel == ""
            && newer.DecisionWording == "Decided" && newer.ReadyNeedsPriority && newer.OpenQuestionsLabel == "needs decision",
            "Triage: the settings read back, and an entry saved before them has none of them");
    }
}
