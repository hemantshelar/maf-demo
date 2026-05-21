using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class AppRegistrationsExpiringSecretsAudit(EntraGraphService graph)
{
    public Task<CountResultDto<ApplicationRegistrationCredentialAuditDto>> RunAsync(
        int days,
        int? limit = null,
        CancellationToken ct = default) =>
        graph.GetAppRegistrationsWithSecretsExpiringWithinDaysAsync(days, limit, ct);
}
