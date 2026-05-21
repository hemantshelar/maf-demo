using System.ClientModel;
using Azure;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;

namespace EntraSpGovernance.Core.Configuration;

public static class ChatClientFactory
{
    public static ChatOptions GetChatOptions(IConfiguration configuration)
    {
        var options = new ChatOptions();

        if (configuration.GetSection(ChatOptions.SectionName).Exists())
        {
            configuration.GetSection(ChatOptions.SectionName).Bind(options);
        }
        else
        {
            options.Provider = configuration["CHAT_PROVIDER"] ?? options.Provider;
            options.Endpoint = configuration["CHAT_ENDPOINT"]
                ?? configuration["AZURE_OPENAI_ENDPOINT"]
                ?? options.Endpoint;
            options.Model = configuration["CHAT_MODEL"]
                ?? configuration["AZURE_OPENAI_DEPLOYMENT"]
                ?? options.Model;
            options.ApiKey = configuration["CHAT_API_KEY"]
                ?? configuration["AZURE_OPENAI_API_KEY"]
                ?? options.ApiKey;
        }

        options.Validate();
        return options;
    }

    public static IChatClient Create(IConfiguration configuration)
    {
        var options = GetChatOptions(configuration);
        var provider = options.Provider.Trim();

        if (provider.Equals("AzureOpenAI", StringComparison.OrdinalIgnoreCase))
            return CreateAzureOpenAI(options);

        if (provider.Equals("DockerModelRunner", StringComparison.OrdinalIgnoreCase) ||
            provider.Equals("Docker", StringComparison.OrdinalIgnoreCase) ||
            provider.Equals("OpenAI", StringComparison.OrdinalIgnoreCase))
        {
            return CreateOpenAICompatible(options);
        }

        throw new InvalidOperationException(
            $"Unknown Chat:Provider '{options.Provider}'. Use DockerModelRunner or AzureOpenAI.");
    }

    private static IChatClient CreateOpenAICompatible(ChatOptions options)
    {
        var endpoint = options.Endpoint.TrimEnd('/');
        var openAiClient = new OpenAIClient(
            new ApiKeyCredential(string.IsNullOrWhiteSpace(options.ApiKey) ? "not-needed" : options.ApiKey),
            new OpenAIClientOptions { Endpoint = new Uri(endpoint) });

        return openAiClient.GetChatClient(options.Model).AsIChatClient();
    }

    private static IChatClient CreateAzureOpenAI(ChatOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ApiKey))
            throw new InvalidOperationException("Chat:ApiKey (or AZURE_OPENAI_API_KEY) is required for AzureOpenAI.");

        var azureClient = new AzureOpenAIClient(new Uri(options.Endpoint), new AzureKeyCredential(options.ApiKey));
        return azureClient.GetChatClient(options.Model).AsIChatClient();
    }
}
