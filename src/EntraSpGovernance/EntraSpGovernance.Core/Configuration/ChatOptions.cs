namespace EntraSpGovernance.Core.Configuration;

public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    /// <summary>DockerModelRunner (local) or AzureOpenAI.</summary>
    public string Provider { get; set; } = "DockerModelRunner";

    /// <summary>OpenAI-compatible base URL. Docker Model Runner: http://localhost:12434/engines/v1</summary>
    public string Endpoint { get; set; } = "http://localhost:12434/engines/v1";

    /// <summary>Model id as shown in Docker Desktop Models (e.g. docker.io/ai/qwen3-coder:latest).</summary>
    public string Model { get; set; } = "docker.io/ai/qwen3-coder:latest";

    /// <summary>API key (not required for Docker Model Runner).</summary>
    public string ApiKey { get; set; } = "not-needed";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
            throw new InvalidOperationException($"{SectionName}:Endpoint is required.");
        if (string.IsNullOrWhiteSpace(Model))
            throw new InvalidOperationException($"{SectionName}:Model is required.");
    }
}
