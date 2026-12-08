using DesignatedDriver.Core;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Review's account of what has happened since changes were requested (issue 201): which commits and comments are
/// new, merges marked, the link to the changes since, and the GraphQL call behind them.
/// </summary>
public static partial class SelfTestRunner
{
    private static void ReviewActivityChecks(Action<bool, string> check)
    {
        var day = new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);
        var review = new ActivityReview("R2", "paul", ReviewActivity.ChangesRequested, day, "c2");
        List<ActivityReview> reviews =
        [
            new("R1", "paul", ReviewActivity.ChangesRequested, day.AddDays(-1), "c1"),
            new("R0", "alice", "COMMENTED", day.AddHours(-2), "c2"),
            review,
        ];
        List<ActivityCommit> before = [new("c1", "First go", "alice", day.AddDays(-2), false), new("c2", "Second go", "alice", day.AddDays(-1), false)];
        // The review's own text and line comment, made as it was sent, aren't new.
        List<ActivityComment> own =
        [
            new(ActivityCommentKind.Review, "paul", day, "Please rename it.", "", "R2"),
            new(ActivityCommentKind.Line, "paul", day.AddMinutes(-5), "This one.", "Core/A.cs", "R2"),
            new(ActivityCommentKind.Conversation, "alice", day.AddHours(-1), "Before the review.", "", ""),
        ];

        check(ReviewActivity.LatestChangesRequest(reviews) == review && ReviewActivity.LatestChangesRequest([reviews[1]]) is null
            && ReviewActivity.Since([reviews[1]], before, own) is null,
            "Review since: the latest changes-requested review is used, and with none there is nothing to show");

        var none = ReviewActivity.Since(reviews, before, own)!;
        check(none.IsEmpty && !none.HasFix && none.Review == review,
            "Review since: with no activity after the review, nothing is new, and the review's own text and line comments don't count");

        // A commit made before the review but pushed after it: found by the review's commit, not by its date.
        var commitOnly = ReviewActivity.Since(reviews, [.. before, new("c3", "Rename it", "alice", day.AddMinutes(-30), false)], own)!;
        check(commitOnly.Commits.Select(c => c.Oid).SequenceEqual(["c3"]) && commitOnly.Comments.Count == 0 && commitOnly.HasFix,
            "Review since: a commit after the review's commit is new, even when it was made before the review");

        var commentOnly = ReviewActivity.Since(reviews, before, [.. own, new(ActivityCommentKind.Conversation, "alice", day.AddHours(1), "Done in the next push?", "", ""),
            new(ActivityCommentKind.Line, "alice", day.AddMinutes(30), "Renamed here.", "Core/A.cs", "R3")])!;
        check(commentOnly.Commits.Count == 0 && !commentOnly.HasFix && !commentOnly.IsEmpty
            && commentOnly.Comments.Select(c => c.Text).SequenceEqual(["Renamed here.", "Done in the next push?"]),
            "Review since: comments after the review are new, line comments too, oldest first, and a comment alone isn't a fix");

        var mergeOnly = ReviewActivity.Since(reviews, [.. before, new("m1", "Merge branch 'main' into feature/1-x", "alice", day.AddHours(2), true)], own)!;
        check(mergeOnly.Commits.Count == 1 && mergeOnly.Commits[0].IsMerge && !mergeOnly.HasFix && !mergeOnly.IsEmpty,
            "Review since: a merge of main after the review is listed as a merge and isn't taken for a fix");

        var both = ReviewActivity.Since(reviews, [.. before, new("m1", "Merge main", "alice", day.AddHours(1), true), new("c3", "Rename it", "alice", day.AddHours(2), false)],
            [.. own, new(ActivityCommentKind.Conversation, "alice", day.AddHours(3), "Fixed.", "", "")])!;
        check(both.Commits.Select(c => c.Oid).SequenceEqual(["m1", "c3"]) && both.HasFix && both.Comments.Count == 1,
            "Review since: with commits and comments both are listed, and a commit besides the merge is a fix");

        // After a force push the review's commit is gone: commits made after the review are taken instead.
        var forced = ReviewActivity.Since(reviews, [new("n1", "Squashed", "alice", day.AddDays(-2), false), new("n2", "Rename it", "alice", day.AddHours(1), false)], own)!;
        check(forced.Commits.Select(c => c.Oid).SequenceEqual(["n2"]),
            "Review since: when the review's commit is no longer on the branch, commits made after the review are new");

        const string url = "https://github.com/example-org/example-app/pull/7";
        check(ReviewActivity.ChangesUrl(url, "c2", "c3") == url + "/files/c2..c3" && ReviewActivity.ChangesUrl(url, "", "c3") == url + "/files"
            && ReviewActivity.ChangesUrl(url, "c3", "c3") == url + "/files" && ReviewActivity.CommitUrl(url, "c3") == url + "/commits/c3",
            "Review since: the link opens the changes between the review's commit and the head, else the pull request's files");
        check(ReviewActivity.FirstLine("\n  Renamed it.  \nMore below.") == "Renamed it." && ReviewActivity.FirstLine(new string('a', 200)).Length == 120 && ReviewActivity.FirstLine("") == "",
            "Review since: a comment's row shows its first line, shortened when long");

        // The gh call: one GraphQL read of the pull request, parsed into reviews, commits and comments.
        const string graphql = """
            {"headRefOid":"c3",
             "reviews":{"nodes":[
               {"id":"R2","state":"CHANGES_REQUESTED","submittedAt":"2026-12-08T09:00:00Z","body":"Please rename it.","author":{"login":"paul"},"commit":{"oid":"c2"},
                "comments":{"nodes":[{"createdAt":"2026-12-08T08:55:00Z","body":"This one.","path":"Core/A.cs","author":{"login":"paul"}}]}},
               {"id":"R3","state":"COMMENTED","submittedAt":"2026-12-08T10:00:00Z","body":"","author":{"login":"alice"},"commit":{"oid":"c3"},
                "comments":{"nodes":[{"createdAt":"2026-12-08T09:59:00Z","body":"Renamed here.","path":"Core/A.cs","author":{"login":"alice"}}]}},
               {"id":"R4","state":"PENDING","submittedAt":null,"body":"","author":{"login":"paul"},"commit":null,
                "comments":{"nodes":[{"createdAt":"2026-12-08T11:00:00Z","body":"Draft.","path":"Core/A.cs","author":{"login":"paul"}}]}}]},
             "commits":{"nodes":[
               {"commit":{"oid":"c2","messageHeadline":"Second go","committedDate":"2026-12-07T09:00:00Z","parents":{"totalCount":1},"author":{"name":"Alice","user":{"login":"alice"}}}},
               {"commit":{"oid":"m1","messageHeadline":"Merge branch 'main'","committedDate":"2026-12-08T09:30:00Z","parents":{"totalCount":2},"author":{"name":"Alice","user":null}}},
               {"commit":{"oid":"c3","messageHeadline":"Rename it","committedDate":"2026-12-08T09:45:00Z","parents":{"totalCount":1},"author":{"name":"Alice","user":{"login":"alice"}}}}]},
             "comments":{"nodes":[{"createdAt":"2026-12-08T10:05:00Z","body":"Fixed.","author":{"login":"alice"}},{"createdAt":"2026-12-07T10:05:00Z","body":"Older.","author":{"login":"bob"}}]}}
            """;
        var repo = SampleRepository("example-org", "example-app");
        var reads = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, graphql) };
        var read = GitHubFor(reads, repo).ActivitySinceReviewAsync(7, CancellationToken.None).GetAwaiter().GetResult();
        var query = reads.Calls.FirstOrDefault()?.Arguments.FirstOrDefault(a => a.StartsWith("query=", StringComparison.Ordinal)) ?? "";
        check(reads.Calls.Count == 1 && reads.Calls[0].Is("api", "graphql") && reads.Calls[0].Arguments.Contains("owner=example-org") && reads.Calls[0].Arguments.Contains("name=example-app")
            && reads.Calls[0].Arguments.Contains("number=7") && query.Contains("pullRequest(number: $number)", StringComparison.Ordinal) && query.Contains("parents(first: 2)", StringComparison.Ordinal),
            "Review since: one GraphQL call reads the pull request's reviews, commits and comments");
        check(read is { } got && got.HeadOid == "c3" && got.Since.Review.Id == "R2" && got.Since.Review.CommitOid == "c2"
            && got.Since.Commits.Select(c => (c.Oid, c.IsMerge, c.Author)).SequenceEqual([("m1", true, "Alice"), ("c3", false, "alice")])
            && got.Since.Comments.Select(c => (c.Kind, c.Text)).SequenceEqual([(ActivityCommentKind.Line, "Renamed here."), (ActivityCommentKind.Conversation, "Fixed.")]),
            "Review since: the read gives the commits after the review's commit, merges marked, and later comments without a pending review's drafts");

        var failed = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Fail(exe, a, "HTTP 502") };
        var approved = new RecordingRunner { Respond = (exe, a) => RecordingRunner.Ok(exe, a, """{"headRefOid":"c3","reviews":{"nodes":[{"id":"R5","state":"APPROVED","submittedAt":"2026-12-08T09:00:00Z","body":"","comments":{"nodes":[]}}]},"commits":{"nodes":[]},"comments":{"nodes":[]}}""") };
        check(GitHubFor(failed, repo).ActivitySinceReviewAsync(7, CancellationToken.None).GetAwaiter().GetResult() is null
            && GitHubFor(approved, repo).ActivitySinceReviewAsync(7, CancellationToken.None).GetAwaiter().GetResult() is null,
            "Review since: a failed read, or one with no changes-requested review, shows nothing");
    }
}
