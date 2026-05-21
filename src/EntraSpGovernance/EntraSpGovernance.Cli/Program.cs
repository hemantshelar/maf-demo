using System.CommandLine;
using System.Reflection;
using Azure.Identity;
using EntraSpGovernance.Core.Audits;
using EntraSpGovernance.Core.Configuration;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Models;
using EntraSpGovernance.Core.Reporting;

var root = new RootCommand("Entra ID service principal governance audits");

var outputOption = new Option<string>("--output")
{
    Description = "Output directory for reports",
    DefaultValueFactory = _ => "./reports"
};

var checkOption = new Option<string?>("--check")
{
    Description = "Single check: expired-secrets, zero-secrets, certificates, tag, manifest-attribute, no-manifest-tags, orphan-sp, expiring, app-expiring, all-secrets-expired, app-registrations"
};

var attributeKeyOption = new Option<string?>("--attribute-key")
{
    Description = "Manifest attribute key for manifest-attribute check (e.g. ApplicationOwner)"
};

var valueOption = new Option<string?>("--value")
{
    Description = "Search value for manifest-attribute check"
};

var matchOption = new Option<string?>("--match")
{
    Description = "Match mode for manifest-attribute: exact, contains, startsWith (default exact)"
};

var tagOption = new Option<string?>("--tag")
{
    Description = "Manifest tag value for tag check or full audit filter"
};

var daysOption = new Option<int>("--days")
{
    Description = "Days ahead for expiring-secrets check",
    DefaultValueFactory = _ => 1
};

var csvOption = new Option<bool>("--csv")
{
    Description = "Also write CSV summary for full audit"
};

var failOption = new Option<bool>("--fail-on-findings")
{
    Description = "Exit code 1 if any findings"
};

var auditCommand = new Command("audit", "Run Entra SP governance audits");
auditCommand.Options.Add(outputOption);
auditCommand.Options.Add(checkOption);
auditCommand.Options.Add(tagOption);
auditCommand.Options.Add(attributeKeyOption);
auditCommand.Options.Add(valueOption);
auditCommand.Options.Add(matchOption);
auditCommand.Options.Add(daysOption);
auditCommand.Options.Add(csvOption);
auditCommand.Options.Add(failOption);

auditCommand.SetAction(async parseResult =>
{
    var output = parseResult.GetValue(outputOption);
    var check = parseResult.GetValue(checkOption);
    var tag = parseResult.GetValue(tagOption);
    var attributeKey = parseResult.GetValue(attributeKeyOption);
    var searchValue = parseResult.GetValue(valueOption);
    var match = parseResult.GetValue(matchOption);
    var days = parseResult.GetValue(daysOption);
    var csv = parseResult.GetValue(csvOption);
    var failOnFindings = parseResult.GetValue(failOption);

    try
    {
        var hostAssembly = Assembly.GetExecutingAssembly();
        var config = new GraphConfigurationProvider(hostAssembly);
        Console.WriteLine($"Using Graph config from: {config.ConfigSource}");
        var graph = await config.CreateGraphServiceClientAsync(validateToken: true);
        var service = new EntraGraphService(graph, config.GraphPageSize);

        var findings = 0;
        string? writtenPath = null;

        switch (check?.ToLowerInvariant())
        {
            case null:
            case "":
            case "full":
                var report = await service.RunFullAuditAsync(tag);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(report, output!, "audit");
                Console.WriteLine(AuditReportExporter.ToMarkdownSummary(report));
                if (csv)
                {
                    var csvPath = Path.Combine(output!, $"audit-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
                    await File.WriteAllTextAsync(csvPath, AuditReportExporter.ToCsvSummary(report));
                    Console.WriteLine($"CSV: {csvPath}");
                }

                findings = report.ExpiredSecrets.Count + report.ZeroActiveSecrets.Count +
                           report.OrphanApplications.Count;
                break;

            case "expired-secrets":
                var expired = await new ExpiredSecretsAudit(service).RunAsync();
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(expired, output!, "expired-secrets");
                findings = expired.Count;
                break;

            case "zero-secrets":
                var zero = await new ZeroActiveSecretsAudit(service).RunAsync();
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(zero, output!, "zero-secrets");
                findings = zero.Count;
                break;

            case "certificates":
                var certs = await new CertificateAudit(service).RunAsync();
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(certs, output!, "certificates");
                findings = certs.Count;
                break;

            case "tag":
                if (string.IsNullOrWhiteSpace(tag))
                {
                    Console.Error.WriteLine("--tag is required for tag check.");
                    Environment.ExitCode = 2;
                    return;
                }

                var tagged = await new ManifestTagAudit(service).RunAsync(tag);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(tagged, output!, "manifest-tag");
                findings = tagged.Count;
                break;

            case "manifest-attribute":
                if (string.IsNullOrWhiteSpace(attributeKey) || string.IsNullOrWhiteSpace(searchValue))
                {
                    Console.Error.WriteLine("--attribute-key and --value are required for manifest-attribute check.");
                    Environment.ExitCode = 2;
                    return;
                }

                var mode = ManifestTagParser.ParseMatchMode(match);
                var byAttr = await new ManifestAttributeAudit(service).RunAsync(
                    attributeKey, searchValue, mode);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(byAttr, output!, "manifest-attribute");
                Console.WriteLine($"Matches ({mode}): {byAttr.Count}");
                foreach (var m in byAttr)
                    Console.WriteLine($"  - {m.ApplicationDisplayName} ({m.AppId}) [{m.MatchedAttributeKey}={m.MatchedAttributeValue}]");
                findings = byAttr.Count;
                break;

            case "no-manifest-tags":
                var noTags = await new AppRegistrationsWithoutTagsAudit(service).RunAsync(includeList: true);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(noTags, output!, "no-manifest-tags");
                Console.WriteLine($"App registrations without manifest tags: {noTags.Count}");
                foreach (var app in noTags.Items)
                    Console.WriteLine($"  - {app.DisplayName} ({app.AppId})");
                findings = noTags.Count;
                break;

            case "orphan-sp":
                var orphans = await new OrphanAppWithoutSpAudit(service).RunAsync();
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(orphans, output!, "orphan-sp");
                findings = orphans.Count;
                break;

            case "expiring":
                var expiring = await service.GetSecretsExpiringWithinDaysAsync(days);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(expiring, output!, "expiring-secrets");
                findings = expiring.Count;
                break;

            case "app-expiring":
                var appExpiring = await new AppRegistrationsExpiringSecretsAudit(service).RunAsync(days);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(appExpiring, output!, "app-expiring-secrets");
                Console.WriteLine($"App registrations with secrets expiring within {days} day(s): {appExpiring.Count}");
                foreach (var app in appExpiring.Items)
                    Console.WriteLine($"  - {app.DisplayName} ({app.AppId}) expires in {app.DaysUntilExpiry} day(s)");
                findings = appExpiring.Count;
                break;

            case "all-secrets-expired":
                var allExpired = await service.CountAllSecretsExpiredAsync(includeList: true);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(allExpired, output!, "all-secrets-expired");
                findings = allExpired.Count;
                break;

            case "app-registrations":
                var appRegs = await service.CountApplicationRegistrationsAsync(includeList: true);
                writtenPath = await AuditReportExporter.WriteJsonReportAsync(appRegs, output!, "app-registrations");
                Console.WriteLine($"App registrations: {appRegs.Count}");
                foreach (var app in appRegs.Items)
                    Console.WriteLine($"  - {app.DisplayName} ({app.AppId})");
                findings = appRegs.Count;
                break;

            default:
                Console.Error.WriteLine($"Unknown check: {check}");
                Environment.ExitCode = 2;
                return;
        }

        if (writtenPath is not null)
            Console.WriteLine($"Report: {writtenPath}");

        if (failOnFindings && findings > 0)
            Environment.ExitCode = 1;
    }
    catch (Exception ex) when (ex is AuthenticationFailedException or InvalidOperationException)
    {
        Console.Error.WriteLine(GraphAuthValidator.BuildHelpMessage(ex));
        Environment.ExitCode = 1;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = 1;
    }
});

root.Subcommands.Add(auditCommand);
return root.Parse(args).Invoke();
