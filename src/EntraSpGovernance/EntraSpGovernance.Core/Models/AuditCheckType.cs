namespace EntraSpGovernance.Core.Models;

public enum AuditCheckType
{
    ExpiredSecrets,
    SecretsExpiringWithinDays,
    AllSecretsExpired,
    ZeroActiveSecrets,
    Certificates,
    ManifestTag,
    OrphanSp,
    Search,
    FullAudit
}
