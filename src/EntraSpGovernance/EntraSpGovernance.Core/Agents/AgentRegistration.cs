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
        Always use the provided tools to answer questions. Never invent counts, dates, or object IDs.
        
        Terminology (critical):
        - "App registration" = Microsoft Graph application object. Use count_app_registrations or list_app_registrations.
        - "Service principal" / "enterprise application" = servicePrincipal object. Use count_service_principals or search_service_principals.
        - App registrations and service principals are NOT the same count. Do NOT use search_service_principals to count app registrations.
        
        For "how many app registrations": call count_app_registrations (includeList true to show names).
        Never pass limit=1 when the user asks for a total count.
        
        Refuse requests to create, update, delete secrets, app registrations, or run arbitrary Graph queries.
        After a tool returns, answer in plain language with the numeric count and names from the tool result.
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
        AIFunctionFactory.Create(CountAppRegistrations),
        AIFunctionFactory.Create(ListAppRegistrations),
        AIFunctionFactory.Create(CountServicePrincipals),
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

    [Description("Count app registrations (Entra App registrations blade). NOT service principals.")]
    private Task<CountResultDto<ApplicationRegistrationDto>> CountAppRegistrations(
        [Description("Include display names and appIds in the response.")] bool includeList = true,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.CountApplicationRegistrationsAsync(includeList, limit, cancellationToken);

    [Description("List app registrations from Entra (application objects). NOT enterprise apps.")]
    private Task<IReadOnlyList<ApplicationRegistrationDto>> ListAppRegistrations(
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.ListApplicationRegistrationsAsync(limit, cancellationToken);

    [Description("Count enterprise applications (service principals). NOT app registrations.")]
    private Task<CountResultDto<ServicePrincipalAuditDto>> CountServicePrincipals(
        CancellationToken cancellationToken = default) =>
        _graph.CountServicePrincipalsAsync(cancellationToken);

    [Description("Orphan: app registration exists but no enterprise application for same appId.")]
    private Task<IReadOnlyList<OrphanAppDto>> GetOrphanServicePrincipals(
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetOrphanServicePrincipalsAsync(limit, cancellationToken);

    [Description("Search enterprise applications (service principals) by display name or appId. Do NOT use for counting app registrations.")]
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
