using DesignatedDriver.Helpers;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// An issue's comments (issue 111): read with one gh issue view call, oldest first, and dated as the card dates the
/// issue.
/// </summary>
public static partial class SelfTestRunner
{
    private static void IssueCommentChecks(Action<bool, string> check)
    {
        const string json = """
            {"comments":[
              {"author":{"login":"bob"},"body":"Agreed: option **two**.","createdAt":"2026-12-03T16:05:00Z"},
              {"author":{"login":"alice"},"body":"Two options:\n\n1. One\n2. Two","createdAt":"2026-12-03T09:30:00Z"}
            ]}
            """;
        var recorder = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, json) };
        var comments = GitHubFor(recorder, SampleRepository("example-org", "example-app")).IssueCommentsAsync(42, CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 1 && recorder.Calls[0].Is("issue", "view", "42", "--json", "comments")
            && recorder.Calls[0].Arguments.SkipWhile(a => a != "-R").Skip(1).FirstOrDefault() == "example-org/example-app",
            "Comments: one gh issue view --json comments call for the picked issue, in its repository");
        check(comments is [{ Author.Login: "alice" }, { Author.Login: "bob", Body: "Agreed: option **two**." }] && comments[0].CreatedAt == new DateTime(2026, 12, 3, 9, 30, 0, DateTimeKind.Utc),
            "Comments: they come oldest first, with author, body and time");
        check(IssueBodyView.Date(new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc)) == "3 December 2026" && IssueBodyView.Date(default) == "",
            "Comments: dated as the issue card dates the issue, and not at all when unknown");
        var none = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, "{\"comments\":[]}") };
        check(GitHubFor(none, SampleRepository()).IssueCommentsAsync(7, CancellationToken.None).GetAwaiter().GetResult().Count == 0,
            "Comments: an issue with none gives an empty list, so the card shows no section");
    }
}
