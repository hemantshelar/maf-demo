using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace EntraSpGovernance.Chat;

/// <summary>
/// Console and structured logging for LLM tool/function invocations.
/// </summary>
internal static class ChatClientToolInvocationLogging
{
    /// <summary>
    /// Wraps <see cref="FunctionInvokingChatClient"/> with a console line per tool call and optional Microsoft.Extensions.AI logging.
    /// </summary>
    /// <param name="inner">Underlying chat client (e.g. OpenAI).</param>
    /// <param name="enableStructuredLogging">When true, enables <see cref="ILogger"/> output from FunctionInvokingChatClient (Debug/Trace).</param>
    public static IChatClient CreateFunctionInvokingClient(IChatClient inner, bool enableStructuredLogging = false)
    {
        ILoggerFactory? loggerFactory = enableStructuredLogging
            ? LoggerFactory.Create(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Debug))
            : null;

        var client = new FunctionInvokingChatClient(inner, loggerFactory)
        {
            AllowConcurrentInvocation = false
        };
        client.FunctionInvoker = async (context, cancellationToken) =>
        {
            var toolName = context.Function.Name ?? context.Function.GetType().Name;
            Console.WriteLine($"Invoking {toolName}");

            var result = await context.Function.InvokeAsync(context.Arguments, cancellationToken).ConfigureAwait(false);
            return result;
        };

        return client;
    }
}
