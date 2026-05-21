using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Tests;

public class ManifestTagParserTests
{
    [Fact]
    public void TryParseKeyValue_ParsesFirstColon()
    {
        Assert.True(ManifestTagParser.TryParseKeyValue(
            "ApplicationOwner: hemant.shelar@gmail.com,hemant.shelar@datacom.com",
            out var key,
            out var value));
        Assert.Equal("ApplicationOwner", key);
        Assert.Equal("hemant.shelar@gmail.com,hemant.shelar@datacom.com", value);
    }

    [Fact]
    public void Exact_MatchesCommaSeparatedEmail()
    {
        var tag = "ApplicationOwner: hemant.shelar@gmail.com,hemant.shelar@datacom.com";
        Assert.True(ManifestTagParser.MatchesAttribute(
            tag, "ApplicationOwner", "hemant.shelar@gmail.com",
            ManifestAttributeMatchMode.Exact, out var matched));
        Assert.Equal("hemant.shelar@gmail.com", matched);
    }

    [Fact]
    public void Exact_DoesNotMatchPartialEmail()
    {
        var tag = "ApplicationOwner: hemant.shelar@gmail.com,hemant.shelar@datacom.com";
        Assert.False(ManifestTagParser.MatchesAttribute(
            tag, "ApplicationOwner", "hemant",
            ManifestAttributeMatchMode.Exact, out _));
    }

    [Fact]
    public void StartsWith_MatchesHemantInit()
    {
        var tag = "ApplicationOwner: hemant.shelar@gmail.com";
        Assert.True(ManifestTagParser.MatchesAttribute(
            tag, "ApplicationOwner", "hemant",
            ManifestAttributeMatchMode.StartsWith, out var matched));
        Assert.Equal("hemant.shelar@gmail.com", matched);
    }

    [Fact]
    public void Environment_Exact_DEV()
    {
        var tag = "Environment: DEV";
        Assert.True(ManifestTagParser.MatchesAttribute(
            tag, "Environment", "DEV",
            ManifestAttributeMatchMode.Exact, out _));
    }

    [Fact]
    public void WrongKey_DoesNotMatch()
    {
        Assert.False(ManifestTagParser.MatchesAttribute(
            "Environment: DEV", "ApplicationOwner", "DEV",
            ManifestAttributeMatchMode.Exact, out _));
    }

    [Fact]
    public void Contains_MatchesSubstring()
    {
        Assert.True(ManifestTagParser.MatchesAttribute(
            "BU: ApplicationSupport", "BU", "Support",
            ManifestAttributeMatchMode.Contains, out _));
    }

    [Fact]
    public void HasManifestTags_EmptyArrayIsFalse()
    {
        Assert.False(ManifestTagParser.HasManifestTags([]));
        Assert.False(ManifestTagParser.HasManifestTags(null));
        Assert.False(ManifestTagParser.HasManifestTags(["", "  "]));
    }

    [Fact]
    public void HasManifestTags_NonEmptyIsTrue()
    {
        Assert.True(ManifestTagParser.HasManifestTags(["Environment: DEV"]));
    }

    [Fact]
    public void ParseAttributes_ExtractsAllKeys()
    {
        var tags = new[]
        {
            "BU: ApplicationSupport",
            "Environment: DEV",
            "ApplicationSupport: support@xyz.com",
            "ApplicationOwner: hemant.shelar@gmail.com,hemant.shelar@datacom.com"
        };

        var attrs = ManifestTagParser.ParseAttributes(tags);
        Assert.Equal(4, attrs.Count);
        Assert.Equal("hemant.shelar@gmail.com,hemant.shelar@datacom.com", attrs["ApplicationOwner"]);
        Assert.Equal("DEV", attrs["Environment"]);
    }

    [Fact]
    public void ParseMatchMode_ParsesAliases()
    {
        Assert.Equal(ManifestAttributeMatchMode.StartsWith, ManifestTagParser.ParseMatchMode("startsWith"));
        Assert.Equal(ManifestAttributeMatchMode.Contains, ManifestTagParser.ParseMatchMode("contains"));
    }
}
