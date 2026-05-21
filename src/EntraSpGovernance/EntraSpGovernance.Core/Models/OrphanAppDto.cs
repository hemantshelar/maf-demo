namespace EntraSpGovernance.Core.Models;

public sealed class OrphanAppDto
{
    public string ApplicationId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public IReadOnlyList<string> Tags { get; set; } = [];
}
