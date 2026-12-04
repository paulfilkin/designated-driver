using System.IO;
using DesignatedDriver.Core;
using DesignatedDriver.Services;

namespace DesignatedDriver.SelfTest;

/// <summary>
/// Keeping both sides of a conflict where both only added lines (issue 132): the rule on diff3 text, and Tidy up's
/// update run with real Git against a local bare repository, where one branch is resolved this way and pushed and
/// another, whose conflict changes an original line, is left as it was.
/// </summary>
public static partial class SelfTestRunner
{
    private static void KeepBothChecks(Action<bool, string> check)
    {
        const string twoAdded = "Intro.\n\n<<<<<<< branch\n**Branch** para.\n\n||||||| base\n=======\n**Main** para.\n\n>>>>>>> main\n### Next\n";
        check(KeepBoth.Resolve(twoAdded) == "Intro.\n\n**Main** para.\n\n**Branch** para.\n\n### Next\n",
            "Keep both: a conflict with no original text becomes main's lines then the branch's, the rest unchanged");
        check(KeepBoth.Resolve("<<<<<<< branch\nIntro from the branch.\n||||||| base\nIntro.\n=======\nIntro from main.\n>>>>>>> main\n") is null,
            "Keep both: a conflict where both changed an original line isn't resolved");
        check(KeepBoth.Resolve("a\n<<<<<<< branch\nb1\n||||||| base\n=======\nm1\n>>>>>>> main\nc\n<<<<<<< branch\nb2\n||||||| base\n=======\nm2\n>>>>>>> main\nd\n") == "a\nm1\nb1\nc\nm2\nb2\nd\n"
            && KeepBoth.Resolve("a\n<<<<<<< branch\nb1\n||||||| base\n=======\nm1\n>>>>>>> main\n<<<<<<< branch\nb2\n||||||| base\nold\n=======\nm2\n>>>>>>> main\n") is null,
            "Keep both: several conflicts in a file are all resolved, and one with original text stops the whole file");
        check(KeepBoth.Resolve("x\r\n<<<<<<< branch\r\nb\r\n||||||| base\r\n=======\r\nm\r\n>>>>>>> main\r\ny") == "x\r\nm\r\nb\r\ny",
            "Keep both: Windows line endings are kept, and a last line without one stays without");
        check(KeepBoth.Resolve("no conflict\n") is null && KeepBoth.Resolve("<<<<<<< HEAD\nb\n=======\nm\n>>>>>>> main\n") is null
            && KeepBoth.Resolve("<<<<<<< branch\nb\n||||||| base\n=======\nm\n") is null,
            "Keep both: a file with no conflict, markers not in diff3 form or a conflict that doesn't close isn't resolved");

        RealGitKeepBothCheck(check);
    }

    /// <summary>Tidy up's update with real Git and a local bare repository as origin; nothing leaves the machine.</summary>
    private static void RealGitKeepBothCheck(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "dd-keepboth-" + Guid.NewGuid().ToString("N")[..8]);
        var work = Path.Combine(root, "work");
        Directory.CreateDirectory(root);
        try
        {
            var git = new GitService(new CommandRunner(), () => work);
            void Must(string folder, params string[] args)
            {
                var r = git.RunInAsync(folder, CancellationToken.None, args).GetAwaiter().GetResult();
                if (!r.Succeeded) throw new InvalidOperationException($"git {string.Join(' ', args)}: {r.Message}");
            }
            void Write(string text) => File.WriteAllText(Path.Combine(work, "doc.md"), text);
            string Show(string rev) => git.RunAsync(CancellationToken.None, "show", rev).GetAwaiter().GetResult().StandardOutput.Replace("\r\n", "\n");
            string Head(string rev) => git.RunAsync(CancellationToken.None, "rev-parse", rev).GetAwaiter().GetResult().StandardOutput.Trim();

            Must(root, "init", "--quiet", "--bare", "-b", "main", "origin.git");
            Must(root, "clone", "--quiet", "origin.git", "work");
            // An empty clone's first branch follows init.defaultBranch, which may not be main on every machine.
            Must(work, "symbolic-ref", "HEAD", "refs/heads/main");
            foreach (var (key, value) in new[] { ("user.name", "Self test"), ("user.email", "self-test@example.com"), ("core.autocrlf", "false"), ("commit.gpgsign", "false"), ("core.hooksPath", ".no-hooks") })
                Must(work, "config", key, value);

            Write("Intro.\n\n**First** para.\n\n### Next\n");
            Must(work, "add", "doc.md"); Must(work, "commit", "--quiet", "-m", "Base"); Must(work, "push", "--quiet", "-u", "origin", "main");
            Must(work, "switch", "--quiet", "-c", "feature/1-added");
            Write("Intro.\n\n**First** para.\n\n**Branch** para.\n\n### Next\n");
            Must(work, "commit", "--quiet", "-am", "Add a paragraph"); Must(work, "push", "--quiet", "-u", "origin", "feature/1-added");
            Must(work, "switch", "--quiet", "-c", "feature/2-changed", "main");
            Write("Intro from the branch.\n\n**First** para.\n\n### Next\n");
            Must(work, "commit", "--quiet", "-am", "Change the intro"); Must(work, "push", "--quiet", "-u", "origin", "feature/2-changed");
            Must(work, "switch", "--quiet", "main");
            Write("Intro from main.\n\n**First** para.\n\n**Main** para.\n\n### Next\n");
            Must(work, "commit", "--quiet", "-am", "Change the intro and add a paragraph"); Must(work, "push", "--quiet", "origin", "main");
            var changedBefore = Head("origin/feature/2-changed");

            var results = new BranchUpdater(git).UpdateAsync(["feature/1-added", "feature/2-changed"], "main", CancellationToken.None).GetAwaiter().GetResult();
            Must(work, "fetch", "--quiet");

            check(results.Count == 2 && results[0] is { Outcome: BranchUpdateOutcome.Updated, KeptBoth: ["doc.md"] }
                && Show("origin/feature/1-added:doc.md") == "Intro from main.\n\n**First** para.\n\n**Main** para.\n\n**Branch** para.\n\n### Next\n"
                && git.RunAsync(CancellationToken.None, "merge-base", "--is-ancestor", "origin/main", "origin/feature/1-added").GetAwaiter().GetResult().Succeeded,
                "Keep both, with real Git: Tidy up's update keeps both added paragraphs, main's first, commits the merge and pushes it");
            check(results.Count == 2 && results[1].Outcome == BranchUpdateOutcome.Conflict && Head("origin/feature/2-changed") == changedBefore
                && !git.IsMergeInProgressAsync(CancellationToken.None).GetAwaiter().GetResult()
                && git.StatusAsync(CancellationToken.None).GetAwaiter().GetResult() is { Branch: "main", IsClean: true },
                "Keep both, with real Git: a branch whose conflict changes an original line is undone and left as it was, and the update ends on a clean main");
        }
        finally
        {
            // The temporary repositories hold read-only object files, which Directory.Delete refuses until they are made writable.
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
