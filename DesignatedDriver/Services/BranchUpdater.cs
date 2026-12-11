using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>
/// What became of one branch when Tidy up updated it from main (issue 98); Diverged is a branch left alone (issue
/// 165); Busy is a branch not started because the checkout had changes or a merge under way, so the run stopped
/// there (issue 210).
/// </summary>
public enum BranchUpdateOutcome { Updated, Conflict, Failed, Diverged, Busy }

/// <summary>
/// What became of one branch; KeptBoth names the files whose conflicts were resolved by keeping both sides (issue
/// 132). Distance is where the branch stood against its own copy on GitHub before anything ran, when the two
/// differed (issue 165). Conflicts names each file of a conflict that was undone, with what each side did there
/// (issue 210).
/// </summary>
public sealed record BranchUpdateResult(string Branch, BranchUpdateOutcome Outcome, string Message = "", IReadOnlyList<string>? KeptBoth = null, AheadBehind? Distance = null, IReadOnlyList<ConflictFile>? Conflicts = null);

/// <summary>
/// Brings main into several of the user's branches (issue 98): for each, switch to it, merge origin/main and push.
/// It merges, never rebases or force-pushes, so the history stays as reviewers saw it. When every conflicted file
/// is one where both sides only added lines, both are kept, main's first, and the merge is committed and pushed
/// (issue 132); any other conflict is undone with git merge --abort and the branch left as it was. Any other failure
/// is reported; either way the next branch goes ahead. It ends on the default branch. The caller fetches first and
/// checks the working tree is clean.
///
/// Each branch is first counted against its own copy on GitHub (issue 165). One that is only behind is brought level
/// with a fast-forward before main is merged in, so the merge isn't made on a stale copy and the push isn't refused.
/// One that has diverged is not switched to or changed.
///
/// Before each branch the checkout is read again (issue 210). With uncommitted changes or a merge under way, another
/// tool, such as a Claude Code session resolving a conflict, may be working in it, so the run stops there and the
/// checkout is left on the branch it is on.
/// </summary>
public sealed class BranchUpdater(GitService git)
{
    /// <summary>
    /// What became of one branch, in words, as Tidy up and Review report it (issue 133), with its pull request's number
    /// where the caller knows it. A conflict names each file with what each side did there, and the two ways to
    /// resolve it (issue 210).
    /// </summary>
    public static string Describe(BranchUpdateResult r, string defaultBranch, int? pullRequest = null)
    {
        var line = r.Outcome switch
        {
            BranchUpdateOutcome.Updated when r.KeptBoth is { Count: > 0 } kept => string.Format(Resources.Strings.Tidy_UpdatedKeptBoth, r.Branch, defaultBranch, string.Join(", ", kept)),
            BranchUpdateOutcome.Updated => string.Format(Resources.Strings.Tidy_UpdatedBranch, r.Branch, defaultBranch),
            BranchUpdateOutcome.Conflict when pullRequest is int number => string.Format(Resources.Strings.Tidy_UpdateConflictPr, r.Branch, defaultBranch, number),
            BranchUpdateOutcome.Conflict => string.Format(Resources.Strings.Tidy_UpdateConflict, r.Branch, defaultBranch),
            BranchUpdateOutcome.Diverged => string.Format(Resources.Strings.Tidy_UpdateDiverged, r.Branch, r.Distance?.Ahead ?? 0, r.Distance?.Behind ?? 0),
            BranchUpdateOutcome.Busy => string.Format(Resources.Strings.Tidy_UpdateBusy, r.Branch),
            _ => string.Format(Resources.Strings.Tidy_UpdateFailed, r.Branch, r.Message),
        };
        // A branch that was behind GitHub's copy was brought level first, whatever came of the merge after it.
        bool pickedUp = r.Outcome is not (BranchUpdateOutcome.Diverged or BranchUpdateOutcome.Busy) && r.Distance is { } d && UpstreamSync.FastForwards(d.Ahead, d.Behind);
        if (pickedUp) line += " " + string.Format(Resources.Strings.Tidy_UpdatePickedUp, r.Distance!.Behind);
        if (r.Outcome != BranchUpdateOutcome.Conflict) return line;
        var lines = new List<string> { line };
        lines.AddRange((r.Conflicts ?? []).Select(f => string.Format(Resources.Strings.Tidy_UpdateConflictFile, f.Path, f.Description)));
        lines.Add(string.Format(Resources.Strings.Tidy_UpdateConflictNext, defaultBranch));
        return string.Join("\n", lines);
    }

    public async Task<List<BranchUpdateResult>> UpdateAsync(IReadOnlyList<string> branches, string defaultBranch, CancellationToken ct)
    {
        var results = new List<BranchUpdateResult>();
        bool busy = false;
        try
        {
            foreach (var branch in branches)
            {
                ct.ThrowIfCancellationRequested();
                AheadBehind? distance = null;
                try
                {
                    // Another tool may be working in the checkout: stop, and switch nothing (issue 210).
                    if (!(await git.StatusAsync(ct).ConfigureAwait(false)).IsClean || await git.IsMergeInProgressAsync(ct).ConfigureAwait(false))
                    {
                        busy = true;
                        results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Busy));
                        break;
                    }
                    var counted = await git.UpstreamDistanceAsync(branch, ct).ConfigureAwait(false);
                    if (UpstreamSync.LeftAlone(counted.Ahead, counted.Behind))
                    {
                        results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Diverged, Distance: counted));
                        continue;
                    }
                    await git.SwitchAsync(branch, ct).ConfigureAwait(false);
                    if (UpstreamSync.FastForwards(counted.Ahead, counted.Behind))
                    {
                        await git.FastForwardToOriginAsync(branch, ct).ConfigureAwait(false);
                        distance = counted;
                    }
                    CommandFailedException? mergeFailure = null;
                    try { await git.MergeFromOriginAsync(defaultBranch, ct).ConfigureAwait(false); }
                    catch (CommandFailedException ex) { mergeFailure = ex; }
                    if (mergeFailure is not null)
                    {
                        if (!await git.IsMergeInProgressAsync(ct).ConfigureAwait(false)) throw mergeFailure;
                        List<string>? kept;
                        try
                        {
                            kept = await git.KeepBothAllAsync(defaultBranch, ct).ConfigureAwait(false);
                            if (kept is not null) await git.CommitMergeAsync(ct).ConfigureAwait(false);
                        }
                        catch (CommandFailedException) { kept = null; }
                        if (kept is null)
                        {
                            // What each side did in each file, read before the merge is undone (issue 210).
                            List<ConflictFile> conflicts;
                            try { conflicts = await git.DescribeConflictsAsync(defaultBranch, ct).ConfigureAwait(false); }
                            catch (CommandFailedException) { conflicts = []; }
                            await git.AbortMergeAsync(ct).ConfigureAwait(false);
                            results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Conflict, Distance: distance, Conflicts: conflicts));
                            continue;
                        }
                        await git.PushAsync(branch, setUpstream: true, ct).ConfigureAwait(false);
                        results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Updated, KeptBoth: kept, Distance: distance));
                        continue;
                    }
                    await git.PushAsync(branch, setUpstream: true, ct).ConfigureAwait(false);
                    results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Updated, Distance: distance));
                }
                catch (CommandFailedException ex)
                {
                    results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Failed, ex.Message, Distance: distance));
                }
            }
        }
        finally
        {
            // Back on the default branch whatever happened, even when stopped part way; not when another tool may be
            // working in the checkout (issue 210).
            if (!busy)
            {
                try { await git.SwitchAsync(defaultBranch, CancellationToken.None).ConfigureAwait(false); }
                catch (CommandFailedException ex) { results.Add(new BranchUpdateResult(defaultBranch, BranchUpdateOutcome.Failed, ex.Message)); }
            }
        }
        return results;
    }
}
