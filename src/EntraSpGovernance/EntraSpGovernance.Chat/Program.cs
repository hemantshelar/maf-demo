using System.Reflection;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Graph;
using EntraSpGovernance.Core.Agents;
using EntraSpGovernance.Core.Configuration;
using EntraSpGovernance.Core.Graph;

Console.WriteLine("Entra SP Governance Chat (type 'exit' to quit)");
Console.WriteLine();

var hostAssembly = Assembly.GetExecutingAssembly();
var graphConfig = new GraphConfigurationProvider(hostAssembly);
Console.WriteLine($"Graph config: {graphConfig.ConfigSource}");
Console.WriteLine($"User Secrets file: {AppConfigurationBuilder.GetUserSecretsFilePath()}");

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
var agentRegistration = new AgentRegistration(graphService);

var (chatConfiguration, chatConfigSource) = AppConfigurationBuilder.BuildWithAppSettings(hostAssembly);
var chatOptions = ChatClientFactory.GetChatOptions(chatConfiguration);
Console.WriteLine($"Chat config: {chatConfigSource}");
Console.WriteLine($"Chat provider: {chatOptions.Provider}, model: {chatOptions.Model}");
Console.WriteLine($"Chat endpoint: {chatOptions.Endpoint}");
Console.WriteLine();

var innerChatClient = ChatClientFactory.Create(chatConfiguration);
// Ensure tool calls are executed (required for local Docker models).
var chatClient = new FunctionInvokingChatClient(innerChatClient, loggerFactory: null);
var agent = agentRegistration.CreateOrchestratorAgent(chatClient);

var history = new List<ChatMessage>
{
    new(ChatRole.System, agent.Instructions ?? string.Empty)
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
        var msg = ex.Message.Contains("Graph", StringComparison.OrdinalIgnoreCase) ||
                  ex.Message.Contains("AADSTS", StringComparison.OrdinalIgnoreCase) ||
                  ex.InnerException?.Message.Contains("AADSTS", StringComparison.OrdinalIgnoreCase) == true
            ? GraphAuthValidator.BuildHelpMessage(ex)
            : ex.Message;
        Console.Error.WriteLine($"Error: {msg}");
    }
}

return 0;
