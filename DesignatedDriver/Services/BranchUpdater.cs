using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>What became of one branch when Tidy up updated it from main (issue 98); Diverged is a branch left alone (issue 165).</summary>
public enum BranchUpdateOutcome { Updated, Conflict, Failed, Diverged }

/// <summary>
/// What became of one branch; KeptBoth names the files whose conflicts were resolved by keeping both sides (issue
/// 132). Distance is where the branch stood against its own copy on GitHub before anything ran, when the two
/// differed (issue 165).
/// </summary>
public sealed record BranchUpdateResult(string Branch, BranchUpdateOutcome Outcome, string Message = "", IReadOnlyList<string>? KeptBoth = null, AheadBehind? Distance = null);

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
/// </summary>
public sealed class BranchUpdater(GitService git)
{
    /// <summary>What became of one branch, in words, as Tidy up and Review report it (issue 133).</summary>
    public static string Describe(BranchUpdateResult r, string defaultBranch)
    {
        var line = r.Outcome switch
        {
            BranchUpdateOutcome.Updated when r.KeptBoth is { Count: > 0 } kept => string.Format(Resources.Strings.Tidy_UpdatedKeptBoth, r.Branch, defaultBranch, string.Join(", ", kept)),
            BranchUpdateOutcome.Updated => string.Format(Resources.Strings.Tidy_UpdatedBranch, r.Branch, defaultBranch),
            BranchUpdateOutcome.Conflict => string.Format(Resources.Strings.Tidy_UpdateConflict, r.Branch, defaultBranch),
            BranchUpdateOutcome.Diverged => string.Format(Resources.Strings.Tidy_UpdateDiverged, r.Branch, r.Distance?.Ahead ?? 0, r.Distance?.Behind ?? 0),
            _ => string.Format(Resources.Strings.Tidy_UpdateFailed, r.Branch, r.Message),
        };
        // A branch that was behind GitHub's copy was brought level first, whatever came of the merge after it.
        bool pickedUp = r.Outcome != BranchUpdateOutcome.Diverged && r.Distance is { } d && UpstreamSync.FastForwards(d.Ahead, d.Behind);
        return pickedUp ? line + " " + string.Format(Resources.Strings.Tidy_UpdatePickedUp, r.Distance!.Behind) : line;
    }

    public async Task<List<BranchUpdateResult>> UpdateAsync(IReadOnlyList<string> branches, string defaultBranch, CancellationToken ct)
    {
        var results = new List<BranchUpdateResult>();
        try
        {
            foreach (var branch in branches)
            {
                ct.ThrowIfCancellationRequested();
                AheadBehind? distance = null;
                try
                {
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
                            await git.AbortMergeAsync(ct).ConfigureAwait(false);
                            results.Add(new BranchUpdateResult(branch, BranchUpdateOutcome.Conflict, Distance: distance));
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
            // Back on the default branch whatever happened, even when stopped part way.
            try { await git.SwitchAsync(defaultBranch, CancellationToken.None).ConfigureAwait(false); }
            catch (CommandFailedException ex) { results.Add(new BranchUpdateResult(defaultBranch, BranchUpdateOutcome.Failed, ex.Message)); }
        }
        return results;
    }
}
