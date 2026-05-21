namespace EntraSpGovernance.Core.Models;

public sealed class AuditReportDto
{
    public DateTimeOffset GeneratedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? TagFilter { get; set; }
    public IReadOnlyList<ServicePrincipalAuditDto> ExpiredSecrets { get; set; } = [];
    public IReadOnlyList<ServicePrincipalAuditDto> ZeroActiveSecrets { get; set; } = [];
    public IReadOnlyList<ServicePrincipalAuditDto> WithCertificates { get; set; } = [];
    public IReadOnlyList<ManifestTagMatchDto> ManifestTagMatches { get; set; } = [];
    public IReadOnlyList<OrphanAppDto> OrphanApplications { get; set; } = [];
    public CountResultDto<ServicePrincipalAuditDto>? AllSecretsExpired { get; set; }
}
