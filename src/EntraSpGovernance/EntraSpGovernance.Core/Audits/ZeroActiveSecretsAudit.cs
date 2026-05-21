using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class ZeroActiveSecretsAudit(EntraGraphService graph)
{
    public Task<IReadOnlyList<ServicePrincipalAuditDto>> RunAsync(int? limit = null, CancellationToken ct = default) =>
        graph.GetZeroActiveSecretsAsync(limit, ct);
}
