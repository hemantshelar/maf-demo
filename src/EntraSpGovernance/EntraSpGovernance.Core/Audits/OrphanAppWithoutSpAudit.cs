using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class OrphanAppWithoutSpAudit(EntraGraphService graph)
{
    public Task<IReadOnlyList<OrphanAppDto>> RunAsync(int? limit = null, CancellationToken ct = default) =>
        graph.GetOrphanServicePrincipalsAsync(limit, ct);
}
