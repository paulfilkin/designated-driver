namespace DesignatedDriver.Models;

/// <summary>GET /repos/{o}/{r}/dependabot/alerts?state=open: only what Status shows.</summary>
public sealed class GhDependabotAlert
{
    public int Number { get; set; }
    public string State { get; set; } = "";
    public GhSecurityAdvisory? SecurityAdvisory { get; set; }
}

public sealed class GhSecurityAdvisory
{
    public string Severity { get; set; } = "";
    public string Summary { get; set; } = "";
}
