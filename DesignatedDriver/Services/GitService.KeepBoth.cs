using System.IO;
using System.Text;
using DesignatedDriver.Core;

namespace DesignatedDriver.Services;

/// <summary>A conflicted file resolved by keeping both sides: its path from the root, the text, and whether it starts with a UTF-8 byte order mark.</summary>
public sealed record KeptBothFile(string Path, string Text, bool ByteOrderMark);

// Keeping both sides of a conflict where both only added lines (issue 132), and describing the others (issue 210)
public sealed partial class GitService
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Whether the merge in progress is bringing in origin's copy of the default branch, so the other side of each
    /// conflict is main's (issue 210). A pull of the branch's own copy from GitHub is not. Read before a fetch moves
    /// origin's copy on.
    /// </summary>
    public async Task<bool> IsMergingDefaultBranchAsync(string defaultBranch, CancellationToken ct)
    {
        var merging = await RunAsync(ct, "rev-parse", "--quiet", "--verify", "MERGE_HEAD").ConfigureAwait(false);
        var main = await RunAsync(ct, "rev-parse", "--quiet", "--verify", $"refs/remotes/origin/{defaultBranch}").ConfigureAwait(false);
        var head = merging.StandardOutput.Trim();
        return merging.Succeeded && main.Succeeded && head.Length > 0 && head == main.StandardOutput.Trim();
    }

    /// <summary>
    /// A conflicted file of the merge in progress resolved by keeping both sides, main's first, or null when it doesn't
    /// qualify (<see cref="KeepBoth.Resolve"/>). The file is read in diff3 form by <see cref="Diff3Async"/>, so the
    /// working file, and any edits already made to it, is neither read nor changed. A file without all three versions
    /// (added on both sides, deleted on one), with a NUL byte (binary, UTF-16) or that isn't UTF-8 doesn't qualify.
    /// </summary>
    public async Task<KeptBothFile?> KeepBothAsync(string path, string defaultBranch, CancellationToken ct)
    {
        if (await Diff3Async(path, defaultBranch, ct).ConfigureAwait(false) is not { } diff3) return null;
        var resolved = KeepBoth.Resolve(diff3.Text);
        return resolved is null ? null : new KeptBothFile(path, resolved, diff3.ByteOrderMark);
    }

    /// <summary>
    /// What each side did in every conflicted file of the merge in progress, in words (issue 210): from the diff3
    /// form where Git holds all three versions, else from the file's status. A file whose text can't be read gets
    /// the general wording. The working files are neither read nor changed.
    /// </summary>
    public async Task<List<ConflictFile>> DescribeConflictsAsync(string defaultBranch, CancellationToken ct)
    {
        var status = await StatusAsync(ct).ConfigureAwait(false);
        var files = new List<ConflictFile>();
        foreach (var c in status.Changes.Where(c => c.IsConflict))
        {
            string? text = null;
            if (c.Code == "UU" && await Diff3Async(c.Path, defaultBranch, ct).ConfigureAwait(false) is { } diff3)
                text = ConflictSides.DescribeFile(diff3.Text, defaultBranch);
            files.Add(new ConflictFile(c.Path, text ?? (c.Code == "UU" ? Resources.Strings.Conflict_Other : ConflictSides.DescribeStatus(c.Code, defaultBranch))));
        }
        return files;
    }

    /// <summary>
    /// A conflicted file of the merge in progress merged again in diff3 form, with whether it starts with a UTF-8 byte
    /// order mark, or null when it can't be. The three versions Git holds for the file are written to temporary
    /// files by checkout-index, which converts line endings as a checkout does, and merged again in diff3 form by
    /// merge-file, so the working file is neither read nor changed. A file without all three versions, with a NUL
    /// byte or that isn't UTF-8 gives null. The temporary files are deleted whatever happens.
    /// </summary>
    private async Task<(string Text, bool ByteOrderMark)?> Diff3Async(string path, string defaultBranch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "checkout-index", "--stage=all", "--temp", "--", path).ConfigureAwait(false);
        if (!r.Succeeded) return null;
        // "<base> <ours> <theirs>\t<path>", with "." for a version Git doesn't hold.
        var line = r.StandardOutput.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.Contains('\t'));
        if (line is null) return null;
        var stages = line[..line.IndexOf('\t')].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            if (stages.Length != 3 || stages.Contains(".")) return null;
            // The branch's version (stage 2) is merged into in place; main's (stage 3) is the other side.
            var m = await RunAsync(ct, "merge-file", "--diff3", "-L", "branch", "-L", "base", "-L", defaultBranch, stages[1], stages[0], stages[2]).ConfigureAwait(false);
            // merge-file's exit code is the number of conflicts, or 255 when it fails.
            if (m.ExitCode <= 0 || m.ExitCode >= 128) return null;
            var bytes = await File.ReadAllBytesAsync(System.IO.Path.Combine(Folder, stages[1]), ct).ConfigureAwait(false);
            if (Array.IndexOf(bytes, (byte)0) >= 0) return null;
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            return (StrictUtf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), bom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
        finally
        {
            foreach (var temp in stages.Where(s => s != "."))
            {
                try { File.Delete(System.IO.Path.Combine(Folder, temp)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>Writes resolved files over the working files, with their byte order mark as it was, and stages them, which marks them resolved.</summary>
    public async Task WriteKeptBothAsync(IReadOnlyList<KeptBothFile> files, CancellationToken ct)
    {
        if (files.Count == 0) return;
        foreach (var f in files)
        {
            var body = StrictUtf8.GetBytes(f.Text);
            var bytes = f.ByteOrderMark ? [0xEF, 0xBB, 0xBF, .. body] : body;
            await File.WriteAllBytesAsync(System.IO.Path.Combine(Folder, f.Path), bytes, ct).ConfigureAwait(false);
        }
        await MustAsync(ct, ["add", "--", .. files.Select(f => f.Path)]).ConfigureAwait(false);
    }

    /// <summary>
    /// Every conflicted file of the merge in progress resolved by keeping both sides and staged, with their paths
    /// returned; or null, with nothing written, when there are none or any of them doesn't qualify.
    /// </summary>
    public async Task<List<string>?> KeepBothAllAsync(string defaultBranch, CancellationToken ct)
    {
        var status = await StatusAsync(ct).ConfigureAwait(false);
        var conflicted = status.Changes.Where(c => c.IsConflict).ToList();
        if (conflicted.Count == 0) return null;
        var kept = new List<KeptBothFile>();
        foreach (var c in conflicted)
        {
            // Both modified; any other pair (added by both, deleted by one) has no original to compare with.
            if (c.Code != "UU") return null;
            if (await KeepBothAsync(c.Path, defaultBranch, ct).ConfigureAwait(false) is not { } file) return null;
            kept.Add(file);
        }
        await WriteKeptBothAsync(kept, ct).ConfigureAwait(false);
        return kept.Select(k => k.Path).ToList();
    }
}
