namespace EntraSpGovernance.Core.Models;

public sealed class CredentialSummaryDto
{
    public string Source { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? KeyId { get; set; }
    public DateTimeOffset? StartDateTime { get; set; }
    public DateTimeOffset? EndDateTime { get; set; }
    public bool IsActive { get; set; }
    public bool IsExpired { get; set; }
    public bool EndDateUnknown { get; set; }
    public int? DaysUntilExpiry { get; set; }
}
