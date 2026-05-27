using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Tests;

public sealed class AppRegistrationSecretQueryMatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Matches_NoSecrets_MaxTotalZero()
    {
        var secrets = new List<CredentialSummaryDto>();
        var query = new AppRegistrationSecretQuery { MaxTotalSecrets = 0 };

        Assert.True(AppRegistrationSecretQueryMatcher.Matches("APP_A", secrets, query, Now));
    }

    [Fact]
    public void Matches_TwoOrMoreSecrets_MinTotalTwo()
    {
        var secrets = new List<CredentialSummaryDto>
        {
            ActiveSecret(30),
            ActiveSecret(60)
        };
        var query = new AppRegistrationSecretQuery { MinTotalSecrets = 2 };

        Assert.True(AppRegistrationSecretQueryMatcher.Matches("APP_A", secrets, query, Now));
        Assert.False(AppRegistrationSecretQueryMatcher.Matches("APP_A", [ActiveSecret(30)], query, Now));
    }

    [Fact]
    public void Matches_NoActiveSecrets_MaxActiveZero()
    {
        var secrets = new List<CredentialSummaryDto> { ExpiredSecret() };
        var query = new AppRegistrationSecretQuery { MaxActiveSecrets = 0 };

        Assert.True(AppRegistrationSecretQueryMatcher.Matches("APP_A", secrets, query, Now));
    }

    private static CredentialSummaryDto ActiveSecret(int daysUntilExpiry) =>
        new()
        {
            Source = "application",
            EndDateTime = Now.AddDays(daysUntilExpiry),
            IsExpired = false,
            IsActive = true,
            DaysUntilExpiry = daysUntilExpiry
        };

    private static CredentialSummaryDto ExpiredSecret() =>
        new()
        {
            Source = "application",
            EndDateTime = Now.AddDays(-5),
            IsExpired = true,
            IsActive = false,
            DaysUntilExpiry = -5
        };
}
