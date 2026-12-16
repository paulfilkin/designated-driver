using System.IO;
using System.Text.Json;

namespace DesignatedDriver.Core;

/// <summary>A user-owned or organisation project board, by owner login and number.</summary>
public sealed record BoardReference(string Owner, int Number);

/// <summary>The options chosen in the New repository wizard, as recorded in the manifest.</summary>
public sealed class ManifestOptions
{
    public bool ReleaseWorkflow { get; set; }
    public bool CodeQl { get; set; }
    public bool Discussions { get; set; }
    public bool ReviewRequired { get; set; }
    /// <summary>PHP / WordPress: CI builds the shipped copy and runs Plugin Check on it (issue 235).</summary>
    public bool PluginCheck { get; set; }
    /// <summary>PHP / WordPress: Plugin Check adds the plugin directory's rules, with the header and readme check (issue 235).</summary>
    public bool WordPressOrg { get; set; }
}

/// <summary>The answers the convention files are rendered from, so the Check screen can render them again and compare.</summary>
public sealed class ManifestAnswers
{
    public string Description { get; set; } = "";
    public string ProjectFile { get; set; } = "";
    public string TestProject { get; set; } = "";
    public string BuildCommand { get; set; } = "";
    public string TestCommand { get; set; } = "";
    /// <summary>PHP / WordPress: the plugin or theme folder (issue 235); empty for other languages and in a manifest written before.</summary>
    public string PluginFolder { get; set; } = "";
    public List<string> Checklist { get; set; } = [];
    public int BehindLimit { get; set; } = 10;
    public List<string> Topics { get; set; } = [];
    /// <summary>Exact paths CI's committed-secrets check allows (issue 94); empty for none, and for a manifest written before.</summary>
    public List<string> AllowedSecretFiles { get; set; } = [];
    /// <summary>
    /// Patterns for changes that don't need a build (issue 221). Null in a manifest written before, which means the
    /// convention's list; empty turns skipping off.
    /// </summary>
    public List<string>? NoBuildPaths { get; set; }
}

/// <summary>
/// .github/designated-driver.json: what a repository was set up to. Written by the set-up (phase 2) and read by the
/// Check screen and the workflow screens, so a second machine needs no settings beyond the folder. Phase 1 only
/// reads it. A repository set up before the app was renamed has .github/repo-starter.json instead; that is read
/// when the new file is absent, and Check offers to rename it.
/// </summary>
public sealed class Manifest
{
    public const string RelativePath = @".github\designated-driver.json";
    /// <summary>The manifest's name before the app was renamed from Repo Starter.</summary>
    public const string OldRelativePath = @".github\repo-starter.json";
    public const int CurrentConventionVersion = 1;

    public int ConventionVersion { get; set; }
    /// <summary>The date of the set-up, as yyyy-MM-dd.</summary>
    public string SetUp { get; set; } = "";
    public string Language { get; set; } = "";
    public ManifestOptions Options { get; set; } = new();
    public BoardReference? Board { get; set; }
    public string SelfTestCommand { get; set; } = "";
    public string RequiredCheck { get; set; } = "";
    /// <summary>Steps that could not run on this plan, by step name.</summary>
    public List<string> NotAvailable { get; set; } = [];
    /// <summary>The set-up answers, from phase 3 on. A manifest without them cannot have its tailored files compared.</summary>
    public ManifestAnswers? Answers { get; set; }

    public bool HasAnswers => Answers is not null;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static string PathIn(string repositoryFolder) => Path.Combine(repositoryFolder, RelativePath);

    public static string OldPathIn(string repositoryFolder) => Path.Combine(repositoryFolder, OldRelativePath);

    /// <summary>True when a clone has the manifest only under its old name, so it still needs renaming.</summary>
    public static bool OnlyAtOldPath(string repositoryFolder)
        => !File.Exists(PathIn(repositoryFolder)) && File.Exists(OldPathIn(repositoryFolder));

    /// <summary>The manifest in a clone, under its name or its old name, or null when there is none or it cannot be read.</summary>
    public static Manifest? Load(string repositoryFolder)
    {
        try
        {
            var path = OnlyAtOldPath(repositoryFolder) ? OldPathIn(repositoryFolder) : PathIn(repositoryFolder);
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static Manifest? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Manifest>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
