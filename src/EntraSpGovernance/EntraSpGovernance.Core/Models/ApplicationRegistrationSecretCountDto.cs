namespace EntraSpGovernance.Core.Models;

/// <summary>
/// App registration with password credential counts (and optional credential metadata).
/// </summary>
public sealed class ApplicationRegistrationSecretCountDto
{
    public string ApplicationId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int TotalSecrets { get; set; }
    public int ActiveSecrets { get; set; }
    public int ExpiredSecrets { get; set; }
    public int ExpiringWithinWindow { get; set; }
    public int? SoonestDaysUntilExpiry { get; set; }
    public IReadOnlyList<CredentialSummaryDto> Secrets { get; set; } = [];
    public IReadOnlyList<CredentialSummaryDto> ActiveSecretsList { get; set; } = [];
    public IReadOnlyList<CredentialSummaryDto> ExpiredSecretsList { get; set; } = [];
    public IReadOnlyList<CredentialSummaryDto> ExpiringSecretsList { get; set; } = [];
}
