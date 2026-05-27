namespace EntraSpGovernance.Core.Models;

public enum ProvisioningStatus
{
    Created,
    SkippedExists,
    Error
}

public sealed class AppProvisioningResultDto
{
    public ProvisioningStatus Status { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string ApplicationId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string? ServicePrincipalId { get; set; }
    public string Message { get; set; } = string.Empty;
}
