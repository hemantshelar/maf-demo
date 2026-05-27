namespace EntraSpGovernance.Core.Models;

/// <summary>
/// Filters for querying app registrations by client secret/password credential counts.
/// All bounds are inclusive. Omit a bound to leave it unconstrained.
/// </summary>
public sealed class AppRegistrationSecretQuery
{
    public string? DisplayName { get; init; }
    /// <summary>Exact total password credential count (overrides min/max total when set).</summary>
    public int? TotalSecretsEquals { get; init; }
    public int? MinTotalSecrets { get; init; }
    public int? MaxTotalSecrets { get; init; }
    public int? MinActiveSecrets { get; init; }
    public int? MaxActiveSecrets { get; init; }
    public int? MinExpiredSecrets { get; init; }
    public int? MaxExpiredSecrets { get; init; }
    /// <summary>When set, app must have at least one non-expired secret expiring within this many days.</summary>
    public int? ExpiringWithinDays { get; init; }
    public bool IncludeCredentialDetails { get; init; } = true;
}
