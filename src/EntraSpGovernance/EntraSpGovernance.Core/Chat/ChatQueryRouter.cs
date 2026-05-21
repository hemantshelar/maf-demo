using System.Text;
using System.Text.RegularExpressions;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Chat;

/// <summary>
/// Deterministic handlers for common prompts (local LLMs often pick the wrong tool for large day values).
/// </summary>
public static class ChatQueryRouter
{
    private static readonly Regex ExpiringAppSecretDaysRegex = new(
        @"(?:next\s+)?(\d{1,4})\s*(?:dya|days|day)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static async Task<(bool Handled, string? Response)> TryHandleAsync(
        string input,
        EntraGraphService graph,
        CancellationToken cancellationToken = default)
    {
        if (!LooksLikeAppRegistrationExpiringSecretQuery(input))
            return (false, null);

        var days = ExtractExpiringDays(input);
        var result = await graph.GetAppRegistrationsWithSecretsExpiringWithinDaysAsync(
            days, cancellationToken: cancellationToken);

        return (true, FormatExpiringAppSecrets(result, days));
    }

    private static bool LooksLikeAppRegistrationExpiringSecretQuery(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var hasAppRegistration =
            input.Contains("app registration", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("app registrations", StringComparison.OrdinalIgnoreCase);

        var hasExpiring =
            input.Contains("expir", StringComparison.OrdinalIgnoreCase);

        var hasSecret =
            input.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            input.Contains("credential", StringComparison.OrdinalIgnoreCase);

        return hasAppRegistration && hasExpiring && hasSecret;
    }

    private static int ExtractExpiringDays(string input)
    {
        var match = ExpiringAppSecretDaysRegex.Match(input);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var days))
            return CredentialAnalyzer.ParseExpiringDays(days.ToString(), defaultDays: 5);

        return 5;
    }

    private static string FormatExpiringAppSecrets(
        CountResultDto<ApplicationRegistrationCredentialAuditDto> result,
        int days)
    {
        if (result.Count == 0)
            return $"There are no app registrations whose client secret expires in the next {days} days.";

        var sb = new StringBuilder();
        sb.AppendLine(
            $"There {(result.Count == 1 ? "is" : "are")} {result.Count} app registration(s) whose client secret expires in the next {days} days:");
        var index = 1;
        foreach (var app in result.Items)
        {
            var earliest = app.ExpiringSecrets.MinBy(s => s.EndDateTime);
            var expiryText = earliest?.EndDateTime?.ToString("yyyy-MM-dd") ?? "unknown";
            sb.AppendLine(
                $"{index}. {app.DisplayName} (App ID: {app.AppId}) — earliest expiry {expiryText}, in {app.DaysUntilExpiry} day(s).");
            index++;
        }

        if (result.Items.Count < result.Count)
            sb.AppendLine($"(Showing first {result.Items.Count} of {result.Count}.)");

        return sb.ToString().TrimEnd();
    }
}
