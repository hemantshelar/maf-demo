namespace EntraSpGovernance.Core.Models;

public sealed class ServicePrincipalAuditDto
{
    public string ServicePrincipalId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<CredentialSummaryDto> ExpiredSecrets { get; set; } = [];
    public List<CredentialSummaryDto> ExpiringSecrets { get; set; } = [];
    public List<CredentialSummaryDto> Certificates { get; set; } = [];
    public bool HasZeroActiveSecrets { get; set; }
    public bool AllSecretsExpired { get; set; }
    public int? DaysUntilExpiry { get; set; }
}
