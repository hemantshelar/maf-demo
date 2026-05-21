using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

public static class ManifestTagParser
{
    /// <summary>
    /// True when application.tags has at least one non-whitespace entry (Graph null or [] is false).
    /// </summary>
    public static bool HasManifestTags(IEnumerable<string>? tags) =>
        tags?.Any(t => !string.IsNullOrWhiteSpace(t)) == true;

    public static Dictionary<string, string> ParseAttributes(IEnumerable<string>? tags)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (tags is null)
            return attributes;

        foreach (var tag in tags)
        {
            if (TryParseKeyValue(tag, out var key, out var value))
                attributes[key] = value;
        }

        return attributes;
    }

    public static bool TryParseKeyValue(string tag, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        if (string.IsNullOrWhiteSpace(tag))
            return false;

        var colonIndex = tag.IndexOf(':');
        if (colonIndex <= 0)
            return false;

        key = tag[..colonIndex].Trim();
        value = tag[(colonIndex + 1)..].Trim();
        return !string.IsNullOrEmpty(key);
    }

    public static bool MatchesAttribute(
        string tag,
        string attributeKey,
        string searchValue,
        ManifestAttributeMatchMode mode,
        out string? matchedValueSegment)
    {
        matchedValueSegment = null;

        if (!TryParseKeyValue(tag, out var key, out var value))
            return false;

        if (!key.Equals(attributeKey.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        return ValueMatches(value, searchValue, mode, out matchedValueSegment);
    }

    public static IEnumerable<string> EnumerateValueTokens(string valuePart)
    {
        if (string.IsNullOrWhiteSpace(valuePart))
            yield break;

        foreach (var part in valuePart.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return part;
    }

    public static bool ValueMatches(
        string valuePart,
        string searchValue,
        ManifestAttributeMatchMode mode,
        out string? matchedSegment)
    {
        matchedSegment = null;
        if (string.IsNullOrWhiteSpace(searchValue))
            return false;

        var tokens = EnumerateValueTokens(valuePart).ToList();
        if (tokens.Count == 0)
            tokens.Add(valuePart.Trim());

        if (mode == ManifestAttributeMatchMode.StartsWith &&
            valuePart.StartsWith(searchValue, StringComparison.OrdinalIgnoreCase))
        {
            matchedSegment = valuePart;
            return true;
        }

        foreach (var token in tokens)
        {
            if (TokenMatches(token, searchValue, mode))
            {
                matchedSegment = token;
                return true;
            }
        }

        if (mode == ManifestAttributeMatchMode.Contains &&
            valuePart.Contains(searchValue, StringComparison.OrdinalIgnoreCase))
        {
            matchedSegment = valuePart;
            return true;
        }

        return false;
    }

    private static bool TokenMatches(string token, string searchValue, ManifestAttributeMatchMode mode) =>
        mode switch
        {
            ManifestAttributeMatchMode.Exact =>
                token.Equals(searchValue, StringComparison.OrdinalIgnoreCase),
            ManifestAttributeMatchMode.StartsWith =>
                token.StartsWith(searchValue, StringComparison.OrdinalIgnoreCase),
            ManifestAttributeMatchMode.Contains =>
                token.Contains(searchValue, StringComparison.OrdinalIgnoreCase),
            _ => false
        };

    public static ManifestAttributeMatchMode ParseMatchMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
            return ManifestAttributeMatchMode.Exact;

        return mode.Trim().ToLowerInvariant() switch
        {
            "contains" => ManifestAttributeMatchMode.Contains,
            "startswith" or "starts_with" or "starts" => ManifestAttributeMatchMode.StartsWith,
            "exact" => ManifestAttributeMatchMode.Exact,
            _ => Enum.TryParse<ManifestAttributeMatchMode>(mode, ignoreCase: true, out var parsed)
                ? parsed
                : ManifestAttributeMatchMode.Exact
        };
    }
}
