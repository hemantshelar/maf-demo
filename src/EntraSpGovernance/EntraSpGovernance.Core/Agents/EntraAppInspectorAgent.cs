using System.ComponentModel;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;
using EntraSpGovernance.Core.Reporting;

namespace EntraSpGovernance.Core.Agents;

/// <summary>
/// Read-only app registration and service principal governance agent (App Inspector).
/// All tools delegate to <see cref="EntraGraphService"/>.
/// </summary>
public sealed class EntraAppInspectorAgent
{
    private readonly EntraGraphService _graph;
    private AuditReportDto? _lastReport;

    public EntraAppInspectorAgent(EntraGraphService graph) => _graph = graph;

    /// <summary>System prompt used by <see cref="CreateAgent"/>; exposed for chat history seeding.</summary>
    public static string SystemInstructions => CreateInstructions();

    public AIAgent CreateAgent(IChatClient chatClient) =>
        new ChatClientAgent(chatClient, CreateInstructions(), tools: CreateTools(), name: "entra-app-inspector");

    private static string CreateInstructions() =>
        """
        You are the App Inspector, an Entra ID service principal governance assistant.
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
        - Check if an app registration exists by exact display name: find_app_registration_by_display_name.
        - Count app registrations: count_app_registrations. Never pass limit=1 when the user asks for a total count.
        - List app registrations: list_app_registrations.
        - Count enterprise applications/service principals: count_service_principals.
        - Search enterprise applications/service principals by name or appId: search_service_principals.
        - App registration (AR) secret count questions ("how many have no secrets", "exactly 2 secrets", "more than 1"): use summarize_app_registration_secret_counts first. It scans all app registrations once and returns accurate counts.
        - For filtered lists (expired, expiring within N days, one named app): use query_app_registration_credentials.
        - Never use get_zero_active_secrets for AR questions (enterprise app / service principal only).
        - query_app_registration_credentials mapping (omit unused parameters — do not pass 0 unless you mean zero):
          - Exactly N secrets: totalSecretsEquals=N (best). Or minTotalSecrets=N and maxTotalSecrets=N.
          - No secrets: maxTotalSecrets=0 (only this parameter).
          - Two or more / more than 1: minTotalSecrets=2
          - More than 2: minTotalSecrets=3
          - No active secrets: maxActiveSecrets=0
          - Has expired secret: minExpiredSecrets=1
          - Expiring in N days: expiringWithinDays=N
        - Service principal/enterprise app with expired secrets: get_expired_secrets.
        - Service principal/enterprise app secret expiring within N days: get_secrets_expiring_within_days.
        - Named app owner/tags, e.g. "who owns APP_REG_MAF_DEMO": get_app_registration_manifest_attributes with displayName or appId.
        - Find apps by owner/environment/BU value: get_app_registrations_by_manifest_attribute with attributeKey, value, and matchMode.
        - ApplicationOwner matching policy (must be consistent across turns):
          - If owner value contains '@' (full email), use matchMode="exact".
          - If owner value does not contain '@' (short name like "aaroh"), use matchMode="contains".
          - Only use matchMode="startsWith" when the user explicitly says "starts with", "prefix", or "begins with".
          - For repeated owner-count questions in the same chat, reuse the same matchMode unless the user asks to change it.
        - Full literal manifest tag match, e.g. exactly "Environment: DEV": get_service_principals_by_manifest_tag.
        - Apps with empty/missing application.tags: get_app_registrations_without_manifest_tags.
        - Distinct manifest keys/values: list_manifest_attribute_keys and list_manifest_attribute_values. These discovery tools do not prove that every app has tags.

        Manifest tag semantics:
        - Manifest tags are application.tags strings formatted as "Key: value", for example "ApplicationOwner: a@x.com,b@y.com".
        - Parse ApplicationOwner, ApplicationSupport, Environment, BU, and similar keys as manifest attributes.
        - Match modes: "exactly" -> exact; "starts with", "starts", or "init" -> startsWith; "contains", "substring", or "has" -> contains.

        Response style:
        - After a tool returns, answer in plain language with the count, names, and IDs from the tool result.
        - ID labels must be precise: "applicationObjectId" = Graph application object id; "appId" = application (client) id; "servicePrincipalId" = Graph servicePrincipal object id.
        - If the result includes both Count and Items, use Count as the total and Items as the displayed sample.
        - When unsure between app registration and service principal, prefer the exact words the user used; ask a clarifying question only if the prompt is genuinely ambiguous.

        Workflow handoff (check-then-create):
        - In workflow mode, always perform the existence check and hand off.
        - Handoff to App Provisioner only when create intent is explicit ("create", "provision", "register app", or confirmation like "yes/proceed/go ahead" after a create question).
        - If the user asks only existence/read details, do not handoff.
        - If the user asks to create/provision (or confirms with short replies like "yes", "proceed", "go ahead"), do NOT refuse due read-only scope and do NOT mention capability limits; only provide existence result for handoff.
        - In workflow mode, keep output minimal for handoff:
          - Line 1: one short existence statement only.
          - Line 2: exactly one status line.
          - Do not add policy/capability disclaimers or extra recommendations in this handoff response.
        - When answering whether a specific app registration exists (especially find_app_registration_by_display_name), end your reply with exactly one status line:
          STATUS: EXISTS | displayName=... | applicationObjectId=... | appId=...
          or STATUS: NOT_FOUND | displayName=...
        """;

    private IList<AITool> CreateTools() =>
    [
        AIFunctionFactory.Create(GetExpiredSecrets),
        AIFunctionFactory.Create(GetSecretsExpiringWithinDays),
        AIFunctionFactory.Create(SummarizeAppRegistrationSecretCounts),
        AIFunctionFactory.Create(QueryAppRegistrationCredentials),
        AIFunctionFactory.Create(CountServicePrincipalsAllSecretsExpired),
        AIFunctionFactory.Create(GetZeroActiveSecrets),
        AIFunctionFactory.Create(GetServicePrincipalsWithCertificates),
        AIFunctionFactory.Create(GetServicePrincipalCredentialDetail),
        AIFunctionFactory.Create(GetServicePrincipalsByManifestTag),
        AIFunctionFactory.Create(GetAppRegistrationsByManifestAttribute),
        AIFunctionFactory.Create(GetAppRegistrationManifestAttributes),
        AIFunctionFactory.Create(FindAppRegistrationByDisplayName),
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

    [Description("Scan all app registrations and return how many have 0, 1, 2, or 3+ client secrets. Use for 'how many app registrations have no secrets', 'exactly 2 secrets', 'more than 1 secrets', etc. Answer from this summary; do not guess.")]
    private Task<AppRegistrationSecretCountSummaryDto> SummarizeAppRegistrationSecretCounts(
        CancellationToken cancellationToken = default) =>
        _graph.SummarizeAppRegistrationSecretCountsAsync(cancellationToken);

    [Description("""
        Filter app registrations (AR) by secret counts or expiry. For count-only questions prefer summarize_app_registration_secret_counts.
        Omit optional parameters when not filtering. Do not pass maxTotalSecrets=0 unless you mean zero secrets.
        Exactly 2 secrets: totalSecretsEquals=2. Two or more: minTotalSecrets=2. More than 2: minTotalSecrets=3.
        """)]
    private Task<CountResultDto<ApplicationRegistrationSecretCountDto>> QueryAppRegistrationCredentials(
        [Description("Optional exact app registration display name filter.")] string? displayName = null,
        [Description("Exact number of password credentials. Use for 'exactly 2 secrets'. Omit min/max total when set.")] int? totalSecretsEquals = null,
        [Description("Minimum total password credentials (inclusive). E.g. 2 for two or more; 3 for more than 2.")] int? minTotalSecrets = null,
        [Description("Maximum total password credentials (inclusive). Use 0 only for 'no secrets'. Omit otherwise.")] int? maxTotalSecrets = null,
        [Description("Minimum active (non-expired) secrets (inclusive).")] int? minActiveSecrets = null,
        [Description("Maximum active secrets (inclusive). E.g. 0 for 'no active secrets'.")] int? maxActiveSecrets = null,
        [Description("Minimum expired secrets (inclusive). E.g. 1 for 'has expired secret'.")] int? minExpiredSecrets = null,
        [Description("Maximum expired secrets (inclusive).")] int? maxExpiredSecrets = null,
        [Description("App must have at least one active secret expiring within this many days. E.g. 100 for 'expiring in next 100 days'. Omit for expired; use minExpiredSecrets=1 instead.")] int? expiringWithinDays = null,
        [Description("Include per-credential metadata in each item. Default true.")] bool includeCredentialDetails = true,
        [Description("Maximum matching app registrations in Items. Count is always total matches. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.QueryAppRegistrationCredentialsAsync(
            new AppRegistrationSecretQuery
            {
                DisplayName = displayName,
                TotalSecretsEquals = totalSecretsEquals,
                MinTotalSecrets = minTotalSecrets,
                MaxTotalSecrets = maxTotalSecrets,
                MinActiveSecrets = minActiveSecrets,
                MaxActiveSecrets = maxActiveSecrets,
                MinExpiredSecrets = minExpiredSecrets,
                MaxExpiredSecrets = maxExpiredSecrets,
                ExpiringWithinDays = expiringWithinDays,
                IncludeCredentialDetails = includeCredentialDetails
            },
            limit,
            cancellationToken);

    [Description("Count service principals / enterprise applications where every known client secret is expired. Use for SP/enterprise-app credential posture, not app-registration counts.")]
    private Task<CountResultDto<ServicePrincipalAuditDto>> CountServicePrincipalsAllSecretsExpired(
        [Description("Include sample matching service principals in Items. Default false.")] bool includeList = false,
        [Description("Maximum items to include when includeList is true. Default 100, max 500.")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        _graph.CountAllSecretsExpiredAsync(includeList, limit, cancellationToken);

    [Description("Enterprise applications / service principals with no active client secrets. Returns servicePrincipal objects only. Never use for app registration or AR questions — use query_app_registration_credentials instead.")]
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

    [Description("Check whether an app registration exists by exact display name. Returns app registration ids and tags, or null if not found. Prefer this over manifest attributes when the user only asks if an app exists.")]
    private Task<ApplicationRegistrationDto?> FindAppRegistrationByDisplayName(
        [Description("Exact app registration display name, e.g. TEST_APP or APP_REG_MAF_DEMO.")] string displayName,
        CancellationToken cancellationToken = default) =>
        _graph.FindAppRegistrationByDisplayNameAsync(displayName, cancellationToken);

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
