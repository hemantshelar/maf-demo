using Microsoft.Graph.Models;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

public static class CredentialAnalyzer
{
    public const int DefaultAuditLimit = 100;
    public const int MaxLimit = 500;
    public const int MaxExpiringWithinDays = 3650;

    public static int NormalizeLimit(int? limit, int defaultLimit = DefaultAuditLimit) =>
        limit is null or <= 0
            ? defaultLimit
            : Math.Min(limit.Value, MaxLimit);

    public static int NormalizeExpiringDays(int days)
    {
        if (days <= 0)
            throw new ArgumentOutOfRangeException(nameof(days), "days must be positive.");
        if (days > MaxExpiringWithinDays)
            throw new ArgumentOutOfRangeException(
                nameof(days),
                $"days must be at most {MaxExpiringWithinDays} (about ten years).");
        return days;
    }

    public static int ParseExpiringDays(string? days, int defaultDays = 5)
    {
        if (string.IsNullOrWhiteSpace(days))
            return NormalizeExpiringDays(defaultDays);

        var trimmed = days.Trim();
        if (int.TryParse(trimmed, out var parsed))
            return NormalizeExpiringDays(parsed);

        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        if (digits.Length > 0 && int.TryParse(digits, out parsed))
            return NormalizeExpiringDays(parsed);

        return NormalizeExpiringDays(defaultDays);
    }

    public static IEnumerable<CredentialSummaryDto> FromPasswordCredentials(
        IEnumerable<PasswordCredential>? credentials,
        string source,
        DateTimeOffset utcNow)
    {
        if (credentials is null)
            yield break;

        foreach (var cred in credentials)
        {
            yield return MapPassword(cred, source, utcNow);
        }
    }

    public static IEnumerable<CredentialSummaryDto> FromKeyCredentials(
        IEnumerable<KeyCredential>? credentials,
        string source,
        DateTimeOffset utcNow,
        bool includeExpiredCerts = true)
    {
        if (credentials is null)
            yield break;

        foreach (var cred in credentials)
        {
            var mapped = MapKey(cred, source, utcNow);
            if (!includeExpiredCerts && mapped.IsExpired)
                continue;
            yield return mapped;
        }
    }

    public static bool IsActiveSecret(CredentialSummaryDto cred) =>
        !cred.EndDateUnknown && cred.IsActive && !cred.IsExpired;

    public static bool HasAnyActiveSecret(IEnumerable<CredentialSummaryDto> secrets) =>
        secrets.Any(IsActiveSecret);

    public static bool AllSecretsExpired(IEnumerable<CredentialSummaryDto> secrets)
    {
        var list = secrets.Where(s => !s.EndDateUnknown).ToList();
        return list.Count > 0 && list.All(s => s.IsExpired);
    }

    public static IEnumerable<CredentialSummaryDto> GetExpired(
        IEnumerable<CredentialSummaryDto> secrets) =>
        secrets.Where(s => s.IsExpired);

    public static IEnumerable<CredentialSummaryDto> GetExpiringWithinDays(
        IEnumerable<CredentialSummaryDto> secrets,
        int days,
        DateTimeOffset utcNow)
    {
        var end = utcNow.AddDays(days);
        return secrets.Where(s =>
            s.EndDateTime.HasValue &&
            s.EndDateTime > utcNow &&
            s.EndDateTime <= end);
    }

    public static CredentialSummaryDto MapPassword(
        PasswordCredential cred,
        string source,
        DateTimeOffset utcNow)
    {
        var end = cred.EndDateTime;
        var unknown = !end.HasValue;
        var expired = end.HasValue && end.Value < utcNow;
        var active = end.HasValue && end.Value > utcNow;
        int? daysUntil = end.HasValue
            ? (int)Math.Ceiling((end.Value - utcNow).TotalDays)
            : null;

        return new CredentialSummaryDto
        {
            Source = source,
            DisplayName = cred.DisplayName ?? string.Empty,
            KeyId = cred.KeyId?.ToString(),
            StartDateTime = cred.StartDateTime,
            EndDateTime = end,
            EndDateUnknown = unknown,
            IsExpired = expired,
            IsActive = active,
            DaysUntilExpiry = daysUntil
        };
    }

    public static CredentialSummaryDto MapKey(
        KeyCredential cred,
        string source,
        DateTimeOffset utcNow)
    {
        var end = cred.EndDateTime;
        var unknown = !end.HasValue;
        var expired = end.HasValue && end.Value < utcNow;
        var active = end.HasValue && end.Value > utcNow;

        return new CredentialSummaryDto
        {
            Source = source,
            DisplayName = cred.DisplayName ?? cred.Type?.ToString() ?? "certificate",
            KeyId = cred.KeyId?.ToString(),
            StartDateTime = cred.StartDateTime,
            EndDateTime = end,
            EndDateUnknown = unknown,
            IsExpired = expired,
            IsActive = active,
            DaysUntilExpiry = end.HasValue
                ? (int)Math.Ceiling((end.Value - utcNow).TotalDays)
                : null
        };
    }
}
