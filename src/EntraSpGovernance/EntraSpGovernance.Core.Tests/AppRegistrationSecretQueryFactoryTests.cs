using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Tests;

public sealed class AppRegistrationSecretQueryFactoryTests
{
    [Fact]
    public void Normalize_ClearsMaxZeroWhenMinTotalIsPositive()
    {
        var raw = new AppRegistrationSecretQuery { MinTotalSecrets = 2, MaxTotalSecrets = 0 };
        var normalized = AppRegistrationSecretQueryFactory.Normalize(raw);

        Assert.Equal(2, normalized.MinTotalSecrets);
        Assert.Null(normalized.MaxTotalSecrets);
    }

    [Fact]
    public void Normalize_PreservesMaxZeroForNoSecretsQuery()
    {
        var raw = new AppRegistrationSecretQuery { MaxTotalSecrets = 0 };
        var normalized = AppRegistrationSecretQueryFactory.Normalize(raw);

        Assert.Equal(0, normalized.MaxTotalSecrets);
        Assert.Null(normalized.MinTotalSecrets);
    }

    [Fact]
    public void Matches_ExactlyTwoSecrets_TotalSecretsEquals()
    {
        var secrets = new[]
        {
            new CredentialSummaryDto { IsExpired = false, IsActive = true, EndDateUnknown = false },
            new CredentialSummaryDto { IsExpired = true, IsActive = false, EndDateUnknown = false }
        };
        var query = new AppRegistrationSecretQuery { TotalSecretsEquals = 2 };
        var now = DateTimeOffset.UtcNow;

        Assert.True(AppRegistrationSecretQueryMatcher.Matches("APP", secrets, query, now));
        Assert.False(AppRegistrationSecretQueryMatcher.Matches("APP", secrets.Take(1).ToList(), query, now));
    }
}
