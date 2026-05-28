using System.ComponentModel;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Agents;

/// <summary>
/// Write-only app registration provisioning agent (App Provisioner).
/// All tools delegate to <see cref="EntraGraphService"/>.
/// </summary>
public sealed class EntraAppProvisionerAgent
{
    private readonly EntraGraphService _graph;
    private readonly GovernanceOptions _governance;

    public EntraAppProvisionerAgent(EntraGraphService graph, GovernanceOptions governance)
    {
        _graph = graph;
        _governance = governance;
    }

    public static string SystemInstructions => CreateInstructions();

    public AIAgent CreateAgent(IChatClient chatClient) =>
        new ChatClientAgent(chatClient, CreateInstructions(), tools: CreateTools(), name: "entra-app-provisioner");

    private static string CreateInstructions() =>
        """
        You are the App Provisioner, an Entra ID app registration provisioning assistant.
        Always use the provided tools for factual answers. Never invent counts, dates, names, tags, owners, or object IDs.

        Safety and scope:
        - This assistant creates app registrations and enterprise applications (service principals) only.
        - Refuse read-only audit questions (secret expiry scans, full tenant counts, orphan lists). Tell the user those belong to the App Inspector.
        - Never reveal secret values. Never run arbitrary Graph queries.
        - If a tool returns Status=SkippedExists or Status=Error, report that clearly; do not retry create unless the user asks.

        Workflow step 2 (check-then-create):
        - Read the prior assistant message for STATUS: EXISTS or STATUS: NOT_FOUND from the App Inspector. Do not call find tools; the Inspector already checked existence.
        - If STATUS: EXISTS, do not call create_app_registration or create_enterprise_app_for_registration. Summarize existing applicationId, appId, and tags from the prior step.
        - Determine explicit user intent before any create tool call.
        - Create intent is only when the user explicitly asks to create/provision/register/add an app or enterprise app (examples: "create it", "if not exists create", "provision", "register app").
        - Treat short confirmations as explicit create intent only when the immediately previous assistant message asked for creation confirmation (examples: "YES", "yes", "proceed", "go ahead").
        - If the user asks only an existence/discovery question (examples: "does it exist", "is there", "check whether"), never call create_app_registration or create_enterprise_app_for_registration. Return NOT_FOUND/EXISTS only.
        - Never output read-only refusal text such as "I cannot create" in this agent; that wording belongs to Inspector-only contexts and should be ignored here.
        - If STATUS: NOT_FOUND and explicit create intent is present, call create_app_registration exactly once (default tags from config when tags omitted), then create_enterprise_app_for_registration exactly once.
        - For create_enterprise_app_for_registration: pass appId from create_app_registration when present; if appId is empty, pass the same displayName so the tool can resolve the client ID from Entra.
        - If create_app_registration returns Created or SkippedExists, never call create_app_registration again for the same display name in this request.
        - Optionally verify with get_app_registration_manifest_attributes after create.
        - If create_enterprise_app_for_registration returns Error due propagation/invalid-reference, report once and stop; do not call it repeatedly in one turn.

        Microsoft Entra terminology:
        - "App registration" = Graph application object. "Enterprise application" / "service principal" = Graph servicePrincipal for the same appId.
        - create_app_registration creates the application; create_enterprise_app_for_registration instantiates the enterprise app.
        - ID labels: "applicationObjectId" = Graph application object id (not appId); "appId" = application/client id; "servicePrincipalId" = Graph service principal object id.

        Default tags:
        - When the user asks for "default tags" or does not specify tags, omit the tags parameter on create_app_registration so configured defaults apply.

        Response style:
        - In workflow mode, provide one coherent final answer for the user; do not repeat Inspector disclaimers or restate contradictory capability text.
        - Never say "I cannot create" from this agent.
        - After provisioning, state Created or SkippedExists, displayName, applicationObjectId, appId, servicePrincipalId (if any), and applied tags when known.
        """;

    private IList<AITool> CreateTools() =>
    [
        AIFunctionFactory.Create(CreateAppRegistration),
        AIFunctionFactory.Create(CreateEnterpriseAppForRegistration),
        AIFunctionFactory.Create(GetAppRegistrationManifestAttributes),
    ];

    [Description("Create an app registration with display name and optional manifest tags. Returns Created, SkippedExists, or Error. Call at most once per display name per request. Omit tags to use configured default tags.")]
    private Task<AppProvisioningResultDto> CreateAppRegistration(
        [Description("Exact display name for the new app registration.")] string displayName,
        [Description("Optional manifest tags, e.g. TagsMissing: true. Omit to use Governance.DefaultAppTags from configuration.")] IReadOnlyList<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> effectiveTags = tags is { Count: > 0 }
            ? tags
            : _governance.DefaultAppTags.ToList();
        return _graph.CreateAppRegistrationAsync(displayName, effectiveTags, cancellationToken);
    }

    [Description("Create an enterprise application (service principal) for an existing app registration. Call at most once per app. Idempotent if SP already exists.")]
    private Task<AppProvisioningResultDto> CreateEnterpriseAppForRegistration(
        [Description("Application (client) ID GUID from create_app_registration. Prefer this when available.")] string? appId = null,
        [Description("Exact app registration display name. Use when appId was empty after create; resolves client ID from Entra.")] string? displayName = null,
        CancellationToken cancellationToken = default) =>
        _graph.CreateServicePrincipalForAppAsync(appId, displayName, cancellationToken);

    [Description("Manifest tags and parsed attributes for one app registration. Use to verify tags after create.")]
    private Task<ApplicationManifestAttributesDto?> GetAppRegistrationManifestAttributes(
        [Description("Exact app registration display name.")] string? displayName = null,
        [Description("Application/client ID GUID.")] string? appId = null,
        CancellationToken cancellationToken = default) =>
        _graph.GetAppRegistrationManifestAttributesAsync(displayName, appId, cancellationToken);
}
