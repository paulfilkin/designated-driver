namespace DesignatedDriver.Core;

/// <summary>A review on a pull request: its id, author, state, when it was sent, and the commit it was made on (empty when unknown).</summary>
public sealed record ActivityReview(string Id, string Author, string State, DateTime SubmittedAt, string CommitOid);

/// <summary>A commit on a pull request, in the pull request's order: a merge has more than one parent.</summary>
public sealed record ActivityCommit(string Oid, string Headline, string Author, DateTime CommittedAt, bool IsMerge);

/// <summary>Where a comment was posted: the conversation, on a line of a file, or as a review's own text.</summary>
public enum ActivityCommentKind { Conversation, Line, Review }

/// <summary>A comment on a pull request. ReviewId is the review a line comment or review text belongs to, else empty.</summary>
public sealed record ActivityComment(ActivityCommentKind Kind, string Author, DateTime CreatedAt, string Text, string Path, string ReviewId);

/// <summary>What has happened on a pull request since its latest changes-requested review.</summary>
public sealed record SinceReview(ActivityReview Review, List<ActivityCommit> Commits, List<ActivityComment> Comments)
{
    /// <summary>A commit that isn't a merge was pushed after the review: the author may have answered it.</summary>
    public bool HasFix => Commits.Any(c => !c.IsMerge);

    /// <summary>Neither a commit nor a comment since the review.</summary>
    public bool IsEmpty => Commits.Count == 0 && Comments.Count == 0;
}

/// <summary>
/// Review's account of a pull request with changes requested (issue 201): the commits pushed after the latest
/// changes-requested review and the comments posted after it. Pure, so the self-test covers it.
/// </summary>
public static class ReviewActivity
{
    public const string ChangesRequested = "CHANGES_REQUESTED";

    /// <summary>The latest review that requested changes, or null when none did.</summary>
    public static ActivityReview? LatestChangesRequest(IEnumerable<ActivityReview> reviews)
        => reviews.Where(r => r.State.Equals(ChangesRequested, StringComparison.OrdinalIgnoreCase) && r.SubmittedAt != default).MaxBy(r => r.SubmittedAt);

    /// <summary>
    /// What is new since the latest changes-requested review; null when no review requested changes. New commits are
    /// those after the review's commit in the pull request's order, since a commit's date is when it was made, not
    /// when it was pushed; where that commit is no longer listed, as after a force push, those made after the review.
    /// New comments are those posted after the review, oldest first, leaving out the review's own text and line
    /// comments.
    /// </summary>
    public static SinceReview? Since(IEnumerable<ActivityReview> reviews, IReadOnlyList<ActivityCommit> commits, IEnumerable<ActivityComment> comments)
    {
        if (LatestChangesRequest(reviews) is not { } review) return null;
        int at = -1;
        if (review.CommitOid.Length > 0)
            for (int i = 0; i < commits.Count; i++) if (commits[i].Oid == review.CommitOid) at = i;
        var newCommits = at >= 0 ? commits.Skip(at + 1).ToList() : commits.Where(c => c.CommittedAt > review.SubmittedAt).ToList();
        var newComments = comments
            .Where(c => c.CreatedAt > review.SubmittedAt && (review.Id.Length == 0 || c.ReviewId != review.Id))
            .OrderBy(c => c.CreatedAt).ToList();
        return new SinceReview(review, newCommits, newComments);
    }

    /// <summary>
    /// GitHub's view of the changes between the review's commit and the head, as its "Changes since your last review"
    /// shows them; the whole pull request's files when either commit is unknown.
    /// </summary>
    public static string ChangesUrl(string pullRequestUrl, string reviewOid, string headOid)
        => reviewOid.Length > 0 && headOid.Length > 0 && reviewOid != headOid ? $"{pullRequestUrl}/files/{reviewOid}..{headOid}" : $"{pullRequestUrl}/files";

    /// <summary>A commit as the pull request shows it on GitHub.</summary>
    public static string CommitUrl(string pullRequestUrl, string oid) => $"{pullRequestUrl}/commits/{oid}";

    /// <summary>The first line of a comment's text, trimmed and shortened to about 120 characters, for its row.</summary>
    public static string FirstLine(string text)
    {
        var line = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 120 ? line[..117].TrimEnd() + "..." : line;
    }
}
