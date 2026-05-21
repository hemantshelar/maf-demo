using Microsoft.Graph.Models;
using EntraSpGovernance.Core.Graph;

namespace EntraSpGovernance.Core.Tests;

public class CredentialAnalyzerTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ActiveSecret_HasEndDateInFuture()
    {
        var cred = new PasswordCredential
        {
            DisplayName = "secret1",
            EndDateTime = Now.AddDays(30)
        };

        var mapped = CredentialAnalyzer.MapPassword(cred, "sp", Now);
        Assert.True(mapped.IsActive);
        Assert.False(mapped.IsExpired);
        Assert.False(mapped.EndDateUnknown);
    }

    [Fact]
    public void ExpiredSecret_EndDateInPast()
    {
        var cred = new PasswordCredential
        {
            DisplayName = "secret1",
            EndDateTime = Now.AddDays(-1)
        };

        var mapped = CredentialAnalyzer.MapPassword(cred, "sp", Now);
        Assert.False(mapped.IsActive);
        Assert.True(mapped.IsExpired);
    }

    [Fact]
    public void UnknownEndDate_NotActive()
    {
        var cred = new PasswordCredential { DisplayName = "secret1", EndDateTime = null };
        var mapped = CredentialAnalyzer.MapPassword(cred, "sp", Now);
        Assert.True(mapped.EndDateUnknown);
        Assert.False(CredentialAnalyzer.IsActiveSecret(mapped));
    }

    [Fact]
    public void AllSecretsExpired_WhenEveryKnownSecretExpired()
    {
        var secrets = new[]
        {
            CredentialAnalyzer.MapPassword(new PasswordCredential { EndDateTime = Now.AddDays(-2) }, "sp", Now),
            CredentialAnalyzer.MapPassword(new PasswordCredential { EndDateTime = Now.AddDays(-10) }, "sp", Now)
        };

        Assert.True(CredentialAnalyzer.AllSecretsExpired(secrets));
        Assert.False(CredentialAnalyzer.HasAnyActiveSecret(secrets));
    }

    [Fact]
    public void ExpiringWithinDays_IncludesOnlyWindow()
    {
        var secrets = new[]
        {
            CredentialAnalyzer.MapPassword(new PasswordCredential { EndDateTime = Now.AddHours(12) }, "sp", Now),
            CredentialAnalyzer.MapPassword(new PasswordCredential { EndDateTime = Now.AddDays(5) }, "sp", Now),
            CredentialAnalyzer.MapPassword(new PasswordCredential { EndDateTime = Now.AddDays(-1) }, "sp", Now)
        };

        var expiring = CredentialAnalyzer.GetExpiringWithinDays(secrets, 1, Now).ToList();
        Assert.Single(expiring);

        var withinFiveDays = CredentialAnalyzer.GetExpiringWithinDays(secrets, 5, Now).ToList();
        Assert.Equal(2, withinFiveDays.Count);
    }

    [Fact]
    public void NormalizeExpiringDays_RejectsOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CredentialAnalyzer.NormalizeExpiringDays(0));
        Assert.Equal(5, CredentialAnalyzer.NormalizeExpiringDays(5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CredentialAnalyzer.NormalizeExpiringDays(CredentialAnalyzer.MaxExpiringWithinDays + 1));
    }

    [Fact]
    public void NormalizeLimit_CapsAt500()
    {
        Assert.Equal(500, CredentialAnalyzer.NormalizeLimit(1000));
        Assert.Equal(100, CredentialAnalyzer.NormalizeLimit(null));
    }
}
