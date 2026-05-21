namespace EntraSpGovernance.Core.Configuration;

public sealed class AppRegMafDemoOptions
{
    public const string SectionName = "APP_REG_MAF_DEMO";

    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(TenantId))
            throw new InvalidOperationException($"{SectionName}:TenantId is required.");
        if (string.IsNullOrWhiteSpace(ClientId))
            throw new InvalidOperationException($"{SectionName}:ClientId is required.");
        if (string.IsNullOrWhiteSpace(ClientSecret))
            throw new InvalidOperationException($"{SectionName}:ClientSecret is required.");
    }
}
