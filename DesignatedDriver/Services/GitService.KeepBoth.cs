using System.IO;
using System.Text;
using DesignatedDriver.Core;

namespace DesignatedDriver.Services;

/// <summary>A conflicted file resolved by keeping both sides: its path from the root, the text, and whether it starts with a UTF-8 byte order mark.</summary>
public sealed record KeptBothFile(string Path, string Text, bool ByteOrderMark);

// Keeping both sides of a conflict where both only added lines (issue 132)
public sealed partial class GitService
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// A conflicted file of the merge in progress resolved by keeping both sides, main's first, or null when it doesn't
    /// qualify (<see cref="KeepBoth.Resolve"/>). The three versions Git holds for the file are written to temporary
    /// files by checkout-index, which converts line endings as a checkout does, and merged again in diff3 form by
    /// merge-file, so the working file, and any edits already made to it, is neither read nor changed. A file without
    /// all three versions (added on both sides, deleted on one), with a NUL byte (binary, UTF-16) or that isn't UTF-8
    /// doesn't qualify. The temporary files are deleted whatever happens.
    /// </summary>
    public async Task<KeptBothFile?> KeepBothAsync(string path, string defaultBranch, CancellationToken ct)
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
            var text = StrictUtf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            var resolved = KeepBoth.Resolve(text);
            return resolved is null ? null : new KeptBothFile(path, resolved, bom);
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
