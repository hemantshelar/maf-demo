using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Audits;

public sealed class AppRegistrationsWithoutTagsAudit(EntraGraphService graph)
{
    public Task<CountResultDto<ApplicationRegistrationDto>> RunAsync(
        bool includeList = true,
        int? limit = null,
        CancellationToken ct = default) =>
        graph.GetAppRegistrationsWithoutManifestTagsAsync(includeList, limit, ct);
}
