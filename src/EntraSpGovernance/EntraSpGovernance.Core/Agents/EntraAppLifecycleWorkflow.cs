using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Agents;

/// <summary>
/// Composes App Inspector and App Provisioner into a handoff workflow.
/// </summary>
public static class EntraAppLifecycleWorkflow
{
    public static string SystemInstructions => """
        You orchestrate Entra app registration lifecycle steps with handoffs.
        Start with the App Inspector for existence/read questions, and hand off to the App Provisioner only for explicit create intent.

        Typical request: "Check if TEST_APP exists; if not, create it with default tags."
        - Inspector handles existence checks and read-only details.
        - Provisioner is used only when the user explicitly asks to create/provision/register an app (or confirms a create prompt with yes/proceed/go ahead).
        - Existence-only questions must stop after Inspector and must not call create tools.
        - If NOT_FOUND plus explicit create intent, Provisioner calls create_app_registration once and create_enterprise_app_for_registration once.
        - Final response should be one consistent answer for the user.
        - In user-facing responses, use precise ID labels: applicationObjectId, appId, and servicePrincipalId.

        Default manifest tags come from Governance:DefaultAppTags (e.g. TagsMissing: true) unless the user specifies other tags.
        Never invent object IDs. Never expose secret values.
        """;

    public static AIAgent BuildCheckAndCreateAgent(
        IChatClient chatClient,
        EntraGraphService graph,
        GovernanceOptions governance)
    {
        var inspector = new EntraAppInspectorAgent(graph).CreateAgent(chatClient);
        var provisioner = new EntraAppProvisionerAgent(graph, governance).CreateAgent(chatClient);

        #pragma warning disable MAAIW001
        var workflow = AgentWorkflowBuilder
            .CreateHandoffBuilderWith(inspector)
            .WithHandoff(
                inspector,
                provisioner,
                "Handoff only when the user explicitly asks to create/provision/register an app or confirms creation.")
            .Build();
        #pragma warning restore MAAIW001

        return workflow.AsAIAgent(name: "entra-app-check-and-create");
    }
}
