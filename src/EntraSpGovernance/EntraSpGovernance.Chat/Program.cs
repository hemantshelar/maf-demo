using System.Reflection;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Graph;
using Microsoft.Kiota.Abstractions;
using EntraSpGovernance.Chat;
using EntraSpGovernance.Core.Agents;
using EntraSpGovernance.Core.Configuration;
using EntraSpGovernance.Core.Graph;

Console.WriteLine("Entra SP Governance Chat (type 'exit' to quit)");
Console.WriteLine();

var hostAssembly = Assembly.GetExecutingAssembly();
var graphConfig = new GraphConfigurationProvider(hostAssembly);
Console.WriteLine($"Graph config: {graphConfig.ConfigSource}");

GraphServiceClient graphClient;
try
{
    graphClient = await graphConfig.CreateGraphServiceClientAsync(validateToken: true);
    Console.WriteLine("Graph authentication: OK");
}
catch (Exception ex)
{
    Console.Error.WriteLine(GraphAuthValidator.BuildHelpMessage(ex));
    return 1;
}

var graphService = new EntraGraphService(graphClient, graphConfig.GraphPageSize);
var governance = AppConfigurationBuilder.GetGovernanceOptions(hostAssembly);

var (chatConfiguration, chatConfigSource) = AppConfigurationBuilder.BuildWithAppSettings(hostAssembly);
var chatOptions = ChatClientFactory.GetChatOptions(chatConfiguration);
Console.WriteLine($"Chat config: {chatConfigSource}");
Console.WriteLine($"Chat provider: {chatOptions.Provider}, model: {chatOptions.Model}");
Console.WriteLine($"Chat endpoint: {chatOptions.Endpoint}");
Console.WriteLine();

var innerChatClient = ChatClientFactory.Create(chatConfiguration);
var enableToolDebugLog = string.Equals(
    Environment.GetEnvironmentVariable("CHAT_TOOL_LOG_DEBUG"),
    "true",
    StringComparison.OrdinalIgnoreCase);
// Executes tool calls and prints "Invoking {tool name}" for each function the model requests.
var chatClient = ChatClientToolInvocationLogging.CreateFunctionInvokingClient(
    innerChatClient,
    enableStructuredLogging: enableToolDebugLog);
AIAgent agent = EntraAppLifecycleWorkflow.BuildCheckAndCreateAgent(chatClient, graphService, governance);
Console.WriteLine($"Agent: {agent.Name ?? "entra-app-check-and-create"}");

var history = new List<ChatMessage>
{
    new(ChatRole.System, EntraAppLifecycleWorkflow.SystemInstructions)
};

while (true)
{
    Console.Write("> ");
    var input = Console.ReadLine();
    if (string.IsNullOrWhiteSpace(input) ||
        input.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
        input.Equals("quit", StringComparison.OrdinalIgnoreCase))
    {
        break;
    }

    history.Add(new ChatMessage(ChatRole.User, input));

    try
    {
        var response = await agent.RunAsync(history);
        var text = response.Text ?? response.ToString();
        Console.WriteLine();
        Console.WriteLine(text);
        Console.WriteLine();
        history.Add(new ChatMessage(ChatRole.Assistant, text));
    }
    catch (Exception ex)
    {
        var msg = FormatChatError(ex);
        Console.Error.WriteLine($"Error: {msg}");
    }
}

static string FormatChatError(Exception ex)
{
    for (var current = ex; current is not null; current = current.InnerException)
    {
        if (current is ApiException apiEx)
            return $"Graph request failed ({apiEx.ResponseStatusCode}): {apiEx.Message}";
    }

    if (ex is ArgumentOutOfRangeException or ArgumentException)
        return ex.Message;

    if (ex.Message.Contains("Graph", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("AADSTS", StringComparison.OrdinalIgnoreCase) ||
        ex.InnerException?.Message.Contains("AADSTS", StringComparison.OrdinalIgnoreCase) == true)
        return GraphAuthValidator.BuildHelpMessage(ex);

    return ex.Message;
}

return 0;
