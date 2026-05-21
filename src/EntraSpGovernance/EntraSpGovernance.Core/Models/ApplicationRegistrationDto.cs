namespace EntraSpGovernance.Core.Models;

/// <summary>
/// App registration (Microsoft Graph application object), not enterprise application / service principal.
/// </summary>
public sealed class ApplicationRegistrationDto
{
    public string ApplicationId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public IReadOnlyList<string> Tags { get; set; } = [];
    public DateTimeOffset? CreatedDateTime { get; set; }
}
