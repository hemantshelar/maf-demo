namespace EntraSpGovernance.Core.Models;

/// <summary>
/// Tenant-wide summary of password credential counts on app registrations (one Graph scan).
/// </summary>
public sealed class AppRegistrationSecretCountSummaryDto
{
    public int TotalAppRegistrations { get; set; }
    public int WithNoSecrets { get; set; }
    public int WithExactlyOneSecret { get; set; }
    public int WithExactlyTwoSecrets { get; set; }
    public int WithThreeOrMoreSecrets { get; set; }
    /// <summary>Apps per total secret count, e.g. "0" -> 3, "1" -> 12, "2" -> 1.</summary>
    public IReadOnlyDictionary<int, int> CountByTotalSecrets { get; set; } =
        new Dictionary<int, int>();
}
