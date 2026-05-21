using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class ManifestTagAudit(EntraGraphService graph)
{
    public Task<IReadOnlyList<ManifestTagMatchDto>> RunAsync(string tag, int? limit = null, CancellationToken ct = default) =>
        graph.GetServicePrincipalsByManifestTagAsync(tag, limit, ct);
}
