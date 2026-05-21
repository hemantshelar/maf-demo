using System.CommandLine;
using System.Reflection;
using Azure.Identity;
using EntraSpGovernance.Core.Audits;
using EntraSpGovernance.Core.Configuration;
using EntraSpGovernance.Core.Graph;
using EntraSpGovernance.Core.Reporting;

var root = new RootCommand("Entra ID service principal governance audits");

var outputOption = new Option<string>("--output")
{
    Description = "Output directory for reports",
    DefaultValueFactory = _ => "./reports"
};

var checkOption = new Option<string?>("--check")
{
    Description = "Single check: expired-secrets, zero-secrets, certificates, tag, orphan-sp, expiring, all-secrets-expired"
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
auditCommand.Options.Add(daysOption);
auditCommand.Options.Add(csvOption);
auditCommand.Options.Add(failOption);

auditCommand.SetAction(async parseResult =>
{
    var output = parseResult.GetValue(outputOption);
    var check = parseResult.GetValue(checkOption);
    var tag = parseResult.GetValue(tagOption);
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
