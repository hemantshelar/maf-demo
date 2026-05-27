using Microsoft.Graph.Models;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

public static class AppRegistrationSecretQueryMatcher
{
    public static bool Matches(
        string displayName,
        IReadOnlyList<CredentialSummaryDto> secrets,
        AppRegistrationSecretQuery query,
        DateTimeOffset utcNow)
    {
        if (!string.IsNullOrWhiteSpace(query.DisplayName) &&
            !displayName.Equals(query.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var total = secrets.Count;
        var active = secrets.Count(CredentialAnalyzer.IsActiveSecret);
        var expired = secrets.Count(s => s.IsExpired);

        if (query.TotalSecretsEquals is int exactTotal && total != exactTotal)
            return false;

        if (query.MinTotalSecrets is int minTotal && total < minTotal)
            return false;
        if (query.MaxTotalSecrets is int maxTotal && total > maxTotal)
            return false;
        if (query.MinActiveSecrets is int minActive && active < minActive)
            return false;
        if (query.MaxActiveSecrets is int maxActive && active > maxActive)
            return false;
        if (query.MinExpiredSecrets is int minExpired && expired < minExpired)
            return false;
        if (query.MaxExpiredSecrets is int maxExpired && expired > maxExpired)
            return false;

        if (query.ExpiringWithinDays is int days)
        {
            if (days <= 0)
            {
                if (expired < 1)
                    return false;
            }
            else if (!CredentialAnalyzer.GetExpiringWithinDays(secrets, days, utcNow).Any())
            {
                return false;
            }
        }

        return true;
    }

    public static ApplicationRegistrationSecretCountDto ToResult(
        Application app,
        IReadOnlyList<CredentialSummaryDto> secrets,
        AppRegistrationSecretQuery query,
        DateTimeOffset utcNow)
    {
        var active = secrets.Where(CredentialAnalyzer.IsActiveSecret).ToList();
        var expired = secrets.Where(s => s.IsExpired).ToList();
        var expiringInWindow = query.ExpiringWithinDays is int days and > 0
            ? CredentialAnalyzer.GetExpiringWithinDays(secrets, days, utcNow).ToList()
            : [];

        return new ApplicationRegistrationSecretCountDto
        {
            ApplicationId = app.Id ?? string.Empty,
            AppId = app.AppId ?? string.Empty,
            DisplayName = app.DisplayName ?? string.Empty,
            TotalSecrets = secrets.Count,
            ActiveSecrets = active.Count,
            ExpiredSecrets = expired.Count,
            ExpiringWithinWindow = expiringInWindow.Count,
            SoonestDaysUntilExpiry = active
                .Where(s => s.DaysUntilExpiry.HasValue)
                .Select(s => s.DaysUntilExpiry)
                .Min(),
            Secrets = query.IncludeCredentialDetails ? secrets : [],
            ActiveSecretsList = active,
            ExpiredSecretsList = expired,
            ExpiringSecretsList = expiringInWindow
        };
    }
}
