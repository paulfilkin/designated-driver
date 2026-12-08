using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesignatedDriver.Models;

/// <summary>
/// Reads the --json output of gh. Property names are matched without regard to case. GitHub sends null for a
/// text field it has no value for (a repository's description, for example), and every string in these
/// models is read as empty instead, so no caller meets a null.
/// </summary>
public static class GhJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new NullAsEmptyString() },
    };

    /// <summary>For the REST API through gh api, whose names are snake_case.</summary>
    public static readonly JsonSerializerOptions RestOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new NullAsEmptyString() },
    };

    /// <summary>A JSON null read into a string property gives an empty string.</summary>
    private sealed class NullAsEmptyString : JsonConverter<string>
    {
        public override bool HandleNull => true;

        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? "" : reader.GetString() ?? "";

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }

    public static T Parse<T>(string json) where T : class
        => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Empty JSON");

    public static List<T> ParseList<T>(string json)
        => JsonSerializer.Deserialize<List<T>>(json, Options) ?? [];

    public static T ParseRest<T>(string json) where T : class
        => JsonSerializer.Deserialize<T>(json, RestOptions) ?? throw new JsonException("Empty JSON");

    public static List<T> ParseRestList<T>(string json)
        => JsonSerializer.Deserialize<List<T>>(json, RestOptions) ?? [];
}

/// <summary>How a gh api call ended, read from its exit code and what it wrote.</summary>
public enum ApiStatus { Ok, NotFound, NotAvailable, Failed }

/// <summary>
/// Sorts a gh api result into found, not found, not available on this plan, or failed. gh exits 1 on any HTTP
/// error and writes "(HTTP 404)" and so on to standard error; a 403 or 422 is how GitHub says a feature needs
/// a paid plan or a public repository. A 403 is also how GitHub refuses a call for a rate limit, which is a
/// failure and no missing feature (issue 152).
/// </summary>
public static class GhApi
{
    public static ApiStatus Classify(int exitCode, string standardError)
    {
        if (exitCode == 0) return ApiStatus.Ok;
        if (standardError.Contains("(HTTP 404)", StringComparison.Ordinal)) return ApiStatus.NotFound;
        if (Core.RateLimit.Kind(standardError) != Core.RateLimitKind.None) return ApiStatus.Failed;
        if (standardError.Contains("(HTTP 403)", StringComparison.Ordinal) || standardError.Contains("(HTTP 422)", StringComparison.Ordinal)) return ApiStatus.NotAvailable;
        return ApiStatus.Failed;
    }
}

public sealed class GhLabel
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
    public string Description { get; set; } = "";
}

public sealed class GhUser
{
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>User or Organization, where gh reports it.</summary>
    public string Type { get; set; } = "";
}

/// <summary>gh issue view / gh issue list --json number,title,labels,assignees,body,url,state,author,createdAt</summary>
public sealed class GhIssue
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Url { get; set; } = "";
    public string State { get; set; } = "";
    public List<GhLabel> Labels { get; set; } = [];
    public List<GhUser> Assignees { get; set; } = [];
    /// <summary>Who opened the issue, for Start work's issue card; null when not read.</summary>
    public GhUser? Author { get; set; }
    /// <summary>When the issue was opened, in UTC; default when not read.</summary>
    public DateTime CreatedAt { get; set; }

    public IEnumerable<string> LabelNames => Labels.Select(l => l.Name);

    /// <summary>The issue's comments, when read with --json comments (issue 111); empty otherwise.</summary>
    public List<GhIssueComment> Comments { get; set; } = [];
}

/// <summary>One comment on an issue, from gh issue view --json comments.</summary>
public sealed class GhIssueComment
{
    public GhUser? Author { get; set; }
    public string Body { get; set; } = "";
    /// <summary>When the comment was made, in UTC.</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>One issue from the Triage screen's GraphQL read: its comment count and its last comment (issue 112).</summary>
public sealed class GhIssueActivity
{
    public GhCommentConnection Comments { get; set; } = new();
}

/// <summary>An issue's comments as GraphQL gives them: the total, and the nodes asked for.</summary>
public sealed class GhCommentConnection
{
    public int TotalCount { get; set; }
    public List<GhIssueComment> Nodes { get; set; } = [];
}

/// <summary>
/// A pull request from Review's GraphQL read of what has happened since changes were requested (issue 201): its
/// head commit, reviews with their line comments, commits and conversation comments.
/// </summary>
public sealed class GhPullRequestActivity
{
    public string HeadRefOid { get; set; } = "";
    public GhNodes<GhActivityReview> Reviews { get; set; } = new();
    public GhNodes<GhActivityCommitNode> Commits { get; set; } = new();
    public GhNodes<GhActivityComment> Comments { get; set; } = new();
}

/// <summary>A GraphQL connection's nodes.</summary>
public sealed class GhNodes<T>
{
    public List<T> Nodes { get; set; } = [];
}

public sealed class GhActivityReview
{
    public string Id { get; set; } = "";
    public string State { get; set; } = "";
    public DateTime? SubmittedAt { get; set; }
    public string Body { get; set; } = "";
    public GhUser? Author { get; set; }
    public GhOid? Commit { get; set; }
    public GhNodes<GhActivityComment> Comments { get; set; } = new();
}

public sealed class GhActivityComment
{
    public DateTime CreatedAt { get; set; }
    public string Body { get; set; } = "";
    public string Path { get; set; } = "";
    public GhUser? Author { get; set; }
}

public sealed class GhActivityCommitNode
{
    public GhActivityCommit Commit { get; set; } = new();
}

public sealed class GhActivityCommit
{
    public string Oid { get; set; } = "";
    public string MessageHeadline { get; set; } = "";
    public DateTime CommittedDate { get; set; }
    public GhTotal Parents { get; set; } = new();
    public GhGitActor? Author { get; set; }
}

public sealed class GhOid
{
    public string Oid { get; set; } = "";
}

public sealed class GhTotal
{
    public int TotalCount { get; set; }
}

/// <summary>A commit's author as Git records it, with the GitHub user when GitHub can match one.</summary>
public sealed class GhGitActor
{
    public string Name { get; set; } = "";
    public GhUser? User { get; set; }
}

/// <summary>gh repo view --json viewerPermission,defaultBranchRef and, for the scan, the GraphQL-only fields.</summary>
public sealed class GhRepository
{
    public string ViewerPermission { get; set; } = "";
    public GhRef? DefaultBranchRef { get; set; }
    public bool IsEmpty { get; set; }
    public bool IsInOrganization { get; set; }
    public bool IsBlankIssuesEnabled { get; set; }
    public GhProjectNodes? ProjectsV2 { get; set; }
    public List<GhPullRequestTemplate> PullRequestTemplates { get; set; } = [];
    public List<GhIssueTemplate> IssueTemplates { get; set; } = [];
    public List<GhLanguageEdge> Languages { get; set; } = [];

    public bool IsAdmin => string.Equals(ViewerPermission, "ADMIN", StringComparison.OrdinalIgnoreCase);
    public IEnumerable<GhProject> LinkedProjects => ProjectsV2?.Nodes ?? [];

    public const string ScanFields = "viewerPermission,defaultBranchRef,isEmpty,isInOrganization,isBlankIssuesEnabled,projectsV2,pullRequestTemplates,issueTemplates,languages";
}

public sealed class GhRef
{
    public string Name { get; set; } = "";
}

public sealed class GhProjectNodes
{
    public List<GhProject> Nodes { get; set; } = [];
}

public sealed class GhPullRequestTemplate
{
    public string Filename { get; set; } = "";
    public string Body { get; set; } = "";
}

public sealed class GhIssueTemplate
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string About { get; set; } = "";
}

public sealed class GhLanguageEdge
{
    public long Size { get; set; }
    public GhLanguageNode? Node { get; set; }
}

public sealed class GhLanguageNode
{
    public string Name { get; set; } = "";
}

/// <summary>gh api repos/{owner}/{name}: the settings and flags the REST API reports, snake_case.</summary>
public sealed class GhRepositoryDetails
{
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Private { get; set; }
    public string Visibility { get; set; } = "";
    public bool Archived { get; set; }
    public bool Fork { get; set; }
    public bool Disabled { get; set; }
    public string DefaultBranch { get; set; } = "";
    public GhUser? Owner { get; set; }
    public GhPermissions? Permissions { get; set; }
    public bool AllowSquashMerge { get; set; }
    public bool AllowMergeCommit { get; set; }
    public bool AllowRebaseMerge { get; set; }
    public bool DeleteBranchOnMerge { get; set; }
    public bool AllowUpdateBranch { get; set; }
    public bool AllowAutoMerge { get; set; }
    public string SquashMergeCommitTitle { get; set; } = "";
    public string SquashMergeCommitMessage { get; set; } = "";
    public bool HasIssues { get; set; }
    public bool HasProjects { get; set; }
    public bool HasWiki { get; set; }
    public bool HasDiscussions { get; set; }
    public List<string> Topics { get; set; } = [];
    public string Language { get; set; } = "";
    public GhSecurityAndAnalysis? SecurityAndAnalysis { get; set; }

    public bool IsPublic => !Private;
    /// <summary>
    /// True when GitHub answered for the repository asked for. A renamed or transferred repository's old name keeps
    /// leading to it until a new repository takes the name, and the answer then carries the new full name.
    /// </summary>
    public bool IsNamed(string ownerAndName) => FullName.Length == 0 || FullName.Equals(ownerAndName, StringComparison.OrdinalIgnoreCase);
    public bool ViewerIsAdmin => Permissions?.Admin == true;
    public bool OwnerIsOrganization => string.Equals(Owner?.Type, "Organization", StringComparison.OrdinalIgnoreCase);
    public bool SecretScanningOn => IsEnabled(SecurityAndAnalysis?.SecretScanning);
    public bool PushProtectionOn => IsEnabled(SecurityAndAnalysis?.SecretScanningPushProtection);
    public bool DependabotSecurityUpdatesOn => IsEnabled(SecurityAndAnalysis?.DependabotSecurityUpdates);

    private static bool IsEnabled(GhFeatureStatus? s) => string.Equals(s?.Status, "enabled", StringComparison.OrdinalIgnoreCase);
}

public sealed class GhPermissions
{
    public bool Admin { get; set; }
    public bool Maintain { get; set; }
    public bool Push { get; set; }
    public bool Pull { get; set; }
}

public sealed class GhSecurityAndAnalysis
{
    public GhFeatureStatus? SecretScanning { get; set; }
    public GhFeatureStatus? SecretScanningPushProtection { get; set; }
    public GhFeatureStatus? DependabotSecurityUpdates { get; set; }
}

public sealed class GhFeatureStatus
{
    public string Status { get; set; } = "";
}

/// <summary>gh api repos/{owner}/{name}/rules/branches/{branch}: one rule in effect, from any ruleset.</summary>
public sealed class GhBranchRule
{
    public string Type { get; set; } = "";
    public long RulesetId { get; set; }
    /// <summary>
    /// Only what the tool reads: the checks a required_status_checks rule names for the profile, and a
    /// pull_request rule's review settings for Review's Update the branch from main (issue 96).
    /// </summary>
    public GhBranchRuleParameters? Parameters { get; set; }

    /// <summary>The check names a required_status_checks rule asks for; empty for any other rule.</summary>
    public IEnumerable<string> RequiredChecks
        => Type == "required_status_checks" && Parameters is not null ? Parameters.RequiredStatusChecks.Select(c => c.Context).Where(c => c.Length > 0) : [];
}

public sealed class GhBranchRuleParameters
{
    public List<GhRequiredCheck> RequiredStatusChecks { get; set; } = [];

    /// <summary>A pull_request rule's "dismiss stale pull request approvals when new commits are pushed".</summary>
    public bool DismissStaleReviewsOnPush { get; set; }

    /// <summary>A pull_request rule's "require approval of the most recent reviewable push", by someone other than its pusher.</summary>
    public bool RequireLastPushApproval { get; set; }
}

public sealed class GhRequiredCheck
{
    public string Context { get; set; } = "";
}

/// <summary>gh api repos/{owner}/{name}/branches/{branch}/protection/required_status_checks: classic branch protection.</summary>
public sealed class GhClassicRequiredChecks
{
    public List<string> Contexts { get; set; } = [];
    public List<GhRequiredCheck> Checks { get; set; } = [];

    public IEnumerable<string> Names => Checks.Select(c => c.Context).Concat(Contexts).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal);
}

/// <summary>gh api repos/{owner}/{name}/rulesets</summary>
public sealed class GhRuleset
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string Enforcement { get; set; } = "";
}

/// <summary>gh api repos/{owner}/{name}/actions/workflows</summary>
public sealed class GhWorkflowList
{
    public int TotalCount { get; set; }
    public List<GhWorkflow> Workflows { get; set; } = [];
}

public sealed class GhWorkflow
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string State { get; set; } = "";
}

/// <summary>gh api repos/{owner}/{name}/releases: one release, with the names of the files attached to it.</summary>
public sealed class GhRelease
{
    public string TagName { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Draft { get; set; }
    public bool Prerelease { get; set; }
    public List<GhReleaseAsset> Assets { get; set; } = [];
}

public sealed class GhReleaseAsset
{
    public string Name { get; set; } = "";
}

/// <summary>gh api repos/{owner}/{name}/contents/{path} for a file: its text, base64-encoded.</summary>
public sealed class GhFileContent
{
    public string Content { get; set; } = "";
    public string Encoding { get; set; } = "";

    public string Text => Encoding.Equals("base64", StringComparison.OrdinalIgnoreCase) ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(Content.Replace("\n", ""))) : Content;
}

/// <summary>gh api repos/{owner}/{name}/contents/{path}: one entry of a folder listing.</summary>
public sealed class GhContentEntry
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Type { get; set; } = "";

    public bool IsDirectory => string.Equals(Type, "dir", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One entry of statusCheckRollup on a pull request.</summary>
public sealed class GhStatusCheck
{
    [JsonPropertyName("__typename")]
    public string TypeName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Context { get; set; } = "";
    public string Status { get; set; } = "";
    public string Conclusion { get; set; } = "";
    public string State { get; set; } = "";
    public string DetailsUrl { get; set; } = "";
    public string TargetUrl { get; set; } = "";
    public string WorkflowName { get; set; } = "";

    public string DisplayName => string.IsNullOrEmpty(Name) ? Context : Name;
    public string Link => string.IsNullOrEmpty(DetailsUrl) ? TargetUrl : DetailsUrl;

    /// <summary>pass, fail or pending, from either a check run or a commit status.</summary>
    public string Bucket
    {
        get
        {
            var c = (string.IsNullOrEmpty(Conclusion) ? State : Conclusion).ToUpperInvariant();
            return c switch
            {
                "SUCCESS" or "NEUTRAL" or "SKIPPED" => "pass",
                "FAILURE" or "ERROR" or "TIMED_OUT" or "CANCELLED" or "ACTION_REQUIRED" or "STARTUP_FAILURE" => "fail",
                _ => "pending",
            };
        }
    }
}

/// <summary>gh pr list / gh pr view --json ...</summary>
public sealed class GhPullRequest
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Url { get; set; } = "";
    public string State { get; set; } = "";
    public string HeadRefName { get; set; } = "";
    /// <summary>The head branch's last commit; empty when not read. For a merged pull request, what was merged (issue 167).</summary>
    public string HeadRefOid { get; set; } = "";
    public string BaseRefName { get; set; } = "";
    public string ReviewDecision { get; set; } = "";
    public string MergeStateStatus { get; set; } = "";
    public string Mergeable { get; set; } = "";
    public bool IsDraft { get; set; }
    /// <summary>Whether the head branch is in another repository, a fork; false when not read (issue 166).</summary>
    public bool IsCrossRepository { get; set; }
    public GhUser? Author { get; set; }
    /// <summary>When the pull request was opened, in UTC; default when not read. For how long checks may take to start (issue 119).</summary>
    public DateTime CreatedAt { get; set; }
    public List<GhStatusCheck> StatusCheckRollup { get; set; } = [];
    public List<GhPullRequestFile> Files { get; set; } = [];

    /// <summary>pass, fail, pending or none, over every check on the head commit.</summary>
    public string ChecksBucket => ChecksSummary.Overall(StatusCheckRollup.Select(c => c.Bucket));
}

public sealed class GhPullRequestFile
{
    public string Path { get; set; } = "";
    public int Additions { get; set; }
    public int Deletions { get; set; }
    public string ChangeType { get; set; } = "";
}

/// <summary>gh pr checks --json name,state,bucket,link</summary>
public sealed class GhCheck
{
    public string Name { get; set; } = "";
    public string State { get; set; } = "";
    public string Bucket { get; set; } = "";
    public string Link { get; set; } = "";
    public string Workflow { get; set; } = "";

    public bool IsFinished => Bucket is "pass" or "fail" or "skipping" or "cancel";
}

public static class ChecksSummary
{
    /// <summary>fail if any failed, pending if any still running, pass if all passed, none if there are no checks.</summary>
    public static string Overall(IEnumerable<string> buckets)
    {
        var list = buckets.ToList();
        if (list.Count == 0) return "none";
        if (list.Any(b => b is "fail" or "cancel")) return "fail";
        if (list.Any(b => b == "pending")) return "pending";
        return "pass";
    }
}

/// <summary>gh project item-list --format json</summary>
public sealed class GhProjectItemList
{
    public List<GhProjectItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
}

public sealed class GhProjectItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "";
    public List<string> Labels { get; set; } = [];
    public GhProjectItemContent? Content { get; set; }

    public bool IsIssue => string.Equals(Content?.Type, "Issue", StringComparison.OrdinalIgnoreCase);
    public int Number => Content?.Number ?? 0;
}

public sealed class GhProjectItemContent
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Type { get; set; } = "";
    public string Url { get; set; } = "";
    public string Body { get; set; } = "";
    public string Repository { get; set; } = "";
}

/// <summary>gh project field-list --format json</summary>
public sealed class GhProjectFieldList
{
    public List<GhProjectField> Fields { get; set; } = [];

    /// <summary>The names of the Status field's options, in order; empty when there is no Status field.</summary>
    public List<string> StatusOptions
        => Fields.FirstOrDefault(f => f.Name.Equals("Status", StringComparison.OrdinalIgnoreCase))?.Options.Select(o => o.Name).ToList() ?? [];
}

public sealed class GhProjectField
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public List<GhProjectFieldOption> Options { get; set; } = [];
}

public sealed class GhProjectFieldOption
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>GraphQL's colour name, such as GREEN, and the description; both empty from gh project field-list, which gives neither.</summary>
    public string Color { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>gh project view --format json, and one entry of gh project list or a repository's projectsV2.</summary>
public sealed class GhProject
{
    public string Id { get; set; } = "";
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public bool Closed { get; set; }
    public GhUser? Owner { get; set; }
}

/// <summary>gh project list --format json</summary>
public sealed class GhProjectList
{
    public List<GhProject> Projects { get; set; } = [];
    public int TotalCount { get; set; }
}
