using System.ComponentModel;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;
using EntraSpGovernance.Core.Reporting;

namespace EntraSpGovernance.Core.Agents;

public sealed class AgentRegistration
{
    private readonly EntraGraphService _graph;
    private AuditReportDto? _lastReport;

    public AgentRegistration(EntraGraphService graph) => _graph = graph;

    public ChatClientAgent CreateOrchestratorAgent(IChatClient chatClient) =>
        new(chatClient, CreateOrchestratorInstructions(), tools: CreateTools(), name: "OrchestratorAgent");

    private static string CreateOrchestratorInstructions() =>
        """
        You are an Entra ID service principal governance assistant.
        Always use the provided tools to answer questions about credentials, manifest tags, and orphans.
        Never invent counts, dates, or object IDs — only report data returned by tools.
        Refuse requests to create, update, delete secrets, app registrations, or run arbitrary Graph queries.
        For combined questions, call multiple tools and summarize clearly.
        """;

    private IList<AITool> CreateTools() =>
    [
        AIFunctionFactory.Create(GetExpiredSecrets),
        AIFunctionFactory.Create(GetSecretsExpiringWithinDays),
        AIFunctionFactory.Create(CountServicePrincipalsAllSecretsExpired),
        AIFunctionFactory.Create(GetZeroActiveSecrets),
        AIFunctionFactory.Create(GetServicePrincipalsWithCertificates),
        AIFunctionFactory.Create(GetServicePrincipalCredentialDetail),
        AIFunctionFactory.Create(GetServicePrincipalsByManifestTag),
        AIFunctionFactory.Create(GetOrphanServicePrincipals),
        AIFunctionFactory.Create(SearchServicePrincipals),
        AIFunctionFactory.Create(RunFullAudit),
        AIFunctionFactory.Create(ExportAuditSummary)
    ];

    [Description("SPs with at least one expired client secret.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetExpiredSecrets(
        [Description("Max results (default 100, max 500).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetExpiredSecretsAsync(limit, cancellationToken);

    [Description("SPs with a secret expiring within the next N days.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetSecretsExpiringWithinDays(
        [Description("Number of days ahead (e.g. 1 for tomorrow).")] int days = 1,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetSecretsExpiringWithinDaysAsync(days, limit, cancellationToken);

    [Description("Count of SPs where every client secret is expired.")]
    private Task<CountResultDto<ServicePrincipalAuditDto>> CountServicePrincipalsAllSecretsExpired(
        bool includeList = false,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.CountAllSecretsExpiredAsync(includeList, limit, cancellationToken);

    [Description("SPs with no active client secrets.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetZeroActiveSecrets(
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetZeroActiveSecretsAsync(limit, cancellationToken);

    [Description("SPs with at least one certificate in keyCredentials.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetServicePrincipalsWithCertificates(
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalsWithCertificatesAsync(limit, cancellationToken: cancellationToken);

    [Description("Credential drill-down for one SP by id or appId.")]
    private Task<ServicePrincipalAuditDto?> GetServicePrincipalCredentialDetail(
        string? servicePrincipalId = null,
        string? appId = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalCredentialDetailAsync(servicePrincipalId, appId, cancellationToken);

    [Description("Enterprise apps linked to app registrations with a manifest tag.")]
    private Task<IReadOnlyList<ManifestTagMatchDto>> GetServicePrincipalsByManifestTag(
        string tag,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalsByManifestTagAsync(tag, limit, cancellationToken);

    [Description("Orphan: app registration exists but no enterprise application for same appId.")]
    private Task<IReadOnlyList<OrphanAppDto>> GetOrphanServicePrincipals(
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetOrphanServicePrincipalsAsync(limit, cancellationToken);

    [Description("Search service principals by display name prefix or appId.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> SearchServicePrincipals(
        string? displayNameStartsWith = null,
        string? appId = null,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.SearchServicePrincipalsAsync(displayNameStartsWith, appId, limit, cancellationToken);

    [Description("Run all Phase 1 governance checks.")]
    private async Task<AuditReportDto> RunFullAudit(
        string? tagFilter = null,
        CancellationToken cancellationToken = default)
    {
        _lastReport = await _graph.RunFullAuditAsync(tagFilter, cancellationToken);
        return _lastReport;
    }

    [Description("Markdown or CSV summary of the last full audit.")]
    private Task<string> ExportAuditSummary(
        [Description("markdown or csv")] string format = "markdown",
        CancellationToken cancellationToken = default)
    {
        if (_lastReport is null)
            return Task.FromResult("No audit has been run yet. Call run_full_audit first.");

        var text = format.Equals("csv", StringComparison.OrdinalIgnoreCase)
            ? AuditReportExporter.ToCsvSummary(_lastReport)
            : AuditReportExporter.ToMarkdownSummary(_lastReport);
        return Task.FromResult(text);
    }
}
