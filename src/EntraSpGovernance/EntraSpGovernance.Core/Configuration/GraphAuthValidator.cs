using Azure.Core;
using Azure.Identity;

namespace EntraSpGovernance.Core.Configuration;

public static class GraphAuthValidator
{
    public static async Task ValidateAsync(AppRegMafDemoOptions options, CancellationToken cancellationToken = default)
    {
        var credential = new ClientSecretCredential(options.TenantId, options.ClientId, options.ClientSecret);
        try
        {
            var token = await credential.GetTokenAsync(
                new TokenRequestContext(["https://graph.microsoft.com/.default"]),
                cancellationToken);
            if (string.IsNullOrWhiteSpace(token.Token))
                throw new InvalidOperationException("Graph token acquisition returned an empty token.");
        }
        catch (AuthenticationFailedException ex)
        {
            throw new InvalidOperationException(BuildHelpMessage(ex), ex);
        }
    }

    public static string BuildHelpMessage(Exception ex)
    {
        var message = ex.Message;
        if (ex.InnerException is not null)
            message += " " + ex.InnerException.Message;

        if (message.Contains("7000215", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Invalid client secret", StringComparison.OrdinalIgnoreCase))
        {
            return """
                Microsoft Graph authentication failed: invalid client secret (AADSTS7000215).

                In User Secrets (Visual Studio: Manage User Secrets), set APP_REG_MAF_DEMO:ClientSecret to the secret *Value* from Entra:
                  App registrations → APP_REG_MAF_DEMO → Certificates & secrets → Client secrets → Value column.

                Use the Value shown only when the secret was created — not the Secret ID.
                If the secret expired, create a new client secret and update User Secrets.
                """;
        }

        return $"""
            Microsoft Graph authentication failed.

            {message.Trim()}

            Check APP_REG_MAF_DEMO in User Secrets: TenantId, ClientId, and ClientSecret.
            Read-only Chat/CLI: Application.Read.All and Directory.Read.All (admin consent).
            Create app registration / enterprise app (Provisioner): Application.ReadWrite.All (admin consent).
            """;
    }
}
