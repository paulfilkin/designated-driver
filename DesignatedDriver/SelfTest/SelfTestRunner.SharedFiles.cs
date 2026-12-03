using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Status's shared-files notes (issue 99): which open pull requests change the same files, the current branch
/// compared with them, how a long list is shortened, and the two reads behind it.
/// </summary>
public static partial class SelfTestRunner
{
    private static void SharedFilesChecks(Action<bool, string> check)
    {
        static ChangeSet Set(int? n, string author, params string[] files) => new(n, author, n is null ? "feature/9-mine" : $"feature/{n}", files);

        var none = SharedFiles.Find([Set(1, "alice", "a.cs"), Set(2, "bob", "b.cs")]);
        check(none.All(l => l.Count == 0), "Shared files: pull requests that share nothing get no note");

        var one = SharedFiles.Find([Set(1, "alice", "a.cs", "app/Main.cs"), Set(2, "bob", "app/Main.cs", "b.cs")]);
        check(one[0] is [{ PullRequest: 2, Author: "bob", Files: ["app/Main.cs"] }] && one[1] is [{ PullRequest: 1, Author: "alice", Files: ["app/Main.cs"] }],
            "Shared files: one shared file is named on both pull requests, each naming the other and its author");

        var three = SharedFiles.Find([Set(1, "alice", "Strings.resx"), Set(2, "bob", "Strings.resx", "x.cs"), Set(3, "carol", "Strings.resx"), Set(4, "dan", "y.cs")]);
        check(three[0].Select(s => s.PullRequest).SequenceEqual([2, 3]) && three[1].Select(s => s.PullRequest).SequenceEqual([1, 3]) && three[3].Count == 0
            && SharedFiles.Find([Set(1, "alice", "Docs/Guide.md"), Set(2, "bob", "docs/guide.md")]).All(l => l.Count == 0),
            "Shared files: several pull requests sharing one file each name all the others; paths are compared exactly");

        var withBranch = SharedFiles.Find([Set(5, "alice", "app/Main.cs"), Set(null, "paul", "app/Main.cs", "z.cs")]);
        check(withBranch[0] is [{ PullRequest: null, Branch: "feature/9-mine" }] && withBranch[1] is [{ PullRequest: 5 }],
            "Shared files: the current branch, before it has a pull request, is compared with the open ones");

        var (shown, more) = SharedFiles.Shorten(["a", "b", "c", "d", "e"]);
        var (all, noMore) = SharedFiles.Shorten(["a", "b", "c"]);
        check(shown.SequenceEqual(["a", "b", "c"]) && more == 2 && all.Count == 3 && noMore == 0,
            "Shared files: a note names up to three files and says how many more there are");

        // The reads: every open pull request's files in one gh call, and the branch's files since it left main.
        var recorder = new RecordingRunner
        {
            Respond = (exe, a) => exe == "gh" ? RecordingRunner.Ok(exe, a, "[{\"number\":5,\"files\":[{\"path\":\"app/Main.cs\",\"additions\":1,\"deletions\":0}]}]")
                : RecordingRunner.Ok(exe, a, "app/Main.cs\nz.cs\n"),
        };
        var prs = GitHubFor(recorder, SampleRepository("example-org", "example-app")).OpenPullRequestFilesAsync(CancellationToken.None).GetAwaiter().GetResult();
        var files = new GitService(recorder, () => Path.GetTempPath()).ChangedFilesSinceAsync("main", CancellationToken.None).GetAwaiter().GetResult();
        check(recorder.Calls.Count == 2 && recorder.Calls[0].Is("pr", "list", "--state", "open", "--limit", "100", "--json", "number,files")
            && prs is [{ Number: 5, Files: [{ Path: "app/Main.cs" }] }]
            && recorder.Calls[1].Arguments.SequenceEqual(["diff", "--name-only", "origin/main...HEAD"]) && files.SequenceEqual(["app/Main.cs", "z.cs"]),
            "Shared files: one gh pr list call reads every open pull request's files, and the branch's come from the three-dot diff");
    }
}
