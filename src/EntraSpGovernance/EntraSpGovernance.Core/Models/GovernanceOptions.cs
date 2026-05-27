namespace EntraSpGovernance.Core.Models;

public sealed class GovernanceOptions
{
    public const string SectionName = "Governance";

    public IList<string> DefaultAppTags { get; set; } = new List<string> { "TagsMissing: true" };
}
