using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Agents;

/// <summary>
/// Composes App Inspector and App Provisioner into a sequential check-then-create workflow.
/// </summary>
public static class EntraAppLifecycleWorkflow
{
    public static string SystemInstructions => """
        You orchestrate Entra app registration lifecycle steps: first the App Inspector checks whether an app exists, then the App Provisioner creates it only when needed.

        Typical request: "Check if TEST_APP exists; if not, create it with default tags."
        - Step 1 (Inspector): find_app_registration_by_display_name and report STATUS: EXISTS or STATUS: NOT_FOUND.
        - Step 2 (Provisioner): enforce explicit create intent. Existence-only questions must never trigger create tools.
        - Confirmation turns (for example "yes", "proceed", "go ahead") count as explicit create intent only when the previous assistant turn asked whether to create.
        - Step 2 (Provisioner): if NOT_FOUND and explicit create intent is present, call create_app_registration exactly once, then create_enterprise_app_for_registration exactly once with the appId from that result; if EXISTS, skip all create tools and summarize existing ids.
        - Duplicate create_app_registration calls are blocked in code; still only invoke create tools once each.
        - Final response policy: return one consistent user-facing answer; do not include contradictory read-only refusal text when create tools were used.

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

        var workflow = AgentWorkflowBuilder.BuildSequential(
            "entra-app-check-and-create",
            new[] { inspector, provisioner });

        return workflow.AsAIAgent(name: "entra-app-check-and-create");
    }
}
