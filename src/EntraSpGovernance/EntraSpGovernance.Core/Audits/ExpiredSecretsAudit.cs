using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class ExpiredSecretsAudit(EntraGraphService graph)
{
    public Task<IReadOnlyList<ServicePrincipalAuditDto>> RunAsync(int? limit = null, CancellationToken ct = default) =>
        graph.GetExpiredSecretsAsync(limit, ct);
}
