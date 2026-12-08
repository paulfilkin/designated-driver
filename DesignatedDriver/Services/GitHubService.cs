using System.IO;
using System.Text.RegularExpressions;
using DesignatedDriver.Core;
using DesignatedDriver.Models;

namespace DesignatedDriver.Services;

/// <summary>What a gh api call gave back, sorted by GhApi.Classify.</summary>
public sealed record ApiResult(ApiStatus Status, string Output, string Message)
{
    public bool Ok => Status == ApiStatus.Ok;
}

/// <summary>
/// The gh commands behind the workflow screens and the scan. Repository commands name the repository with -R,
/// so they work from the clone, from another folder, and for a repository that has no clone at all.
/// </summary>
public sealed partial class GitHubService(ICommandRunner runner, Func<RepositorySettings> repository, Func<BoardReference?> board)
{
    private RepositorySettings Repo => repository();
    private string? Folder => Repo.HasFolder ? Repo.Folder : null;

    public Task<CommandResult> RunAsync(CancellationToken ct, params string[] args)
        => runner.RunAsync("gh", args, Folder, null, ct);

    private async Task<CommandResult> MustAsync(CancellationToken ct, params string[] args)
    {
        var r = await RunAsync(ct, args).ConfigureAwait(false);
        return r.Succeeded ? r : throw new CommandFailedException(r);
    }

    /// <summary>The arguments with -R owner/name appended, when the repository is known.</summary>
    private static string[] InRepoOf(string ownerAndName, params string[] args)
        => ownerAndName.Length == 0 ? args : [.. args, "-R", ownerAndName];

    private string[] InRepo(params string[] args) => InRepoOf(Repo.OwnerAndName, args);

    private BoardReference Board => board() ?? throw new InvalidOperationException(Resources.Strings.Board_None);

    // Prerequisites

    public async Task<string> VersionAsync(CancellationToken ct)
    {
        var r = await runner.RunAsync("gh", ["--version"], null, null, ct).ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Split('\n')[0].Trim() : "";
    }

    public async Task<AuthStatus> AuthStatusAsync(CancellationToken ct)
    {
        // gh auth status writes to standard error in older versions and standard output in newer ones.
        var r = await runner.RunAsync("gh", ["auth", "status"], null, null, ct).ConfigureAwait(false);
        if (r.ExitCode == -1) return new AuthStatus();
        return AuthStatusParser.Parse(r.StandardOutput + "\n" + r.StandardError);
    }

    public async Task<string> LoginAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, "api", "user", "--jq", ".login").ConfigureAwait(false);
        return r.StandardOutput.Trim();
    }

    /// <summary>
    /// What is left of the hourly limit and when it resets, in UTC (issues 146 and 153), in one call: GraphQL's own
    /// rateLimit, which answers when its points are used up, or REST's from rate_limit. Nothing when it can't be read.
    /// </summary>
    public async Task<RateLimitState> RateLimitStateAsync(bool graphQl, CancellationToken ct)
    {
        var r = graphQl
            ? await RunAsync(ct, "api", "graphql", "-f", "query={ rateLimit { remaining resetAt } }", "--jq", ".data.rateLimit | .remaining, .resetAt").ConfigureAwait(false)
            : await RunAsync(ct, "api", "rate_limit", "--jq", ".resources.core | .remaining, .reset").ConfigureAwait(false);
        return r.Succeeded ? RateLimit.StateFrom(r.StandardOutput) : default;
    }

    /// <summary>The account's plan name (free, pro, ...). Empty when the token lacks the user scope, which hides it.</summary>
    public async Task<string> PlanNameAsync(CancellationToken ct)
    {
        var r = await RunAsync(ct, "api", "user", "--jq", ".plan.name // \"\"").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim() : "";
    }

    public Task<GhRepository> RepositoryAsync(CancellationToken ct) => RepositoryAsync(Repo.OwnerAndName, "viewerPermission,defaultBranchRef", ct);

    /// <summary>gh repo view --json with the given fields.</summary>
    public async Task<GhRepository> RepositoryAsync(string ownerAndName, string fields, CancellationToken ct)
    {
        var r = await MustAsync(ct, "repo", "view", ownerAndName, "--json", fields).ConfigureAwait(false);
        return GhJson.Parse<GhRepository>(r.StandardOutput);
    }

    // The REST API through gh api

    /// <summary>
    /// Runs gh api and sorts the outcome, without throwing: the scan wants to know about 403 and 404. A call GitHub
    /// refused for a rate limit does throw, as other commands do, so the limit is said and nothing is read from the
    /// refusal as a missing feature, file or repository (issue 152).
    /// </summary>
    public async Task<ApiResult> ApiAsync(CancellationToken ct, params string[] args)
    {
        var r = await RunAsync(ct, ["api", .. args]).ConfigureAwait(false);
        if (!r.Succeeded && RateLimit.Kind(r.Message) != RateLimitKind.None) throw new CommandFailedException(r);
        var status = r.ExitCode == -1 ? ApiStatus.Failed : GhApi.Classify(r.ExitCode, r.StandardError);
        return new ApiResult(status, r.StandardOutput, r.Message);
    }

    public async Task<GhRepositoryDetails?> RepositoryDetailsAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}").ConfigureAwait(false);
        return r.Ok ? GhJson.ParseRest<GhRepositoryDetails>(r.Output) : null;
    }

    /// <summary>The rules in effect on a branch. NotAvailable means rulesets need a paid plan or a public repository.</summary>
    public async Task<(ApiStatus Status, List<GhBranchRule> Rules)> BranchRulesAsync(string ownerAndName, string branch, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/rules/branches/{branch}").ConfigureAwait(false);
        return (r.Status, r.Ok ? GhJson.ParseRestList<GhBranchRule>(r.Output) : []);
    }

    /// <summary>The checks classic branch protection requires on a branch; empty when it has none or it can't be read.</summary>
    public async Task<List<string>> ClassicRequiredChecksAsync(string ownerAndName, string branch, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/branches/{branch}/protection/required_status_checks").ConfigureAwait(false);
        if (!r.Ok || r.Output.Trim().Length == 0) return [];
        try { return GhJson.ParseRest<GhClassicRequiredChecks>(r.Output).Names.ToList(); }
        catch (System.Text.Json.JsonException) { return []; }
    }

    public async Task<List<GhRuleset>> RulesetsAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/rulesets").ConfigureAwait(false);
        return r.Ok ? GhJson.ParseRestList<GhRuleset>(r.Output) : [];
    }

    /// <summary>True when Dependabot alerts are on, false when off, null when the call failed.</summary>
    public async Task<bool?> VulnerabilityAlertsEnabledAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/vulnerability-alerts").ConfigureAwait(false);
        return r.Status switch { ApiStatus.Ok => true, ApiStatus.NotFound => false, _ => null };
    }

    public async Task<List<GhWorkflow>> WorkflowsAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/actions/workflows").ConfigureAwait(false);
        return r.Ok ? GhJson.ParseRest<GhWorkflowList>(r.Output).Workflows : [];
    }

    /// <summary>The repository's most recent releases, newest first; empty when there are none or they can't be read.</summary>
    public async Task<List<GhRelease>> ReleasesAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/releases?per_page=30").ConfigureAwait(false);
        return r.Ok ? GhJson.ParseRestList<GhRelease>(r.Output) : [];
    }

    /// <summary>A file's text from the repository on GitHub's default branch, or null when it can't be read.</summary>
    public async Task<string?> FileTextAsync(string ownerAndName, string path, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/contents/{path}").ConfigureAwait(false);
        if (!r.Ok) return null;
        try { return GhJson.ParseRest<GhFileContent>(r.Output).Text; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException) { return null; }
    }

    /// <summary>The entries of a folder in the repository on GitHub; empty when the folder doesn't exist.</summary>
    public async Task<List<GhContentEntry>> ContentsAsync(string ownerAndName, string path, CancellationToken ct)
    {
        var r = await ApiAsync(ct, path.Length == 0 ? $"repos/{ownerAndName}/contents" : $"repos/{ownerAndName}/contents/{path}").ConfigureAwait(false);
        if (!r.Ok || !r.Output.TrimStart().StartsWith('[')) return [];
        return GhJson.ParseRestList<GhContentEntry>(r.Output);
    }

    /// <summary>The text of one file in the repository on GitHub, or null when it doesn't exist.</summary>
    public async Task<string?> FileContentAsync(string ownerAndName, string path, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/contents/{path}", "-H", "Accept: application/vnd.github.raw+json").ConfigureAwait(false);
        return r.Ok ? r.Output : null;
    }

    /// <summary>
    /// The repository's issue forms on GitHub's default branch, where GitHub's own New issue page reads them, in
    /// file name order, each read as a New issue choice (issue 88). Empty when there are none; null when the
    /// folder or a form can't be read, so New issue falls back to its built-in choices and says why.
    /// </summary>
    public async Task<List<IssueChoice>?> IssueFormsAsync(string ownerAndName, CancellationToken ct)
    {
        var folder = await ApiAsync(ct, $"repos/{ownerAndName}/contents/.github/ISSUE_TEMPLATE").ConfigureAwait(false);
        if (folder.Status == ApiStatus.NotFound) return [];
        if (!folder.Ok || !folder.Output.TrimStart().StartsWith('[')) return null;
        var forms = new List<IssueChoice>();
        foreach (var entry in GhJson.ParseRestList<GhContentEntry>(folder.Output).Where(e => !e.IsDirectory && IssueForms.IsForm(e.Path)).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var text = await FileContentAsync(ownerAndName, entry.Path, ct).ConfigureAwait(false);
            if (text is null) return null;
            if (IssueForms.Read(text, entry.Name) is { } form) forms.Add(form);
        }
        return forms;
    }

    /// <summary>User or Organization, for building the right project board URL.</summary>
    public async Task<string> OwnerTypeAsync(string owner, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"users/{owner}", "--jq", ".type").ConfigureAwait(false);
        return r.Ok ? r.Output.Trim() : "";
    }

    // Labels

    public async Task<List<GhLabel>> LabelsAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepoOf(ownerAndName, "label", "list", "--json", "name,color,description", "--limit", "200")).ConfigureAwait(false);
        return GhJson.ParseList<GhLabel>(r.StandardOutput);
    }

    // Issues

    // Author and creation date for Start work's issue card (issue 89).
    private const string IssueFields = "number,title,labels,assignees,body,url,state,author,createdAt";

    public async Task<GhIssue> IssueAsync(int number, CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("issue", "view", number.ToString(), "--json", IssueFields)).ConfigureAwait(false);
        return GhJson.Parse<GhIssue>(r.StandardOutput);
    }

    /// <summary>An issue's comments, oldest first, for Start work's card and the Triage screen (issues 111 and 112).</summary>
    public async Task<List<GhIssueComment>> IssueCommentsAsync(int number, CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("issue", "view", number.ToString(), "--json", "comments")).ConfigureAwait(false);
        return [.. GhJson.Parse<GhIssue>(r.StandardOutput).Comments.OrderBy(c => c.CreatedAt)];
    }

    /// <summary>The numbers of the open issues that mention the signed-in user, for the Triage screen (issue 112).</summary>
    public async Task<List<int>> MentionedIssuesAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("issue", "list", "--search", "mentions:@me", "--state", "open", "--limit", "200", "--json", "number")).ConfigureAwait(false);
        return [.. GhJson.ParseList<GhIssue>(r.StandardOutput).Select(i => i.Number)];
    }

    /// <summary>How many issues one GraphQL call asks about, so the command line stays well within Windows' limit.</summary>
    public const int ActivityBatch = 50;

    /// <summary>
    /// Each listed issue's comment count and last comment, for the Triage screen's comment lines (issue 112): one GraphQL
    /// call per batch, an alias per issue, so no issue's comments are read in full. An issue left out could not be read;
    /// a call that fails leaves its issues out rather than stopping the list.
    /// </summary>
    public async Task<Dictionary<int, TriageActivity>> IssueActivityAsync(IReadOnlyCollection<int> numbers, CancellationToken ct)
    {
        var activity = new Dictionary<int, TriageActivity>();
        if (Repo.OwnerAndName.Length == 0) return activity;
        foreach (var batch in numbers.Distinct().Chunk(ActivityBatch))
        {
            var fields = string.Concat(batch.Select(n => $" i{n}: issue(number: {n}) {{ comments(last: 1) {{ totalCount nodes {{ createdAt author {{ login }} }} }} }}"));
            var query = "query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) {" + fields + " } }";
            var r = await ApiAsync(ct, "graphql", "-f", "query=" + query, "-f", "owner=" + Repo.Owner, "-f", "name=" + Repo.Name, "--jq", ".data.repository").ConfigureAwait(false);
            if (!r.Ok || !r.Output.TrimStart().StartsWith('{')) continue;
            Dictionary<string, GhIssueActivity?> read;
            try { read = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, GhIssueActivity?>>(r.Output, GhJson.Options) ?? []; }
            catch (System.Text.Json.JsonException) { continue; }
            foreach (var n in batch)
            {
                if (read.GetValueOrDefault($"i{n}") is not { } issue) continue;
                var last = issue.Comments.Nodes.LastOrDefault();
                activity[n] = new TriageActivity(issue.Comments.TotalCount, last?.Author?.Login ?? "", last?.CreatedAt ?? default);
            }
        }
        return activity;
    }

    /// <summary>Adds and removes an issue's labels in one gh issue edit call, for Triage (issue 113); nothing runs when there is nothing to change.</summary>
    public async Task EditLabelsAsync(int number, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken ct)
    {
        if (add.Count == 0 && remove.Count == 0) return;
        var args = new List<string> { "issue", "edit", number.ToString() };
        foreach (var label in add) args.AddRange(["--add-label", label]);
        foreach (var label in remove) args.AddRange(["--remove-label", label]);
        await MustAsync(ct, InRepo([.. args])).ConfigureAwait(false);
    }

    /// <summary>Posts a comment on an issue, passed through a file so line breaks and quotes arrive as written (issue 112).</summary>
    public async Task CommentOnIssueAsync(int number, string body, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-comment-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, body, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            await MustAsync(ct, InRepo("issue", "comment", number.ToString(), "--body-file", file)).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    public async Task<List<GhIssue>> OpenIssuesAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("issue", "list", "--state", "open", "--limit", "200", "--json", IssueFields)).ConfigureAwait(false);
        return GhJson.ParseList<GhIssue>(r.StandardOutput);
    }

    public async Task<List<GhIssue>> MyIssuesAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("issue", "list", "--assignee", "@me", "--state", "open", "--limit", "100", "--json", IssueFields)).ConfigureAwait(false);
        return GhJson.ParseList<GhIssue>(r.StandardOutput);
    }

    public Task AssignToMeAsync(int number, CancellationToken ct) => MustAsync(ct, InRepo("issue", "edit", number.ToString(), "--add-assignee", "@me"));

    // Project board

    public bool HasBoard => board() is not null;

    public async Task<GhProjectItemList> ProjectItemsAsync(CancellationToken ct)
    {
        var b = Board;
        var r = await MustAsync(ct, "project", "item-list", b.Number.ToString(), "--owner", b.Owner, "--format", "json", "--limit", "200").ConfigureAwait(false);
        return GhJson.Parse<GhProjectItemList>(r.StandardOutput);
    }

    public Task<GhProject> ProjectAsync(CancellationToken ct) => ProjectAsync(Board, ct);

    public async Task<GhProject> ProjectAsync(BoardReference b, CancellationToken ct)
    {
        var r = await MustAsync(ct, "project", "view", b.Number.ToString(), "--owner", b.Owner, "--format", "json").ConfigureAwait(false);
        return GhJson.Parse<GhProject>(r.StandardOutput);
    }

    public Task<GhProjectFieldList> ProjectFieldsAsync(CancellationToken ct) => ProjectFieldsAsync(Board, ct);

    public async Task<GhProjectFieldList> ProjectFieldsAsync(BoardReference b, CancellationToken ct)
    {
        var r = await MustAsync(ct, "project", "field-list", b.Number.ToString(), "--owner", b.Owner, "--format", "json").ConfigureAwait(false);
        return GhJson.Parse<GhProjectFieldList>(r.StandardOutput);
    }

    /// <summary>The projects an owner has, for finding the board when the repository names none.</summary>
    public async Task<List<GhProject>> ProjectsAsync(string owner, CancellationToken ct)
    {
        var r = await RunAsync(ct, "project", "list", "--owner", owner, "--format", "json", "--limit", "100").ConfigureAwait(false);
        return r.Succeeded ? GhJson.Parse<GhProjectList>(r.StandardOutput).Projects : [];
    }

    /// <summary>
    /// Moves an issue's card in one call, by the issue's URL and the column's name (issue 125), which reads far less of
    /// the board than looking the ids up: GitHub's secondary limit refused the longer route on 4 December 2026. False
    /// when gh refuses it for any reason, such as an older gh without --url and --field, a column the board hasn't
    /// got or an issue not on the board; the caller then takes the route by ids, which says which it was.
    /// </summary>
    public async Task<bool> MoveCardByUrlAsync(string issueUrl, string columnName, CancellationToken ct)
    {
        if (issueUrl.Length == 0) return false;
        var b = Board;
        var r = await RunAsync(ct, "project", "item-edit", b.Number.ToString(), "--owner", b.Owner, "--url", issueUrl,
            "--field", "Status", "--value", columnName).ConfigureAwait(false);
        return r.Succeeded;
    }

    /// <summary>
    /// Moves an issue's card by its URL in one call, else by its item id as before. Returns false when the board has no
    /// such column.
    /// </summary>
    public async Task<bool> MoveCardAsync(string issueUrl, string itemId, string columnName, CancellationToken ct)
        => await MoveCardByUrlAsync(issueUrl, columnName, ct).ConfigureAwait(false)
            || await MoveCardAsync(itemId, columnName, ct).ConfigureAwait(false);

    /// <summary>
    /// Start work's move of the issue's card, reporting what happened in place of throwing (issue 169): a move that
    /// GitHub refuses, as its secondary limit does after heavy board reads, mustn't stop the branch being made.
    /// </summary>
    public async Task<(CardMove Move, string Error)> MoveCardForStartAsync(bool hasBoard, string issueUrl, string? itemId, string columnName, CancellationToken ct)
    {
        if (itemId is null) return (hasBoard ? CardMove.NotOnBoard : CardMove.NoBoard, "");
        try
        {
            return (await MoveCardAsync(issueUrl, itemId, columnName, ct).ConfigureAwait(false) ? CardMove.Moved : CardMove.NoColumn, "");
        }
        catch (CommandFailedException ex)
        {
            return (CardMove.Refused, ex.Message);
        }
    }

    /// <summary>
    /// Submit's move of the issue's card once its pull request is open (issues 100, 125, 200): to the column the
    /// settings name, else to the board's own spelling of In review, read from its Status options only then, and
    /// nowhere on a board without it. One call by the issue's URL; the board's items are read only when that is refused.
    /// </summary>
    public async Task<(ReviewMove Move, string Column)> MoveToReviewAsync(string issueUrl, int issueNumber, string settingsColumn, CancellationToken ct)
    {
        var column = settingsColumn.Trim();
        if (column.Length == 0)
        {
            column = BoardColumns.InReviewFor("", (await ProjectFieldsAsync(ct).ConfigureAwait(false)).StatusOptions);
            if (column.Length == 0) return (ReviewMove.NoneOnBoard, "");
        }
        if (await MoveCardByUrlAsync(issueUrl, column, ct).ConfigureAwait(false)) return (ReviewMove.Moved, column);
        var item = (await ProjectItemsAsync(ct).ConfigureAwait(false)).Items.FirstOrDefault(i => i.IsIssue && i.Number == issueNumber);
        if (item is null) return (ReviewMove.NotOnBoard, column);
        return (await MoveCardAsync(item.Id, column, ct).ConfigureAwait(false) ? ReviewMove.Moved : ReviewMove.NoColumn, column);
    }

    /// <summary>An issue's URL on GitHub, for moving its card by URL.</summary>
    public static string IssueUrlOf(string ownerAndName, int number) => $"https://github.com/{ownerAndName}/issues/{number}";

    /// <summary>
    /// Moves a card by looking the IDs up by name at run time: the project, its Status field and the option.
    /// Returns false when the board has no such column. The route when the move by URL is refused (issue 125).
    /// </summary>
    public async Task<bool> MoveCardAsync(string itemId, string columnName, CancellationToken ct)
    {
        var project = await ProjectAsync(ct).ConfigureAwait(false);
        var fields = await ProjectFieldsAsync(ct).ConfigureAwait(false);
        var status = fields.Fields.FirstOrDefault(f => f.Name.Equals("Status", StringComparison.OrdinalIgnoreCase));
        var option = status?.Options.FirstOrDefault(o => o.Name.Equals(columnName, StringComparison.OrdinalIgnoreCase));
        if (status is null || option is null) return false;

        await MustAsync(ct, "project", "item-edit", "--project-id", project.Id, "--id", itemId,
            "--field-id", status.Id, "--single-select-option-id", option.Id).ConfigureAwait(false);
        return true;
    }

    // Pull requests

    // createdAt for how long a new pull request's checks may take to start (issue 119). isCrossRepository for Tidy
    // up's list of branches that aren't in the clone: one from a fork isn't on origin (issue 166).
    private const string PullRequestListFields = "number,title,headRefName,reviewDecision,statusCheckRollup,url,author,mergeStateStatus,isDraft,state,createdAt,isCrossRepository";

    public async Task<List<GhPullRequest>> MyPullRequestsAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("pr", "list", "--author", "@me", "--json", PullRequestListFields)).ConfigureAwait(false);
        return GhJson.ParseList<GhPullRequest>(r.StandardOutput);
    }

    public async Task<List<GhPullRequest>> AwaitingReviewAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("pr", "list", "--search", "review:required", "--json", PullRequestListFields)).ConfigureAwait(false);
        return GhJson.ParseList<GhPullRequest>(r.StandardOutput);
    }

    /// <summary>Every open pull request, for the Review screen: the ones waiting for review and the ones ready to merge.</summary>
    public Task<List<GhPullRequest>> OpenPullRequestsAsync(CancellationToken ct) => OpenPullRequestsAsync(Repo.OwnerAndName, ct);

    public async Task<List<GhPullRequest>> OpenPullRequestsAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepoOf(ownerAndName, "pr", "list", "--state", "open", "--limit", "100", "--json", PullRequestListFields)).ConfigureAwait(false);
        return GhJson.ParseList<GhPullRequest>(r.StandardOutput);
    }

    /// <summary>
    /// Every open pull request's number and the files it changes, in one call, for Status's shared-files notes
    /// (issue 99). GitHub gives at most 100 files per pull request this way.
    /// </summary>
    public async Task<List<GhPullRequest>> OpenPullRequestFilesAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("pr", "list", "--state", "open", "--limit", "100", "--json", "number,files")).ConfigureAwait(false);
        return GhJson.ParseList<GhPullRequest>(r.StandardOutput);
    }

    /// <summary>One pull request with the list's fields, read fresh.</summary>
    public async Task<GhPullRequest> PullRequestAsync(int number, CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("pr", "view", number.ToString(), "--json", PullRequestListFields)).ConfigureAwait(false);
        return GhJson.Parse<GhPullRequest>(r.StandardOutput);
    }

    /// <summary>How long a merge waits for GitHub to work out a pull request's merge state before giving up on it.</summary>
    public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(1);
    public const int SettleAttempts = 10;

    /// <summary>
    /// The pull request once GitHub has worked out its merge state. After main moves GitHub reports the state as
    /// unknown for a few seconds; this reads again, with a pause between reads, until it is known or the
    /// attempts run out, so a merge never acts on a state that was true before the last merge.
    /// </summary>
    public async Task<GhPullRequest> SettledPullRequestAsync(int number, TimeSpan delay, CancellationToken ct)
    {
        GhPullRequest pr = await PullRequestAsync(number, ct).ConfigureAwait(false);
        for (int attempt = 1; attempt < SettleAttempts && ReviewRules.IsComputing(pr); attempt++)
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct).ConfigureAwait(false);
            pr = await PullRequestAsync(number, ct).ConfigureAwait(false);
        }
        return pr;
    }

    /// <summary>Every open pull request, read again while any has an unknown merge state, so the list shows what is true now.</summary>
    public async Task<List<GhPullRequest>> OpenPullRequestsSettledAsync(TimeSpan delay, CancellationToken ct)
    {
        var list = await OpenPullRequestsAsync(ct).ConfigureAwait(false);
        for (int attempt = 1; attempt < SettleAttempts && list.Any(ReviewRules.IsComputing); attempt++)
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct).ConfigureAwait(false);
            list = await OpenPullRequestsAsync(ct).ConfigureAwait(false);
        }
        return list;
    }

    /// <summary>The open pull request for a branch, or null when there is none.</summary>
    public async Task<GhPullRequest?> PullRequestForBranchAsync(string branch, CancellationToken ct)
    {
        var pr = await LatestPullRequestForBranchAsync(branch, ct).ConfigureAwait(false);
        return pr is not null && pr.State.Equals("OPEN", StringComparison.OrdinalIgnoreCase) ? pr : null;
    }

    /// <summary>
    /// The pull request gh shows for a branch, in any state, or null when it has none. A merged one, with its head
    /// commit, tells Save and share and Submit that the branch's work is already on the default branch (issue 167).
    /// </summary>
    public async Task<GhPullRequest?> LatestPullRequestForBranchAsync(string branch, CancellationToken ct)
    {
        var r = await RunAsync(ct, InRepo("pr", "view", branch, "--json", "number,title,url,state,headRefName,headRefOid,body,statusCheckRollup,reviewDecision,mergeStateStatus,createdAt")).ConfigureAwait(false);
        return r.Succeeded ? GhJson.Parse<GhPullRequest>(r.StandardOutput) : null;
    }

    public async Task<GhPullRequest> PullRequestFilesAsync(int number, CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("pr", "view", number.ToString(), "--json", "number,title,url,files")).ConfigureAwait(false);
        return GhJson.Parse<GhPullRequest>(r.StandardOutput);
    }

    /// <summary>Opens the pull request with the body passed through a file. Returns its number and URL.</summary>
    public async Task<(int Number, string Url)> CreatePullRequestAsync(string title, string body, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-pr-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, body, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            var r = await MustAsync(ct, InRepo("pr", "create", "--base", Repo.DefaultBranch, "--title", title, "--body-file", file)).ConfigureAwait(false);
            var url = PullRequestUrl().Match(r.StandardOutput + "\n" + r.StandardError);
            return url.Success ? (int.Parse(url.Groups[1].Value), url.Value) : (0, r.StandardOutput.Trim());
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    /// <summary>
    /// When the pull request's latest commit was made, in UTC; null when it can't be read. Read only while a pull
    /// request has no checks, for how long they may take to start (issue 119).
    /// </summary>
    public async Task<DateTime?> LatestCommitDateAsync(int number, CancellationToken ct)
    {
        var r = await RunAsync(ct, InRepo("pr", "view", number.ToString(), "--json", "commits", "--jq", ".commits[-1].committedDate")).ConfigureAwait(false);
        return r.Succeeded && DateTime.TryParse(r.StandardOutput.Trim(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : null;
    }

    private const string ActivityQuery = "query($owner: String!, $name: String!, $number: Int!) { repository(owner: $owner, name: $name) { pullRequest(number: $number) {"
        + " headRefOid"
        + " reviews(last: 100) { nodes { id state submittedAt body author { login } commit { oid } comments(first: 100) { nodes { createdAt body path author { login } } } } }"
        + " commits(last: 100) { nodes { commit { oid messageHeadline committedDate parents(first: 2) { totalCount } author { name user { login } } } } }"
        + " comments(last: 100) { nodes { createdAt body author { login } } }"
        + " } } }";

    /// <summary>
    /// What has happened on a pull request since its latest changes-requested review (issue 201), from one GraphQL
    /// call, with the head commit for the link to the changes since. Null when no review requested changes or the read
    /// failed: Review then shows the pull request as before.
    /// </summary>
    public async Task<(SinceReview Since, string HeadOid)?> ActivitySinceReviewAsync(int number, CancellationToken ct)
    {
        if (Repo.OwnerAndName.Length == 0) return null;
        var r = await ApiAsync(ct, "graphql", "-f", "query=" + ActivityQuery, "-f", "owner=" + Repo.Owner, "-f", "name=" + Repo.Name,
            "-F", "number=" + number, "--jq", ".data.repository.pullRequest").ConfigureAwait(false);
        if (!r.Ok || !r.Output.TrimStart().StartsWith('{')) return null;
        GhPullRequestActivity? read;
        try { read = System.Text.Json.JsonSerializer.Deserialize<GhPullRequestActivity>(r.Output, GhJson.Options); }
        catch (System.Text.Json.JsonException) { return null; }
        if (read is null) return null;

        var reviews = read.Reviews.Nodes.Select(v => new ActivityReview(v.Id, v.Author?.Login ?? "", v.State, v.SubmittedAt ?? default, v.Commit?.Oid ?? "")).ToList();
        var commits = read.Commits.Nodes.Select(n => n.Commit)
            .Select(c => new ActivityCommit(c.Oid, c.MessageHeadline, c.Author?.User?.Login is { Length: > 0 } login ? login : c.Author?.Name ?? "", c.CommittedDate, c.Parents.TotalCount > 1)).ToList();
        var comments = read.Comments.Nodes.Select(c => new ActivityComment(ActivityCommentKind.Conversation, c.Author?.Login ?? "", c.CreatedAt, c.Body, "", ""))
            // A pending review's comments are a draft only its writer sees.
            .Concat(read.Reviews.Nodes.Where(v => v.SubmittedAt is not null).SelectMany(v => v.Comments.Nodes.Select(c => new ActivityComment(ActivityCommentKind.Line, c.Author?.Login ?? "", c.CreatedAt, c.Body, c.Path, v.Id))))
            .Concat(read.Reviews.Nodes.Where(v => v.Body.Trim().Length > 0 && v.SubmittedAt is not null)
                .Select(v => new ActivityComment(ActivityCommentKind.Review, v.Author?.Login ?? "", v.SubmittedAt!.Value, v.Body, "", v.Id)));
        return ReviewActivity.Since(reviews, commits, comments) is { } since ? (since, read.HeadRefOid) : null;
    }

    /// <summary>
    /// The checks the default branch's rules require: a ruleset's required status checks, else classic branch
    /// protection's, read only when the rules name none (issue 119). Empty when neither requires one or they can't be read.
    /// </summary>
    public async Task<List<string>> RequiredChecksAsync(IReadOnlyList<GhBranchRule>? rules, string ownerAndName, string branch, CancellationToken ct)
    {
        var fromRules = (rules ?? []).SelectMany(r => r.RequiredChecks).Distinct(StringComparer.Ordinal).ToList();
        if (fromRules.Count > 0 || ownerAndName.Length == 0 || branch.Length == 0) return fromRules;
        return await ClassicRequiredChecksAsync(ownerAndName, branch, ct).ConfigureAwait(false);
    }

    /// <summary>gh pr checks exits non-zero while checks run or fail; the JSON is still read.</summary>
    public async Task<List<GhCheck>> ChecksAsync(int number, CancellationToken ct)
    {
        var r = await RunAsync(ct, InRepo("pr", "checks", number.ToString(), "--json", "name,state,bucket,link,workflow")).ConfigureAwait(false);
        var json = r.StandardOutput.Trim();
        if (json.StartsWith('[')) return GhJson.ParseList<GhCheck>(json);
        if (r.ExitCode == -1 || (!r.Succeeded && !r.StandardError.Contains("no checks", StringComparison.OrdinalIgnoreCase)))
            throw new CommandFailedException(r);
        return [];
    }

    /// <summary>
    /// The user's merged pull requests, newest first, each with its branch and the commit that was merged. A branch
    /// name alone doesn't say a local branch is merged: it may hold commits made since, or be new work under a name
    /// used before (issue 167).
    /// </summary>
    public async Task<List<GhPullRequest>> MyMergedPullRequestsAsync(CancellationToken ct)
    {
        var r = await MustAsync(ct, InRepo("pr", "list", "--state", "merged", "--author", "@me", "--limit", "200", "--json", "number,headRefName,headRefOid")).ConfigureAwait(false);
        return GhJson.ParseList<GhPullRequest>(r.StandardOutput);
    }

    // Review (admins)

    public Task ApproveAsync(int number, CancellationToken ct) => MustAsync(ct, InRepo("pr", "review", number.ToString(), "--approve"));

    public async Task RequestChangesAsync(int number, string comment, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-review-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, comment, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            await MustAsync(ct, InRepo("pr", "review", number.ToString(), "--request-changes", "--body-file", file)).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    public Task MergeAsync(int number, CancellationToken ct) => MustAsync(ct, InRepo("pr", "merge", number.ToString(), "--squash", "--delete-branch"));

    /// <summary>
    /// The admin bypass: the typed reason is posted as a comment on the pull request first, so the record exists
    /// before the merge, then the merge runs with --admin, squashing and deleting the branch.
    /// </summary>
    public async Task BypassMergeAsync(int number, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A bypass needs a reason.", nameof(reason));
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-bypass-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, reason.Trim() + "\n", new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            await MustAsync(ct, InRepo("pr", "comment", number.ToString(), "--body-file", file)).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
        await MustAsync(ct, InRepo("pr", "merge", number.ToString(), "--squash", "--admin", "--delete-branch")).ConfigureAwait(false);
    }

    public Task UpdateBranchAsync(int number, CancellationToken ct) => MustAsync(ct, InRepo("pr", "update-branch", number.ToString()));

    /// <summary>Posts a comment on a pull request, passed through a file so line breaks and quotes arrive as written.</summary>
    public async Task CommentOnPullRequestAsync(int number, string body, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-comment-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, body, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            await MustAsync(ct, InRepo("pr", "comment", number.ToString(), "--body-file", file)).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    [GeneratedRegex(@"https://github\.com/[^/\s]+/[^/\s]+/pull/(\d+)")]
    private static partial Regex PullRequestUrl();
}
