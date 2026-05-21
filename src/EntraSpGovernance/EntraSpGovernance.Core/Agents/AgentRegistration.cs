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
        - App registration client secrets (Certificates & secrets on the app): get_app_registrations_with_secrets_expiring_within_days (works for any day window: 5, 365, 1000). Pass days as a number string.
        - Do NOT use get_secrets_expiring_within_days when the user says app registration — it misses orphan apps and may fail for large day values.
        
        For "how many app registrations": call count_app_registrations (includeList true to show names).
        Never pass limit=1 when the user asks for a total count.
        
        Manifest tags (application.tags) use Key: value strings, often comma-separated (e.g. ApplicationOwner: a@x.com,b@y.com).
        - Full literal tag string (e.g. "Environment: DEV"): get_service_principals_by_manifest_tag.
        - Filter by attribute key + value (find apps where owner email contains hemant): get_app_registrations_by_manifest_attribute (requires attributeKey AND value; not for lookup by app name).
        - Tags/owner for one named app (e.g. who owns APP_REG_MAF_DEMO): get_app_registration_manifest_attributes(displayName=...).
        - Discovery: list_manifest_attribute_keys, list_manifest_attribute_values (only from apps that already have key:value tags).
        - Empty or missing tags array: get_app_registrations_without_manifest_tags. Do NOT infer tag coverage from list_manifest_attribute_keys.
        Match modes: "exactly" -> exact; "starts with" / "init" -> startsWith; "contains" -> contains.
        
        Refuse requests to create, update, delete secrets, app registrations, or run arbitrary Graph queries.
        After a tool returns, answer in plain language with the numeric count and names from the tool result.
        """;

    private IList<AITool> CreateTools() =>
    [
        AIFunctionFactory.Create(GetExpiredSecrets),
        AIFunctionFactory.Create(GetSecretsExpiringWithinDays),
        AIFunctionFactory.Create(GetAppRegistrationsWithSecretsExpiringWithinDays),
        AIFunctionFactory.Create(CountServicePrincipalsAllSecretsExpired),
        AIFunctionFactory.Create(GetZeroActiveSecrets),
        AIFunctionFactory.Create(GetServicePrincipalsWithCertificates),
        AIFunctionFactory.Create(GetServicePrincipalCredentialDetail),
        AIFunctionFactory.Create(GetServicePrincipalsByManifestTag),
        AIFunctionFactory.Create(GetAppRegistrationsByManifestAttribute),
        AIFunctionFactory.Create(GetAppRegistrationManifestAttributes),
        AIFunctionFactory.Create(ListManifestAttributeKeys),
        AIFunctionFactory.Create(ListManifestAttributeValues),
        AIFunctionFactory.Create(GetAppRegistrationsWithoutManifestTags),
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

    [Description("Enterprise applications (service principals) with a client secret expiring within N days. Misses orphan app registrations.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetSecretsExpiringWithinDays(
        [Description("Number of days ahead (e.g. 5 for next five days).")] int days = 1,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetSecretsExpiringWithinDaysAsync(days, limit, cancellationToken);

    [Description("App registrations whose client secret expires within N days. REQUIRED for app registration expiry questions (5, 365, 1000, etc.). Returns count and list.")]
    private Task<CountResultDto<ApplicationRegistrationCredentialAuditDto>> GetAppRegistrationsWithSecretsExpiringWithinDays(
        [Description("Days ahead as number, e.g. 5, 365, or 1000 (max 3650).")] string days = "5",
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationsWithSecretsExpiringWithinDaysAsync(
            CredentialAnalyzer.ParseExpiringDays(days),
            limit,
            cancellationToken);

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

    [Description("Enterprise apps linked to app registrations whose manifest tag equals the full tag string exactly (e.g. tag='Environment: DEV').")]
    private Task<IReadOnlyList<ManifestTagMatchDto>> GetServicePrincipalsByManifestTag(
        string tag,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalsByManifestTagAsync(tag, limit, cancellationToken);

    [Description("Find app registrations by manifest attribute key and search value (e.g. key=ApplicationOwner, value=hemant@email.com). NOT for who owns a named app — use get_app_registration_manifest_attributes.")]
    private Task<IReadOnlyList<ManifestTagMatchDto>> GetAppRegistrationsByManifestAttribute(
        [Description("Attribute key, e.g. ApplicationOwner, Environment, BU.")] string attributeKey,
        [Description("Search text (email, DEV, hemant, etc.).")] string value,
        [Description("exact, contains, or startsWith.")] string? matchMode = null,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationsByManifestAttributeAsync(
            attributeKey,
            value,
            ManifestTagParser.ParseMatchMode(matchMode),
            limit,
            cancellationToken);

    [Description("Manifest tags and parsed attributes for one app registration by exact displayName or appId (client id). Use for 'who is the application owner of APP_REG_MAF_DEMO'.")]
    private Task<ApplicationManifestAttributesDto?> GetAppRegistrationManifestAttributes(
        [Description("Exact app registration display name, e.g. APP_REG_MAF_DEMO.")] string? displayName = null,
        [Description("Application (client) ID GUID.")] string? appId = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationManifestAttributesAsync(displayName, appId, cancellationToken);

    [Description("Distinct key:value attribute keys found on apps that have manifest tags. Does NOT list apps without tags; use get_app_registrations_without_manifest_tags for that.")]
    private Task<IReadOnlyList<string>> ListManifestAttributeKeys(
        CancellationToken cancellationToken = default) =>
        _graph.ListManifestAttributeKeysAsync(cancellationToken);

    [Description("App registrations with empty or missing application.tags (e.g. tags: []). Use for 'no tags', 'without tags', 'empty tags'.")]
    private Task<CountResultDto<ApplicationRegistrationDto>> GetAppRegistrationsWithoutManifestTags(
        [Description("Include display names and appIds in the response.")] bool includeList = true,
        int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationsWithoutManifestTagsAsync(includeList, limit, cancellationToken);

    [Description("Distinct values for one manifest attribute key (comma-separated tokens expanded).")]
    private Task<IReadOnlyList<string>> ListManifestAttributeValues(
        string attributeKey,
        CancellationToken cancellationToken = default) =>
        _graph.ListManifestAttributeValuesAsync(attributeKey, cancellationToken);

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
