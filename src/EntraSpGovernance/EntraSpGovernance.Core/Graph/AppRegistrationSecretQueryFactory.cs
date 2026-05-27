using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

public static class AppRegistrationSecretQueryFactory
{
    /// <summary>
    /// Fixes common tool-calling mistakes (e.g. maxTotalSecrets=0 when only a minimum was intended).
    /// </summary>
    public static AppRegistrationSecretQuery Normalize(AppRegistrationSecretQuery query) =>
        new()
        {
            DisplayName = query.DisplayName,
            TotalSecretsEquals = query.TotalSecretsEquals,
            MinTotalSecrets = query.MinTotalSecrets,
            MaxTotalSecrets = ClearConflictingMax(query.MinTotalSecrets, query.MaxTotalSecrets),
            MinActiveSecrets = query.MinActiveSecrets,
            MaxActiveSecrets = ClearConflictingMax(query.MinActiveSecrets, query.MaxActiveSecrets),
            MinExpiredSecrets = query.MinExpiredSecrets,
            MaxExpiredSecrets = ClearConflictingMax(query.MinExpiredSecrets, query.MaxExpiredSecrets),
            ExpiringWithinDays = query.ExpiringWithinDays,
            IncludeCredentialDetails = query.IncludeCredentialDetails
        };

    private static int? ClearConflictingMax(int? min, int? max) =>
        min is > 0 && max == 0 ? null : max;
}
