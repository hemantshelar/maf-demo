using EntraSpGovernance.Core.Chat;
using EntraSpGovernance.Core.Graph;

namespace EntraSpGovernance.Core.Tests;

public class ChatQueryRouterTests
{
    [Theory]
    [InlineData("are there any app registration whose password is expring in next 1000 days", 1000)]
    [InlineData("app registrations secret expiring in next 365 days", 365)]
    [InlineData("app registrations secret expiring in next 5 days", 5)]
    public void ExtractExpiringDays_ParsesDayCount(string input, int expected)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            input,
            @"(?:next\s+)?(\d{1,4})\s*(?:dya|days|day)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.True(match.Success);
        Assert.Equal(expected, CredentialAnalyzer.ParseExpiringDays(match.Groups[1].Value));
    }

    [Fact]
    public void ParseExpiringDays_AcceptsNumericStrings()
    {
        Assert.Equal(365, CredentialAnalyzer.ParseExpiringDays("365"));
        Assert.Equal(1000, CredentialAnalyzer.ParseExpiringDays("1000"));
    }
}
