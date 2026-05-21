namespace EntraSpGovernance.Core.Models;

public sealed class ManifestTagMatchDto
{
    public string ApplicationId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string ApplicationDisplayName { get; set; } = string.Empty;
    public IReadOnlyList<string> Tags { get; set; } = [];
    public string? ServicePrincipalId { get; set; }
    public string? ServicePrincipalDisplayName { get; set; }
    public string? MatchedAttributeKey { get; set; }
    public string? MatchedAttributeValue { get; set; }
}
