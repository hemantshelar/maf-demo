namespace EntraSpGovernance.Core.Models;

/// <summary>
/// App registration (application object) with client secret credential findings.
/// </summary>
public sealed class ApplicationRegistrationCredentialAuditDto
{
    public string ApplicationId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ServicePrincipalId { get; set; }
    public List<CredentialSummaryDto> ExpiringSecrets { get; set; } = [];
    public List<CredentialSummaryDto> ExpiredSecrets { get; set; } = [];
    public int? DaysUntilExpiry { get; set; }
}
