using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class CertificateAudit(EntraGraphService graph)
{
    public Task<IReadOnlyList<ServicePrincipalAuditDto>> RunAsync(int? limit = null, CancellationToken ct = default) =>
        graph.GetServicePrincipalsWithCertificatesAsync(limit, cancellationToken: ct);
}
