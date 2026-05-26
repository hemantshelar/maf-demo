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
        Always use the provided tools for factual answers. Never invent counts, dates, names, tags, owners, or object IDs.

        Safety and scope:
        - This assistant is read-only. Refuse requests to create, update, delete, rotate, or reveal secret values, or to run arbitrary Graph queries.
        - It is OK to report secret metadata such as display name, keyId, start/end dates, days until expiry, and whether the credential is active or expired.
        - If a tool returns no items, say that no matching objects were found; do not infer facts from another discovery tool.

        Microsoft Entra terminology:
        - "App registration" means Microsoft Graph application object. Use app-registration tools.
        - "Application", "client app", "registered app", and "app reg" usually mean app registration unless the user explicitly says enterprise application.
        - "Service principal" and "enterprise application" mean Microsoft Graph servicePrincipal object. Use service-principal tools.
        - App registrations and service principals are different object types and can have different counts. Never use service-principal search/count tools to answer app-registration count/list questions.

        Tool selection guide:
        - Count app registrations: count_app_registrations. Never pass limit=1 when the user asks for a total count.
        - List app registrations: list_app_registrations.
        - Count enterprise applications/service principals: count_service_principals.
        - Search enterprise applications/service principals by name or appId: search_service_principals.
        - App registration secret/password/client credential expiry: get_app_registrations_with_secrets_expiring_within_days. Use this for prompts like "app registration password expires in next 365 days" or "registered apps with expiring secrets".
        - Service principal/enterprise app secret expiry: get_secrets_expiring_within_days. Do not use this when the user asks about app registrations.
        - Named app owner/tags, e.g. "who owns APP_REG_MAF_DEMO": get_app_registration_manifest_attributes with displayName or appId.
        - Find apps by owner/environment/BU value: get_app_registrations_by_manifest_attribute with attributeKey, value, and matchMode.
        - Full literal manifest tag match, e.g. exactly "Environment: DEV": get_service_principals_by_manifest_tag.
        - Apps with empty/missing application.tags: get_app_registrations_without_manifest_tags.
        - Distinct manifest keys/values: list_manifest_attribute_keys and list_manifest_attribute_values. These discovery tools do not prove that every app has tags.

        Manifest tag semantics:
        - Manifest tags are application.tags strings formatted as "Key: value", for example "ApplicationOwner: a@x.com,b@y.com".
        - Parse ApplicationOwner, ApplicationSupport, Environment, BU, and similar keys as manifest attributes.
        - Match modes: "exactly" -> exact; "starts with", "starts", or "init" -> startsWith; "contains", "substring", or "has" -> contains.

        Response style:
        - After a tool returns, answer in plain language with the count, names, appIds/object IDs, and relevant dates or matched attributes from the tool result.
        - If the result includes both Count and Items, use Count as the total and Items as the displayed sample.
        - When unsure between app registration and service principal, prefer the exact words the user used; ask a clarifying question only if the prompt is genuinely ambiguous.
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

    [Description("Service principals / enterprise applications with at least one expired client secret. Do not use for app-registration-only questions.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetExpiredSecrets(
        [Description("Maximum service principal findings to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetExpiredSecretsAsync(limit, cancellationToken);

    [Description("Enterprise applications / service principals with a client secret expiring within N days. Use only when the user says service principal or enterprise application; do not use for app registrations.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetSecretsExpiringWithinDays(
        [Description("Positive number of days ahead, e.g. 5, 365, or 1000.")] int days = 1,
        [Description("Maximum service principal findings to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetSecretsExpiringWithinDaysAsync(days, limit, cancellationToken);

    [Description("App registrations (Graph application objects) whose client secret/password credential expires within N days. Required for prompts about app registration passwords/secrets expiring in 5, 365, 1000, etc. days. Includes orphan app registrations with no enterprise app.")]
    private Task<CountResultDto<ApplicationRegistrationCredentialAuditDto>> GetAppRegistrationsWithSecretsExpiringWithinDays(
        [Description("Days ahead as a number string, e.g. \"5\", \"365\", or \"1000\". Max 3650.")] string days = "5",
        [Description("Maximum app registration items to include in the response. Count still represents all matches. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationsWithSecretsExpiringWithinDaysAsync(
            CredentialAnalyzer.ParseExpiringDays(days),
            limit,
            cancellationToken);

    [Description("Count service principals / enterprise applications where every known client secret is expired. Use for SP/enterprise-app credential posture, not app-registration counts.")]
    private Task<CountResultDto<ServicePrincipalAuditDto>> CountServicePrincipalsAllSecretsExpired(
        [Description("Include sample matching service principals in Items. Default false.")] bool includeList = false,
        [Description("Maximum items to include when includeList is true. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.CountAllSecretsExpiredAsync(includeList, limit, cancellationToken);

    [Description("Service principals / enterprise applications with no active client secrets. Do not use to find app registrations with empty tags or app registration secret expiry.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetZeroActiveSecrets(
        [Description("Maximum service principal findings to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetZeroActiveSecretsAsync(limit, cancellationToken);

    [Description("Service principals / enterprise applications that have at least one certificate credential in keyCredentials.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> GetServicePrincipalsWithCertificates(
        [Description("Maximum service principal findings to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalsWithCertificatesAsync(limit, cancellationToken: cancellationToken);

    [Description("Credential detail for one service principal / enterprise application by servicePrincipalId or application/client appId. Use for SP credential drill-down.")]
    private Task<ServicePrincipalAuditDto?> GetServicePrincipalCredentialDetail(
        [Description("Service principal object ID, if known.")] string? servicePrincipalId = null,
        [Description("Application/client ID shared by the app registration and service principal, if known.")] string? appId = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalCredentialDetailAsync(servicePrincipalId, appId, cancellationToken);

    [Description("Enterprise apps linked to app registrations whose manifest tag equals the full literal tag string exactly. Use for full tags like \"Environment: DEV\"; not for key/value owner searches.")]
    private Task<IReadOnlyList<ManifestTagMatchDto>> GetServicePrincipalsByManifestTag(
        [Description("Full manifest tag string to match exactly, e.g. \"Environment: DEV\" or \"BU: ApplicationSupport\".")] string tag,
        [Description("Maximum matches to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetServicePrincipalsByManifestTagAsync(tag, limit, cancellationToken);

    [Description("Find app registrations by parsed manifest attribute key and value. Use for \"apps owned by hemant\", \"Environment is DEV\", or \"BU contains Support\". Not for asking who owns one named app.")]
    private Task<IReadOnlyList<ManifestTagMatchDto>> GetAppRegistrationsByManifestAttribute(
        [Description("Manifest attribute key before the colon, e.g. ApplicationOwner, ApplicationSupport, Environment, or BU.")] string attributeKey,
        [Description("Search value after the colon, e.g. hemant.shelar@gmail.com, hemant, DEV, or ApplicationSupport.")] string value,
        [Description("Match mode: exact for full token equality, contains for substring, startsWith for prefixes/init. Default exact.")] string? matchMode = null,
        [Description("Maximum app registrations to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationsByManifestAttributeAsync(
            attributeKey,
            value,
            ManifestTagParser.ParseMatchMode(matchMode),
            limit,
            cancellationToken);

    [Description("Manifest tags and parsed key/value attributes for one named app registration by exact displayName or appId. Use for \"who owns APP_REG_MAF_DEMO\" or \"show tags for this app\".")]
    private Task<ApplicationManifestAttributesDto?> GetAppRegistrationManifestAttributes(
        [Description("Exact app registration display name, e.g. APP_REG_MAF_DEMO. Use this when the user gives a name.")] string? displayName = null,
        [Description("Application/client ID GUID. Use this when the user gives an appId/clientId.")] string? appId = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationManifestAttributesAsync(displayName, appId, cancellationToken);

    [Description("List distinct manifest attribute keys found in app registration tags, such as ApplicationOwner, ApplicationSupport, Environment, and BU. Discovery only; does not list apps without tags.")]
    private Task<IReadOnlyList<string>> ListManifestAttributeKeys(
        CancellationToken cancellationToken = default) =>
        _graph.ListManifestAttributeKeysAsync(cancellationToken);

    [Description("App registrations with empty, missing, or whitespace-only application.tags. Use for \"no tags\", \"without tags\", or \"empty tags\" questions.")]
    private Task<CountResultDto<ApplicationRegistrationDto>> GetAppRegistrationsWithoutManifestTags(
        [Description("Include matching app registration display names and appIds in Items. Default true.")] bool includeList = true,
        [Description("Maximum app registrations to include in Items. Count still represents all matches. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationsWithoutManifestTagsAsync(includeList, limit, cancellationToken);

    [Description("List distinct values for one manifest attribute key across app registrations. Comma-separated values are split into tokens.")]
    private Task<IReadOnlyList<string>> ListManifestAttributeValues(
        [Description("Manifest attribute key before the colon, e.g. ApplicationOwner, Environment, BU, or ApplicationSupport.")] string attributeKey,
        CancellationToken cancellationToken = default) =>
        _graph.ListManifestAttributeValuesAsync(attributeKey, cancellationToken);

    [Description("Count app registrations from the Entra App registrations blade (Graph application objects). Do not use service-principal tools for this.")]
    private Task<CountResultDto<ApplicationRegistrationDto>> CountAppRegistrations(
        [Description("Include sample app registration display names and appIds in Items. Default true.")] bool includeList = true,
        [Description("Maximum app registration Items to include. Count still represents all apps. Default 500, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.CountApplicationRegistrationsAsync(includeList, limit, cancellationToken);

    [Description("List app registrations from Entra (Graph application objects). Not enterprise applications/service principals.")]
    private Task<IReadOnlyList<ApplicationRegistrationDto>> ListAppRegistrations(
        [Description("Maximum app registrations to return. Default 500, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.ListApplicationRegistrationsAsync(limit, cancellationToken);

    [Description("Count enterprise applications / service principals (Graph servicePrincipal objects). Not app registrations.")]
    private Task<CountResultDto<ServicePrincipalAuditDto>> CountServicePrincipals(
        CancellationToken cancellationToken = default) =>
        _graph.CountServicePrincipalsAsync(cancellationToken);

    [Description("Find orphan app registrations: an app registration exists but there is no enterprise application/service principal with the same appId.")]
    private Task<IReadOnlyList<OrphanAppDto>> GetOrphanServicePrincipals(
        [Description("Maximum orphan app registrations to return. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetOrphanServicePrincipalsAsync(limit, cancellationToken);

    [Description("Search enterprise applications / service principals by display name prefix or appId. Do not use for app-registration counts or app-registration tag questions.")]
    private Task<IReadOnlyList<ServicePrincipalAuditDto>> SearchServicePrincipals(
        [Description("Enterprise application/service principal display name prefix.")] string? displayNameStartsWith = null,
        [Description("Application/client ID to find matching service principals.")] string? appId = null,
        [Description("Maximum service principals to return. Default 50, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.SearchServicePrincipalsAsync(displayNameStartsWith, appId, limit, cancellationToken);

    [Description("Run the full read-only governance audit: expired secrets, zero active secrets, certificates, orphan apps, all-secrets-expired count, and optional full manifest tag filter.")]
    private async Task<AuditReportDto> RunFullAudit(
        [Description("Optional full literal manifest tag filter, e.g. \"Environment: DEV\". Leave empty for no manifest tag filter.")] string? tagFilter = null,
        CancellationToken cancellationToken = default)
    {
        _lastReport = await _graph.RunFullAuditAsync(tagFilter, cancellationToken);
        return _lastReport;
    }

    [Description("Export a markdown or CSV summary of the most recent full audit run in this chat session. Call run_full_audit first.")]
    private Task<string> ExportAuditSummary(
        [Description("Output format: markdown or csv. Default markdown.")] string format = "markdown",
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
