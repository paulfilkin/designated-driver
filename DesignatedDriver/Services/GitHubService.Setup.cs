using System.IO;
using System.Text.RegularExpressions;
using DesignatedDriver.Core;
using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Services;

/// <summary>The gh commands the set-up runs. Each names the repository, because it is not current until the last step.</summary>
public sealed partial class GitHubService
{
    private Task<CommandResult> MustInFolderAsync(string? folder, CancellationToken ct, params string[] args)
        => MustInFolderAsync(folder, null, ct, args);

    private async Task<CommandResult> MustInFolderAsync(string? folder, string? standardInput, CancellationToken ct, params string[] args)
    {
        var r = await runner.RunAsync("gh", args, folder, null, ct, standardInput).ConfigureAwait(false);
        return r.Succeeded ? r : throw new CommandFailedException(r);
    }

    // Repository

    /// <summary>gh repo create for a new repository on GitHub. The clone is made by git afterwards, over the chosen protocol.</summary>
    public Task CreateAsync(string ownerAndName, bool isPrivate, string description, CancellationToken ct)
    {
        var args = new List<string> { "repo", "create", ownerAndName, isPrivate ? "--private" : "--public" };
        if (description.Length > 0) args.AddRange(["--description", description]);
        return MustInFolderAsync(null, ct, [.. args]);
    }

    /// <summary>gh's own git protocol for github.com (https or ssh), the default for the tool's setting; empty when unknown.</summary>
    public async Task<string> GitProtocolAsync(CancellationToken ct)
    {
        var r = await RunAsync(ct, "config", "get", "-h", "github.com", "git_protocol").ConfigureAwait(false);
        return r.Succeeded ? r.StandardOutput.Trim().ToLowerInvariant() : "";
    }

    /// <summary>gh repo create from an existing local repository, adding origin. The push is git's, over the chosen protocol.</summary>
    public Task CreateFromFolderAsync(string ownerAndName, bool isPrivate, string description, string folder, CancellationToken ct)
    {
        var args = new List<string> { "repo", "create", ownerAndName, isPrivate ? "--private" : "--public", "--source", ".", "--remote", "origin" };
        if (description.Length > 0) args.AddRange(["--description", description]);
        return MustInFolderAsync(folder, ct, [.. args]);
    }

    /// <summary>gh repo edit with the convention's settings (section 3.4 of the design, without the ruleset).</summary>
    public Task EditRepositoryAsync(string ownerAndName, string description, bool discussions, IReadOnlyList<string> topics, CancellationToken ct)
    {
        var args = new List<string>
        {
            "repo", "edit", ownerAndName,
            "--enable-squash-merge", "--enable-merge-commit=false", "--enable-rebase-merge=false",
            "--squash-merge-commit-message", "pr-title",
            "--delete-branch-on-merge", "--allow-update-branch",
            "--enable-issues", "--enable-projects", "--enable-wiki=false",
            discussions ? "--enable-discussions" : "--enable-discussions=false",
        };
        if (description.Length > 0) args.AddRange(["--description", description]);
        foreach (var t in topics) args.AddRange(["--add-topic", t]);
        return MustInFolderAsync(null, ct, [.. args]);
    }

    public async Task<bool?> AutomatedSecurityFixesEnabledAsync(string ownerAndName, CancellationToken ct)
    {
        var r = await ApiAsync(ct, $"repos/{ownerAndName}/automated-security-fixes", "--jq", ".enabled").ConfigureAwait(false);
        if (!r.Ok) return r.Status == ApiStatus.NotFound ? false : null;
        return r.Output.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>gh api -X PUT on a path with no body, for the switches that are turned on by PUT.</summary>
    public async Task PutAsync(string path, CancellationToken ct)
    {
        var r = await ApiAsync(ct, "-X", "PUT", path).ConfigureAwait(false);
        if (!r.Ok) throw new CommandFailedException(new CommandResult("gh", ["api", "-X", "PUT", path], 1, r.Output, r.Message, TimeSpan.Zero));
    }

    // Labels

    public Task CreateLabelAsync(string ownerAndName, ConventionLabel label, CancellationToken ct)
        => MustInFolderAsync(null, ct, "label", "create", label.Name, "--color", label.Color, "--description", label.Description, "--force", "-R", ownerAndName);

    /// <summary>Renames a label to the convention's, with its colour and description; issues keep it under the new name.</summary>
    public Task RenameLabelAsync(string ownerAndName, string from, ConventionLabel label, CancellationToken ct)
        => MustInFolderAsync(null, ct, "label", "edit", from, "--name", label.Name, "--color", label.Color, "--description", label.Description, "-R", ownerAndName);

    // Board

    /// <summary>Creates a user-owned project and returns it, owner login included.</summary>
    public async Task<GhProject> CreateProjectAsync(string title, CancellationToken ct)
    {
        var r = await MustInFolderAsync(null, ct, "project", "create", "--owner", "@me", "--title", title, "--format", "json").ConfigureAwait(false);
        return GhJson.Parse<GhProject>(r.StandardOutput);
    }

    public Task LinkProjectAsync(BoardReference board, string ownerAndName, CancellationToken ct)
        => MustInFolderAsync(null, ct, "project", "link", board.Number.ToString(), "--owner", board.Owner, "-R", ownerAndName);

    /// <summary>Adds an issue or pull request to a board by URL and returns the item id.</summary>
    public async Task<string> AddToBoardAsync(BoardReference board, string url, CancellationToken ct)
    {
        var r = await MustInFolderAsync(null, ct, "project", "item-add", board.Number.ToString(), "--owner", board.Owner, "--url", url, "--format", "json").ConfigureAwait(false);
        return GhJson.Parse<GhProjectItem>(r.StandardOutput).Id;
    }

    /// <summary>Sets an item's Status by column name, looking the ids up at run time. False when the board has no such column.</summary>
    public async Task<bool> SetItemStatusAsync(BoardReference board, string itemId, string columnName, CancellationToken ct)
    {
        var project = await ProjectAsync(board, ct).ConfigureAwait(false);
        var fields = await ProjectFieldsAsync(board, ct).ConfigureAwait(false);
        var status = fields.Fields.FirstOrDefault(f => f.Name.Equals("Status", StringComparison.OrdinalIgnoreCase));
        var option = status?.Options.FirstOrDefault(o => o.Name.Equals(columnName, StringComparison.OrdinalIgnoreCase));
        if (status is null || option is null) return false;
        await MustInFolderAsync(null, ct, "project", "item-edit", "--project-id", project.Id, "--id", itemId,
            "--field-id", status.Id, "--single-select-option-id", option.Id).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// A board's Status field through GraphQL, for a user's board or an organisation's: its id, and each option's id,
    /// name, colour and description, which gh project field-list doesn't give. Null when the board has no such field.
    /// </summary>
    public async Task<(string FieldId, List<StatusOption> Options)?> StatusFieldAsync(BoardReference board, CancellationToken ct)
    {
        const string field = "field(name: $field) { ... on ProjectV2SingleSelectField { id options { id name color description } } }";
        const string query = "query($owner: String!, $number: Int!, $field: String!) { repositoryOwner(login: $owner) { "
            + "... on User { projectV2(number: $number) { " + field + " } } "
            + "... on Organization { projectV2(number: $number) { " + field + " } } } }";
        var r = await MustInFolderAsync(null, ct, "api", "graphql", "-f", "query=" + query, "-f", "owner=" + board.Owner, "-F", "number=" + board.Number,
            "-f", "field=Status", "--jq", ".data.repositoryOwner.projectV2.field").ConfigureAwait(false);
        if (!r.StandardOutput.TrimStart().StartsWith('{')) return null;
        var status = GhJson.Parse<GhProjectField>(r.StandardOutput);
        if (status.Id.Length == 0) return null;
        return (status.Id, status.Options.Select(o => new StatusOption(o.Id, o.Name, o.Color, o.Description)).ToList());
    }

    /// <summary>
    /// Adds the convention's missing columns, of Backlog and In review, to a board's Status field (issue 154), and
    /// returns the field's option names afterwards. Every option the field has is sent back with its id, which keeps
    /// it, so GitHub's built-in automations stay on; only the new ones get new ids. The query and its variables go in
    /// on standard input. Nothing is written when no column is missing.
    /// </summary>
    public async Task<List<string>> AddBoardColumnsAsync(BoardReference board, CancellationToken ct)
    {
        var status = await StatusFieldAsync(board, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException(string.Format(Strings.Setup_BoardNoStatus, board.Number));
        var wanted = ConventionBoard.WithAddedColumns(status.Options);
        if (wanted.Count == status.Options.Count) return [.. status.Options.Select(o => o.Name)];

        var r = await MustInFolderAsync(null, BoardColumnsRequest(status.FieldId, wanted), ct, "api", "graphql", "--input", "-",
            "--jq", ".data.updateProjectV2Field.projectV2Field.options").ConfigureAwait(false);
        var after = r.StandardOutput.TrimStart().StartsWith('[') ? GhJson.ParseList<GhProjectFieldOption>(r.StandardOutput) : [];
        // An option that came back under another id has lost its place in the board's workflows.
        var changed = status.Options.Where(o => !after.Any(x => x.Id == o.Id)).Select(o => o.Name).ToList();
        if (changed.Count > 0) throw new InvalidOperationException(string.Format(Strings.Setup_BoardIdsChanged, board.Number, TextList.And(changed)));
        return [.. after.Select(o => o.Name)];
    }

    /// <summary>The body of the updateProjectV2Field request: the query, and the field's id with every option as variables.</summary>
    internal static string BoardColumnsRequest(string fieldId, IReadOnlyList<StatusOption> options)
    {
        const string query = "mutation($input: UpdateProjectV2FieldInput!) { updateProjectV2Field(input: $input) { projectV2Field { "
            + "... on ProjectV2SingleSelectField { options { id name } } } } }";
        var list = options.Select(o =>
        {
            // An option sent with its id keeps it; one without is new.
            var option = new Dictionary<string, string>();
            if (o.Id.Length > 0) option["id"] = o.Id;
            option["name"] = o.Name;
            option["color"] = o.Color;
            option["description"] = o.Description;
            return option;
        }).ToList();
        var input = new Dictionary<string, object> { ["fieldId"] = fieldId, ["singleSelectOptions"] = list };
        return System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["query"] = query, ["variables"] = new Dictionary<string, object> { ["input"] = input } });
    }

    // Secrets

    /// <summary>
    /// The names of the repository's secrets for Actions, or with dependabot set, for Dependabot, whose runs read only
    /// its own. Empty when they can't be read.
    /// </summary>
    public async Task<List<string>> SecretNamesAsync(string ownerAndName, CancellationToken ct, bool dependabot = false)
        => await SecretNamesOrNullAsync(ownerAndName, ct, dependabot).ConfigureAwait(false) ?? [];

    /// <summary>As SecretNamesAsync, but null when they can't be read, as for a contributor, who can't list secrets.</summary>
    private async Task<List<string>?> SecretNamesOrNullAsync(string ownerAndName, CancellationToken ct, bool dependabot)
    {
        string[] args = dependabot ? ["secret", "list", "-R", ownerAndName, "--app", "dependabot", "--json", "name"] : ["secret", "list", "-R", ownerAndName, "--json", "name"];
        var r = await RunAsync(ct, args).ConfigureAwait(false);
        return r.Succeeded ? GhJson.ParseList<GhSecret>(r.StandardOutput).Select(s => s.Name).ToList() : null;
    }

    /// <summary>
    /// Sets a repository secret, for Actions or with dependabot set for Dependabot, with the value on standard input, so
    /// it is never on the command line or in the activity panel.
    /// </summary>
    public Task SetSecretAsync(string ownerAndName, string name, string value, CancellationToken ct, bool dependabot = false)
        => dependabot
            ? MustInFolderAsync(null, value, ct, "secret", "set", name, "-R", ownerAndName, "--app", "dependabot")
            : MustInFolderAsync(null, value, ct, "secret", "set", name, "-R", ownerAndName);

    /// <summary>Stores the board token where board.yml can read it in every run: for Actions and for Dependabot (issue 67).</summary>
    public async Task SetBoardTokenAsync(string ownerAndName, string token, CancellationToken ct)
    {
        await SetSecretAsync(ownerAndName, BoardFeed.TokenSecret, token, ct).ConfigureAwait(false);
        await SetSecretAsync(ownerAndName, BoardFeed.TokenSecret, token, ct, dependabot: true).ConfigureAwait(false);
    }

    /// <summary>
    /// A board's built-in workflows, by name and whether each is on, through GraphQL, for a user's board or an
    /// organisation's. Null when they can't be read. The API reads them but can't turn one on.
    /// </summary>
    public async Task<List<(string Name, bool Enabled)>?> BoardWorkflowsAsync(BoardReference board, CancellationToken ct)
    {
        const string query = "query($owner: String!, $number: Int!) { repositoryOwner(login: $owner) { "
            + "... on User { projectV2(number: $number) { workflows(first: 50) { nodes { name enabled } } } } "
            + "... on Organization { projectV2(number: $number) { workflows(first: 50) { nodes { name enabled } } } } } }";
        var r = await ApiAsync(ct, "graphql", "-f", "query=" + query, "-f", "owner=" + board.Owner, "-F", "number=" + board.Number,
            "--jq", ".data.repositoryOwner.projectV2.workflows.nodes").ConfigureAwait(false);
        if (!r.Ok || !r.Output.TrimStart().StartsWith('[')) return null;
        return GhJson.ParseList<GhProjectWorkflow>(r.Output).Select(w => (w.Name, w.Enabled)).ToList();
    }

    /// <summary>
    /// What feeds the repository's board: its Auto-add workflow, and PROJECT_TOKEN for Actions. Dependabot's secrets
    /// aren't read: board.yml runs on issues only (issue 100), which Dependabot doesn't open.
    /// </summary>
    public async Task<BoardFeedFacts> BoardFeedAsync(string ownerAndName, BoardReference board, CancellationToken ct)
    {
        var workflows = await BoardWorkflowsAsync(board, ct).ConfigureAwait(false);
        // Auto-add on settles it, so the secrets aren't read.
        if (BoardFeed.AutoAddOn(workflows) == true) return new BoardFeedFacts(true, null);
        var actions = await SecretNamesOrNullAsync(ownerAndName, ct, dependabot: false).ConfigureAwait(false);
        return new BoardFeedFacts(BoardFeed.AutoAddOn(workflows), actions?.Contains(BoardFeed.TokenSecret, StringComparer.OrdinalIgnoreCase));
    }

    // Issues and pull requests by repository

    /// <summary>The open issue with exactly this title, or null.</summary>
    public async Task<GhIssue?> FindOpenIssueAsync(string ownerAndName, string title, CancellationToken ct)
    {
        var r = await MustInFolderAsync(null, ct, "issue", "list", "-R", ownerAndName, "--state", "open", "--search", $"\"{title}\" in:title", "--json", "number,title,url").ConfigureAwait(false);
        return GhJson.ParseList<GhIssue>(r.StandardOutput).FirstOrDefault(i => i.Title.Equals(title, StringComparison.Ordinal));
    }

    /// <summary>Creates an issue with gh, with a --label per label; every label must exist in the repository.</summary>
    public async Task<(int Number, string Url)> CreateIssueAsync(string ownerAndName, string title, string body, IReadOnlyList<string> labels, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-issue-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, body, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            string[] args = ["issue", "create", "-R", ownerAndName, "--title", title, .. labels.SelectMany(l => new[] { "--label", l }), "--body-file", file];
            var r = await MustInFolderAsync(null, ct, args).ConfigureAwait(false);
            var url = IssueUrl().Match(r.StandardOutput + "\n" + r.StandardError);
            return url.Success ? (int.Parse(url.Groups[1].Value), url.Value) : (0, r.StandardOutput.Trim());
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    public async Task<GhPullRequest?> PullRequestForBranchAsync(string ownerAndName, string branch, CancellationToken ct)
    {
        var r = await RunAsync(ct, "pr", "view", branch, "-R", ownerAndName, "--json", "number,title,url,state,headRefName").ConfigureAwait(false);
        if (!r.Succeeded) return null;
        var pr = GhJson.Parse<GhPullRequest>(r.StandardOutput);
        return pr.State.Equals("OPEN", StringComparison.OrdinalIgnoreCase) ? pr : null;
    }

    public async Task<(int Number, string Url)> CreatePullRequestAsync(string ownerAndName, string baseBranch, string headBranch, string title, string body, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"designated-driver-pr-{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(file, body, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
            var r = await MustInFolderAsync(null, ct, "pr", "create", "-R", ownerAndName, "--base", baseBranch, "--head", headBranch, "--title", title, "--body-file", file).ConfigureAwait(false);
            var url = PullRequestUrl().Match(r.StandardOutput + "\n" + r.StandardError);
            return url.Success ? (int.Parse(url.Groups[1].Value), url.Value) : (0, r.StandardOutput.Trim());
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    [GeneratedRegex(@"https://github\.com/[^/\s]+/[^/\s]+/issues/(\d+)")]
    private static partial Regex IssueUrl();
}

/// <summary>gh secret list --json name</summary>
public sealed class GhSecret
{
    public string Name { get; set; } = "";
}

/// <summary>One of a project's built-in workflows, from GraphQL's ProjectV2.workflows.</summary>
public sealed class GhProjectWorkflow
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
}
