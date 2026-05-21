using Azure;
using Azure.AI.OpenAI;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using EntraSpGovernance.Core.Agents;
using EntraSpGovernance.Core.Configuration;
using EntraSpGovernance.Core.Graph;

Console.WriteLine("Entra SP Governance Chat (type 'exit' to quit)");
Console.WriteLine();

var graphConfig = new GraphConfigurationProvider();
Console.WriteLine($"Graph config: {graphConfig.ConfigSource}");

var graphClient = graphConfig.CreateGraphServiceClient();
var graphService = new EntraGraphService(graphClient, graphConfig.GraphPageSize);
var agentRegistration = new AgentRegistration(graphService);

var chatClient = CreateChatClient();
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
        Console.Error.WriteLine($"Error: {ex.Message}");
    }
}

static IChatClient CreateChatClient()
{
    var configuration = new ConfigurationBuilder()
        .AddJsonFile("appsettings.json", optional: true)
        .AddEnvironmentVariables()
        .Build();

    var endpoint = configuration["AZURE_OPENAI_ENDPOINT"]
        ?? throw new InvalidOperationException("AZURE_OPENAI_ENDPOINT is required for chat.");
    var deployment = configuration["AZURE_OPENAI_DEPLOYMENT"]
        ?? throw new InvalidOperationException("AZURE_OPENAI_DEPLOYMENT is required for chat.");
    var apiKey = configuration["AZURE_OPENAI_API_KEY"]
        ?? throw new InvalidOperationException("AZURE_OPENAI_API_KEY is required for chat.");

    var azureClient = new AzureOpenAIClient(new Uri(endpoint), new AzureKeyCredential(apiKey));
    return azureClient.GetChatClient(deployment).AsIChatClient();
}
