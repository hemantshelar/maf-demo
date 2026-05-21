using System.Text;
using System.Text.Json;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Reporting;

public static class AuditReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string ToJson<T>(T data) =>
        JsonSerializer.Serialize(data, JsonOptions);

    public static async Task<string> WriteJsonReportAsync<T>(
        T data,
        string outputDirectory,
        string prefix,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, $"{prefix}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(path, ToJson(data), cancellationToken);
        return path;
    }

    public static string ToCsvSummary(AuditReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Section,Count");
        sb.AppendLine($"ExpiredSecrets,{report.ExpiredSecrets.Count}");
        sb.AppendLine($"ZeroActiveSecrets,{report.ZeroActiveSecrets.Count}");
        sb.AppendLine($"WithCertificates,{report.WithCertificates.Count}");
        sb.AppendLine($"OrphanApplications,{report.OrphanApplications.Count}");
        sb.AppendLine($"AllSecretsExpired,{report.AllSecretsExpired?.Count ?? 0}");
        sb.AppendLine($"ManifestTagMatches,{report.ManifestTagMatches.Count}");
        return sb.ToString();
    }

    public static string ToMarkdownSummary(AuditReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Entra SP Governance Audit Summary");
        sb.AppendLine();
        sb.AppendLine($"Generated (UTC): {report.GeneratedAtUtc:O}");
        if (!string.IsNullOrWhiteSpace(report.TagFilter))
            sb.AppendLine($"Tag filter: `{report.TagFilter}`");
        sb.AppendLine();
        sb.AppendLine("| Section | Count |");
        sb.AppendLine("| --- | ---: |");
        sb.AppendLine($"| Expired secrets | {report.ExpiredSecrets.Count} |");
        sb.AppendLine($"| Zero active secrets | {report.ZeroActiveSecrets.Count} |");
        sb.AppendLine($"| With certificates | {report.WithCertificates.Count} |");
        sb.AppendLine($"| Orphan app registrations | {report.OrphanApplications.Count} |");
        sb.AppendLine($"| All secrets expired | {report.AllSecretsExpired?.Count ?? 0} |");
        sb.AppendLine($"| Manifest tag matches | {report.ManifestTagMatches.Count} |");
        return sb.ToString();
    }
}
