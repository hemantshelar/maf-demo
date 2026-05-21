using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class ManifestAttributeAudit(EntraGraphService graph)
{
    public Task<IReadOnlyList<ManifestTagMatchDto>> RunAsync(
        string attributeKey,
        string value,
        ManifestAttributeMatchMode matchMode = ManifestAttributeMatchMode.Exact,
        int? limit = null,
        CancellationToken ct = default) =>
        graph.GetAppRegistrationsByManifestAttributeAsync(attributeKey, value, matchMode, limit, ct);
}
