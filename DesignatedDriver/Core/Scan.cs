using DesignatedDriver.Models;
using DesignatedDriver.Resources;

namespace DesignatedDriver.Core;

/// <summary>The set-up steps from section 4.1 of the design, so a scan finding can say which step it belongs to.</summary>
public enum SetupStep { None, CreateRepository, Settings, Labels, Board, BoardToken, Files, Hooks, Security, PushProtection, Ruleset, Manifest, Register }

/// <summary>How a finding bears on converting the repository. Blockers stop it; the rest describe it.</summary>
public enum ScanSeverity { Blocker, Warning, Change, NotAvailable, Ok }

public enum ScanCode
{
    // Blockers
    NotGitHubOrigin, RepositoryNotFound, RepositoryMoved, Archived, NotAdmin,
    // Warnings
    Fork, Organisation, DirtyTree, MergeInProgress, DefaultBranchNotMain, ExistingFilesKept, ExistingBoardOtherColumns,
    HooksPathElsewhere, RulesAlreadyApply, NoLanguage, LabelsBothPresent, FormAppliesRenamedLabel, ReleasesElsewhere, CompetingWorkflows, NearbyClone,
    OrganisationSecurity, BoardNotFed,
    // Changes
    InitGit, CreateRepository, MergeSettings, Features, CreateLabels, RecolourLabels, RenameLabels, CreateBoard, WriteFiles, PointHooks,
    DependabotAlerts, DependabotUpdates, SecretScanning, CreateRuleset, UpdateConvention, AppendWorkflowSection, AddBoardColumns,
    // Not available on this plan
    RulesetsUnavailable, CodeOwnersUnavailable, PushProtectionUnavailable, CodeScanningUnavailable,
    // Already in place, or information
    AlreadySetUp, Visibility, BoardUsable, LanguageDetected, EmptyRepository, HasHistory, MergeSettingsOk, LabelsOk,
    HooksOk, OtherWorkflows, OtherLabels, OwnIssueFormsKept, RulesCover, BoardFed, SecretsAllowed,
}

public enum ScanVerdict { NotConvertible, Convertible, AlreadySetUp, KeepsOwnConventions }

/// <summary>
/// How Scan's "as it is" button takes a scanned repository on: add its clone to the list, clone it first, or mark the
/// entry already in the list. None when there is nothing to take on.
/// </summary>
public enum AsItIsRoute { None, Add, Clone, Mark }

public sealed record ScanFinding(ScanSeverity Severity, ScanCode Code, SetupStep Step, string Text, string Detail = "");

/// <summary>A board linked to the repository, with its Status columns.</summary>
public sealed record ScanBoard(int Number, string Title, string Url, IReadOnlyList<string> StatusOptions);

/// <summary>
/// Everything the scan learnt about a repository, from the clone (when there is one) and from GitHub (when the
/// repository is known). ScanRules judges it; ScanService fills it; the self-test builds it by hand.
/// </summary>
public sealed class ScanFacts
{
    // Where
    /// <summary>The clone's folder, or empty when the scan is by owner and name alone.</summary>
    public string Folder { get; set; } = "";
    public string OwnerAndName { get; set; } = "";
    public bool HasClone => Folder.Length > 0;

    // From the clone
    public bool IsGitRepository { get; set; }
    public string OriginUrl { get; set; } = "";
    public bool HasCommits { get; set; }
    public bool WorkingTreeClean { get; set; } = true;
    public int ChangedFiles { get; set; }
    public bool MergeInProgress { get; set; }
    public string HooksPath { get; set; } = "";
    public string CurrentBranch { get; set; } = "";

    /// <summary>Repository paths with forward slashes: tracked and untracked files from the clone, or a listing from GitHub.</summary>
    public List<string> Files { get; set; } = [];
    /// <summary>
    /// The start of the files that can say a repository is a WordPress plugin or theme, by path (issue 235), and of the
    /// root global.json (issue 242); read from a folder on this machine only, so empty for a repository read from GitHub alone.
    /// </summary>
    public Dictionary<string, string> FileHeads { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // From GitHub
    /// <summary>True when the scan asked GitHub about the repository, whether or not it was found.</summary>
    public bool RemoteLookedUp { get; set; }
    public GhRepositoryDetails? Details { get; set; }
    public GhRepository? View { get; set; }
    public List<GhLabel> Labels { get; set; } = [];
    public List<ScanBoard> LinkedBoards { get; set; } = [];
    /// <summary>What feeds the usable linked board, if any; Unknown when there is none or it couldn't be read.</summary>
    public BoardFeedKind BoardFeed { get; set; } = BoardFeedKind.Unknown;
    public ApiStatus? BranchRulesStatus { get; set; }
    public List<GhBranchRule> BranchRules { get; set; } = [];
    /// <summary>The checks classic branch protection requires, read only when no ruleset names one.</summary>
    public List<string> ClassicRequiredChecks { get; set; } = [];
    public bool? VulnerabilityAlerts { get; set; }
    /// <summary>Dependabot security updates, from the automated-security-fixes endpoint; null when not read, in which case the details decide.</summary>
    public bool? SecurityUpdates { get; set; }
    public List<GhWorkflow> Workflows { get; set; } = [];
    /// <summary>The repository's most recent releases, newest first.</summary>
    public List<GhRelease> Releases { get; set; } = [];
    /// <summary>Each workflow's triggers, by path, read from the clone or from GitHub.</summary>
    public Dictionary<string, WorkflowTriggers> WorkflowTriggers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Each workflow's text, by path, for the jobs and commands the profile reads.</summary>
    public Dictionary<string, string> WorkflowTexts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The labels each of the clone's issue forms applies, by path; empty when there is no clone.</summary>
    public Dictionary<string, List<string>> IssueFormLabels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Manifest? Manifest { get; set; }
    /// <summary>True when the manifest was found only under its name before the rename, .github/repo-starter.json.</summary>
    public bool ManifestAtOldPath { get; set; }
    public string PlanName { get; set; } = "";
    /// <summary>Whether the clone's CONTRIBUTING.md has the convention's section on how a change gets in; null when there is no file or it wasn't read.</summary>
    public bool? ContributingHasWorkflowSection { get; set; }

    // From the tool's settings
    /// <summary>The repository's entry in the list says it keeps its own conventions, so it isn't offered for conversion.</summary>
    public bool KeepsOwnConventions { get; set; }
    /// <summary>
    /// A clone of the repository found beside the known clones (NearbyClones), when it was scanned by name and isn't in
    /// the list; empty when none was found or the scan had a clone.
    /// </summary>
    public string NearbyClone { get; set; } = "";

    // Derived
    public bool OriginIsGitHub => IsGitHubUrl(OriginUrl);
    /// <summary>The full name GitHub answered with when it differs from the one asked for: the repository was renamed or transferred.</summary>
    public string MovedTo => Details is not null && OwnerAndName.Length > 0 && !Details.IsNamed(OwnerAndName) ? Details.FullName : "";
    public bool RemoteFound => Details is not null && MovedTo.Length == 0;
    public bool IsPublic => Details?.IsPublic ?? false;
    /// <summary>True when an organisation owns the repository, from either read of it.</summary>
    public bool IsOrganisationOwned => (Details?.OwnerIsOrganization ?? false) || (View?.IsInOrganization ?? false);
    /// <summary>
    /// A private repository an organisation owns: push protection and code scanning there depend on the organisation's
    /// GitHub Advanced Security licence, which the tool doesn't read, rather than on a personal plan.
    /// </summary>
    public bool IsOrganisationPrivate => IsOrganisationOwned && !IsPublic;
    public string DefaultBranch => string.IsNullOrEmpty(Details?.DefaultBranch) ? RepositorySettings.DefaultDefaultBranch : Details!.DefaultBranch;
    public bool IsEmptyRepository => HasClone && IsGitRepository ? !HasCommits : View?.IsEmpty ?? false;
    public Capabilities? Capabilities => Details is null ? null : Capabilities.From(PlanName, IsPublic, BranchRulesStatus);
    public bool HasFile(ConventionFile file) => Files.Any(file.Matches);

    public static bool IsGitHubUrl(string url)
    {
        var u = url.Trim();
        if (u.Length == 0) return false;
        // git@github-paulfilkin:owner/name.git names an alias from ~/.ssh/config that stands for github.com.
        var sshHost = RemoteUrl.SshHostOf(u);
        if (sshHost.Length > 0) return SshConfig.IsGitHubHost(sshHost);
        return Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class ScanReport
{
    public ScanReport(ScanVerdict verdict, IReadOnlyList<ScanFinding> findings)
    {
        Verdict = verdict;
        Findings = findings;
    }

    public ScanVerdict Verdict { get; }
    public IReadOnlyList<ScanFinding> Findings { get; }

    public int Count(ScanSeverity severity) => Findings.Count(f => f.Severity == severity);
    public bool Has(ScanCode code) => Findings.Any(f => f.Code == code);
    public IEnumerable<ScanFinding> Of(ScanSeverity severity) => Findings.Where(f => f.Severity == severity);

    /// <summary>One line for the Repositories screen: the verdict and the counts that matter.</summary>
    public string Summary => Verdict switch
    {
        ScanVerdict.NotConvertible => string.Format(Strings.Scan_Summary_NotConvertible, Count(ScanSeverity.Blocker)),
        ScanVerdict.AlreadySetUp => Strings.Scan_Summary_AlreadySetUp,
        ScanVerdict.KeepsOwnConventions => Strings.Scan_Summary_KeepsOwn,
        _ => string.Format(Strings.Scan_Summary_Convertible, Count(ScanSeverity.Change), Count(ScanSeverity.Warning)),
    };
}

/// <summary>
/// Judges a repository against the convention: what stops a conversion, what the set-up would change, what it
/// would keep, what this plan does not allow, and what is already in place. Pure, so the self-test can feed it
/// facts by hand.
/// </summary>
public static class ScanRules
{
    /// <summary>
    /// True when a repository scanned by name can be cloned and worked on as it is: it was found on GitHub under
    /// that name, there is no clone here, it isn't in the list already, and no clone of it was found beside the known ones.
    /// </summary>
    public static bool CanCloneAsIs(ScanFacts f, bool known) => !f.HasClone && f.RemoteFound && f.OwnerAndName.Length > 0 && !known && f.NearbyClone.Length == 0;

    /// <summary>
    /// How the scanned repository can be taken on as it is: a clone with a GitHub origin that isn't in the list is
    /// added, a repository found by name with no clone is cloned, and a convertible repository already in the list has
    /// its entry marked. Only a convertible repository is marked as keeping its own conventions (KeepsOwnAsItIs); the
    /// other verdicts add or clone it plainly.
    /// </summary>
    public static AsItIsRoute AsItIs(ScanFacts f, ScanVerdict verdict, bool known)
    {
        if (f.HasClone && f.IsGitRepository && f.OriginIsGitHub && !known) return AsItIsRoute.Add;
        if (CanCloneAsIs(f, known)) return AsItIsRoute.Clone;
        if (known && verdict == ScanVerdict.Convertible) return AsItIsRoute.Mark;
        return AsItIsRoute.None;
    }

    /// <summary>True when taking a repository on as it is also marks it as keeping its own conventions: the alternative to converting it.</summary>
    public static bool KeepsOwnAsItIs(ScanVerdict verdict) => verdict == ScanVerdict.Convertible;

    /// <summary>
    /// Why a convertible repository already runs its own way (issue 75): an organisation owns it, or the rules on its
    /// default branch already cover the convention's ruleset. Both false for any other verdict.
    /// </summary>
    public static (bool Organisation, bool OwnRules) KeepReasons(ScanReport report)
        => report.Verdict == ScanVerdict.Convertible ? (report.Has(ScanCode.Organisation), report.Has(ScanCode.RulesCover)) : (false, false);

    /// <summary>True when Scan recommends Keep it as it is over the convention, for one of KeepReasons.</summary>
    public static bool RecommendsKeep(ScanReport report) => KeepReasons(report) is (true, _) or (_, true);

    public static ScanReport Assess(ScanFacts f)
    {
        var findings = new List<ScanFinding>();
        void Add(ScanSeverity severity, ScanCode code, SetupStep step, string text, string detail = "") => findings.Add(new ScanFinding(severity, code, step, text, detail));

        // The clone
        if (f.HasClone)
        {
            if (!f.IsGitRepository)
            {
                Add(ScanSeverity.Change, ScanCode.InitGit, SetupStep.CreateRepository, Strings.Scan_InitGit);
            }
            else
            {
                if (f.OriginUrl.Length == 0)
                    Add(ScanSeverity.Change, ScanCode.CreateRepository, SetupStep.CreateRepository, Strings.Scan_CreateRepository);
                else if (!f.OriginIsGitHub)
                    Add(ScanSeverity.Blocker, ScanCode.NotGitHubOrigin, SetupStep.None, string.Format(Strings.Scan_NotGitHubOrigin, f.OriginUrl));

                if (f.MergeInProgress) Add(ScanSeverity.Warning, ScanCode.MergeInProgress, SetupStep.Files, Strings.Scan_MergeInProgress);
                else if (!f.WorkingTreeClean) Add(ScanSeverity.Warning, ScanCode.DirtyTree, SetupStep.Files, string.Format(Strings.Scan_DirtyTree, f.ChangedFiles));

                if (f.HooksPath.Length == 0)
                    Add(ScanSeverity.Change, ScanCode.PointHooks, SetupStep.Hooks, Strings.Scan_PointHooks);
                else if (IsConventionHooksPath(f.HooksPath))
                    Add(ScanSeverity.Ok, ScanCode.HooksOk, SetupStep.Hooks, Strings.Scan_HooksOk);
                else
                    Add(ScanSeverity.Warning, ScanCode.HooksPathElsewhere, SetupStep.Hooks, string.Format(Strings.Scan_HooksPathElsewhere, f.HooksPath));
            }
        }
        else if (f.NearbyClone.Length > 0)
        {
            // Scanned by name, with a clone of it beside the known ones: that folder is the one to scan.
            Add(ScanSeverity.Warning, ScanCode.NearbyClone, SetupStep.None, string.Format(Strings.Scan_NearbyClone, f.NearbyClone));
        }

        // GitHub
        if (f.RemoteLookedUp)
        {
            if (f.Details is null)
            {
                Add(ScanSeverity.Blocker, ScanCode.RepositoryNotFound, SetupStep.None, string.Format(Strings.Scan_RepositoryNotFound, f.OwnerAndName));
            }
            else if (f.MovedTo.Length > 0)
            {
                Add(ScanSeverity.Blocker, ScanCode.RepositoryMoved, SetupStep.None, string.Format(Strings.Scan_RepositoryMoved, f.OwnerAndName, f.MovedTo));
            }
            else
            {
                AssessRemote(f, f.Details, Add);
            }
        }

        // Files and language, from whichever listing there is
        if (f.Files.Count > 0 || (f.HasClone && f.IsGitRepository) || f.RemoteFound)
            AssessFiles(f, Add);

        // The manifest
        if (f.Manifest is { } m)
        {
            if (m.ConventionVersion < Manifest.CurrentConventionVersion)
                Add(ScanSeverity.Change, ScanCode.UpdateConvention, SetupStep.Manifest, string.Format(Strings.Scan_UpdateConvention, m.ConventionVersion, Manifest.CurrentConventionVersion));
            else
                Add(ScanSeverity.Ok, ScanCode.AlreadySetUp, SetupStep.Manifest, string.Format(Strings.Scan_AlreadySetUp, m.ConventionVersion, m.SetUp));
            // Files the secrets check allows on purpose: worth knowing, not a finding (issue 94).
            if (m.Answers?.AllowedSecretFiles is { Count: > 0 } allowed)
                Add(ScanSeverity.Ok, ScanCode.SecretsAllowed, SetupStep.Files, string.Format(Strings.Scan_SecretsAllowed, string.Join(", ", allowed)));
        }

        var ordered = findings.OrderBy(x => x.Severity).ToList();
        // A repository that keeps its own conventions is never offered for conversion; the findings stay, for information.
        // Adding columns to a board in use is offered, not needed, so it doesn't stop a repository being already set up.
        var verdict = f.KeepsOwnConventions ? ScanVerdict.KeepsOwnConventions
            : ordered.Any(x => x.Severity == ScanSeverity.Blocker) ? ScanVerdict.NotConvertible
            : f.Manifest is { } current && current.ConventionVersion >= Manifest.CurrentConventionVersion && ordered.All(x => x.Severity != ScanSeverity.Change || x.Code == ScanCode.AddBoardColumns) ? ScanVerdict.AlreadySetUp
            : ScanVerdict.Convertible;
        return new ScanReport(verdict, ordered);
    }

    public static bool IsConventionHooksPath(string hooksPath)
    {
        var p = hooksPath.Replace('\\', '/').Trim().TrimEnd('/');
        return p.Equals(ConventionFiles.HooksFolder, StringComparison.OrdinalIgnoreCase) || p.EndsWith("/" + ConventionFiles.HooksFolder, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssessRemote(ScanFacts f, GhRepositoryDetails d, Action<ScanSeverity, ScanCode, SetupStep, string, string> add)
    {
        void Add(ScanSeverity s, ScanCode c, SetupStep st, string text, string detail = "") => add(s, c, st, text, detail);

        // Who and what
        if (d.Archived) Add(ScanSeverity.Blocker, ScanCode.Archived, SetupStep.None, Strings.Scan_Archived);
        bool admin = d.ViewerIsAdmin || (f.View?.IsAdmin ?? false);
        if (!admin) Add(ScanSeverity.Blocker, ScanCode.NotAdmin, SetupStep.None, string.Format(Strings.Scan_NotAdmin, f.OwnerAndName, f.View?.ViewerPermission ?? ""));
        if (d.Fork) Add(ScanSeverity.Warning, ScanCode.Fork, SetupStep.None, Strings.Scan_Fork);
        // The board clause only matters when set-up would create one: a usable board already linked is used as it is.
        if (f.IsOrganisationOwned)
        {
            bool boardLinked = f.LinkedBoards.Any(b => ConventionBoard.HasRequiredColumns(b.StatusOptions));
            Add(ScanSeverity.Warning, ScanCode.Organisation, boardLinked ? SetupStep.None : SetupStep.Board,
                string.Format(boardLinked ? Strings.Scan_OrganisationBoardLinked : Strings.Scan_Organisation, d.Owner?.Login ?? ""));
        }
        if (!f.DefaultBranch.Equals(RepositorySettings.DefaultDefaultBranch, StringComparison.Ordinal))
            Add(ScanSeverity.Warning, ScanCode.DefaultBranchNotMain, SetupStep.Files, string.Format(Strings.Scan_DefaultBranchNotMain, f.DefaultBranch));

        var caps = f.Capabilities!;
        Add(ScanSeverity.Ok, ScanCode.Visibility, SetupStep.None, f.IsPublic ? Strings.Scan_VisibilityPublic : string.Format(Strings.Scan_VisibilityPrivate, caps.PlanLabel));

        // Merge settings and features (section 3.4)
        var merge = new List<string>();
        if (d.AllowMergeCommit) merge.Add(Strings.Scan_Merge_CommitsOff);
        if (d.AllowRebaseMerge) merge.Add(Strings.Scan_Merge_RebaseOff);
        if (!d.AllowSquashMerge) merge.Add(Strings.Scan_Merge_SquashOn);
        if (!d.SquashMergeCommitTitle.Equals("PR_TITLE", StringComparison.OrdinalIgnoreCase)) merge.Add(Strings.Scan_Merge_SquashTitle);
        if (!d.DeleteBranchOnMerge) merge.Add(Strings.Scan_Merge_DeleteBranch);
        if (!d.AllowUpdateBranch) merge.Add(Strings.Scan_Merge_UpdateBranch);
        if (merge.Count > 0) Add(ScanSeverity.Change, ScanCode.MergeSettings, SetupStep.Settings, string.Format(Strings.Scan_MergeSettings, merge.Count), string.Join("\n", merge));
        else Add(ScanSeverity.Ok, ScanCode.MergeSettingsOk, SetupStep.Settings, Strings.Scan_MergeSettingsOk);

        var features = new List<string>();
        if (!d.HasIssues) features.Add(Strings.Scan_Feature_IssuesOn);
        if (!d.HasProjects) features.Add(Strings.Scan_Feature_ProjectsOn);
        if (d.HasWiki) features.Add(Strings.Scan_Feature_WikiOff);
        if (features.Count > 0) Add(ScanSeverity.Change, ScanCode.Features, SetupStep.Settings, string.Format(Strings.Scan_Features, features.Count), string.Join("\n", features));

        // Labels (section 3.2). GitHub's enhancement and documentation are renamed to feature and docs, not duplicated.
        var plan = ConventionLabels.Plan(f.Labels);
        var missing = plan.Where(p => p.Change == LabelChange.Create).Select(p => p.Label.Name).ToList();
        var differ = plan.Where(p => p.Change == LabelChange.Recolour).Select(p => p.Label.Name).ToList();
        var renames = plan.Where(p => p.Change == LabelChange.Rename).ToList();
        if (missing.Count > 0) Add(ScanSeverity.Change, ScanCode.CreateLabels, SetupStep.Labels, string.Format(Strings.Scan_CreateLabels, missing.Count), string.Join(", ", missing));
        if (differ.Count > 0) Add(ScanSeverity.Change, ScanCode.RecolourLabels, SetupStep.Labels, string.Format(Strings.Scan_RecolourLabels, differ.Count), string.Join(", ", differ));
        if (renames.Count > 0) Add(ScanSeverity.Change, ScanCode.RenameLabels, SetupStep.Labels, string.Format(Strings.Scan_RenameLabels, renames.Count), string.Join(", ", renames.Select(r => string.Format(Strings.Scan_LabelRename, r.From, r.Label.Name))));
        if (plan.Count == 0) Add(ScanSeverity.Ok, ScanCode.LabelsOk, SetupStep.Labels, string.Format(Strings.Scan_LabelsOk, ConventionLabels.All.Count));
        foreach (var (from, to) in ConventionLabels.BothPresent(f.Labels))
            Add(ScanSeverity.Warning, ScanCode.LabelsBothPresent, SetupStep.Labels, string.Format(Strings.Scan_LabelsBothPresent, from, to));
        foreach (var rename in renames)
            foreach (var (form, applied) in f.IssueFormLabels)
                if (applied.Contains(rename.From, StringComparer.OrdinalIgnoreCase))
                    Add(ScanSeverity.Warning, ScanCode.FormAppliesRenamedLabel, SetupStep.Labels, string.Format(Strings.Scan_FormAppliesRenamedLabel, form, rename.From, rename.Label.Name));
        int others = f.Labels.Count(l => !ConventionLabels.All.Any(w => w.Name.Equals(l.Name, StringComparison.OrdinalIgnoreCase)) && !renames.Any(r => r.From.Equals(l.Name, StringComparison.OrdinalIgnoreCase)));
        if (others > 0) Add(ScanSeverity.Ok, ScanCode.OtherLabels, SetupStep.Labels, string.Format(Strings.Scan_OtherLabels, others));

        // The board (section 3.3)
        var usable = f.LinkedBoards.FirstOrDefault(b => ConventionBoard.HasRequiredColumns(b.StatusOptions));
        if (usable is not null)
        {
            // The board's own columns, as it spells them, and which of them the workflow screens use.
            var columns = BoardColumns.Match(usable.StatusOptions);
            Add(ScanSeverity.Ok, ScanCode.BoardUsable, SetupStep.Board,
                string.Format(Strings.Scan_BoardUsable, usable.Number, usable.Title, TextList.And(usable.StatusOptions), columns.Ready, columns.InProgress));
            // Backlog or In review is missing (issue 154): offered, and left alone unless it is ticked, since the board is in use.
            if (ConventionBoard.ColumnsToAdd(usable.StatusOptions) is { Count: > 0 } toAdd)
                Add(ScanSeverity.Change, ScanCode.AddBoardColumns, SetupStep.Board, string.Format(Strings.Board_AddColumns, TextList.And(toAdd), usable.Number));
            // What puts new issues and pull requests on it (issue 67); the Workflows page is where Auto-add is turned on.
            if (BoardFeed.IsFed(f.BoardFeed))
                Add(ScanSeverity.Ok, ScanCode.BoardFed, SetupStep.BoardToken, BoardFeed.Text(f.BoardFeed));
            else if (f.BoardFeed is not BoardFeedKind.Unknown)
                Add(ScanSeverity.Warning, ScanCode.BoardNotFed, SetupStep.BoardToken, BoardFeed.Text(f.BoardFeed), usable.Url.TrimEnd('/') + "/workflows");
        }
        else
        {
            foreach (var b in f.LinkedBoards)
                Add(ScanSeverity.Warning, ScanCode.ExistingBoardOtherColumns, SetupStep.Board, string.Format(Strings.Scan_ExistingBoardOtherColumns, b.Number, b.Title), string.Join(", ", b.StatusOptions));
            Add(ScanSeverity.Change, ScanCode.CreateBoard, SetupStep.Board, Strings.Scan_CreateBoard);
        }

        // Dependabot and secret scanning (section 3.4)
        if (f.VulnerabilityAlerts != true) Add(ScanSeverity.Change, ScanCode.DependabotAlerts, SetupStep.Security, Strings.Scan_DependabotAlerts);
        if (!(f.SecurityUpdates ?? d.DependabotSecurityUpdatesOn)) Add(ScanSeverity.Change, ScanCode.DependabotUpdates, SetupStep.Security, Strings.Scan_DependabotUpdates);
        if (caps.PushProtection)
        {
            if (!d.SecretScanningOn || !d.PushProtectionOn) Add(ScanSeverity.Change, ScanCode.SecretScanning, SetupStep.Security, Strings.Scan_SecretScanning);
        }
        else if (f.IsOrganisationPrivate)
        {
            // Not a personal plan's limit: the organisation's licence decides, and set-up leaves both alone.
            Add(ScanSeverity.Warning, ScanCode.OrganisationSecurity, SetupStep.Security, Strings.Scan_OrganisationSecurity);
        }
        else
        {
            Add(ScanSeverity.NotAvailable, ScanCode.PushProtectionUnavailable, SetupStep.Security, Strings.Scan_PushProtectionUnavailable);
        }

        // Rules (sections 3.4 and 7)
        if (caps.Rulesets)
        {
            // Rules already in force that do what the convention's ruleset would leave set-up nothing to add; otherwise
            // the ruleset it adds requires the check those rules name, which is the one the repository's workflows report.
            var ruleTypes = string.Join(", ", f.BranchRules.Select(r => r.Type).Distinct());
            if (RuleCoverage.Covers(f.BranchRules))
            {
                Add(ScanSeverity.Ok, ScanCode.RulesCover, SetupStep.Ruleset, string.Format(Strings.Scan_RulesCover, f.DefaultBranch, RuleCoverage.RequiredCheck(f.BranchRules)), ruleTypes);
            }
            else
            {
                if (f.BranchRules.Count > 0)
                    Add(ScanSeverity.Warning, ScanCode.RulesAlreadyApply, SetupStep.Ruleset, string.Format(Strings.Scan_RulesAlreadyApply, f.BranchRules.Count, f.DefaultBranch), ruleTypes);
                Add(ScanSeverity.Change, ScanCode.CreateRuleset, SetupStep.Ruleset,
                    string.Format(Strings.Scan_CreateRuleset, f.DefaultBranch, RuleCoverage.CheckFor(f.BranchRules, RepositorySettings.DefaultRequiredCheck)));
            }
        }
        else
        {
            Add(ScanSeverity.NotAvailable, ScanCode.RulesetsUnavailable, SetupStep.Ruleset, Strings.Scan_RulesetsUnavailable);
        }
        if (!caps.CodeOwners) Add(ScanSeverity.NotAvailable, ScanCode.CodeOwnersUnavailable, SetupStep.Files, Strings.Scan_CodeOwnersUnavailable);
        if (!caps.CodeScanning && !f.IsOrganisationPrivate) Add(ScanSeverity.NotAvailable, ScanCode.CodeScanningUnavailable, SetupStep.Files, Strings.Scan_CodeScanningUnavailable);

        // A repository that already publishes releases another way keeps the release workflow off (the wizard unticks it).
        var releaseReasons = ReleaseEvidence.Reasons(f);
        if (releaseReasons.Count > 0) Add(ScanSeverity.Warning, ScanCode.ReleasesElsewhere, SetupStep.Files, Strings.Scan_ReleasesElsewhere, string.Join("\n", releaseReasons));

        // Workflows that aren't the convention's. Those that build pull requests or the default branch would run beside
        // ci.yml, so each change would be built twice; the wizard offers to remove them in the set-up pull request.
        var competing = CompetingWorkflows.In(f);
        if (competing.Count > 0) Add(ScanSeverity.Warning, ScanCode.CompetingWorkflows, SetupStep.Files, string.Format(Strings.Scan_CompetingWorkflows, competing.Count, f.DefaultBranch), string.Join("\n", competing));
        var otherWorkflows = f.Workflows.Where(w => !ConventionFiles.All.Any(c => c.Matches(w.Path)) && !competing.Contains(w.Path, StringComparer.OrdinalIgnoreCase)).Select(w => w.Name).ToList();
        if (otherWorkflows.Count > 0) Add(ScanSeverity.Ok, ScanCode.OtherWorkflows, SetupStep.Files, string.Format(Strings.Scan_OtherWorkflows, otherWorkflows.Count), string.Join(", ", otherWorkflows));
    }

    private static void AssessFiles(ScanFacts f, Action<ScanSeverity, ScanCode, SetupStep, string, string> add)
    {
        void Add(ScanSeverity s, ScanCode c, SetupStep st, string text, string detail = "") => add(s, c, st, text, detail);

        var toWrite = new List<string>();
        var kept = new List<string>();
        var ownForms = IssueForms.OwnForms(f.Files);
        foreach (var file in ConventionFiles.All)
        {
            if (file.PublicOnly && !f.IsPublic) continue;
            if (file.Optional) continue;
            if (ownForms.Count > 0 && IssueForms.IsConventionForm(file.Path)) continue;
            bool present = f.HasFile(file);
            if (!present) toWrite.Add(file.Path);
            else if (!file.OnlyWhenMissing && !file.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) kept.Add(file.Path);
        }
        if (toWrite.Count > 0) Add(ScanSeverity.Change, ScanCode.WriteFiles, SetupStep.Files, string.Format(Strings.Scan_WriteFiles, toWrite.Count), string.Join("\n", toWrite));
        if (kept.Count > 0) Add(ScanSeverity.Warning, ScanCode.ExistingFilesKept, SetupStep.Files, string.Format(Strings.Scan_ExistingFilesKept, kept.Count), string.Join("\n", kept));
        if (f.ContributingHasWorkflowSection == false) Add(ScanSeverity.Change, ScanCode.AppendWorkflowSection, SetupStep.Files, Strings.Scan_AppendWorkflowSection);
        if (ownForms.Count > 0) Add(ScanSeverity.Ok, ScanCode.OwnIssueFormsKept, SetupStep.Files, string.Format(Strings.Scan_OwnIssueFormsKept, ownForms.Count), string.Join("\n", ownForms));

        if (f.IsEmptyRepository) Add(ScanSeverity.Ok, ScanCode.EmptyRepository, SetupStep.Files, string.Format(Strings.Scan_EmptyRepository, f.DefaultBranch));
        else if ((f.HasClone && f.IsGitRepository) || f.RemoteFound) Add(ScanSeverity.Ok, ScanCode.HasHistory, SetupStep.Files, Strings.Scan_HasHistory);

        var language = ProjectLanguage.Detect(f.Files, f.FileHeads);
        if (language is not null) Add(ScanSeverity.Ok, ScanCode.LanguageDetected, SetupStep.Files, string.Format(Strings.Scan_LanguageDetected, ProjectLanguage.DisplayName(language.Language), language.Evidence));
        else Add(ScanSeverity.Warning, ScanCode.NoLanguage, SetupStep.Files, Strings.Scan_NoLanguage);
    }
}
