using Microsoft.Graph;
using Microsoft.Graph.Models;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

public sealed class EntraGraphService
{
    private readonly GraphServiceClient _graph;
    private readonly int _pageSize;

    public EntraGraphService(GraphServiceClient graph, int pageSize = 999)
    {
        _graph = graph;
        _pageSize = pageSize;
    }

    public async Task<IReadOnlyList<ServicePrincipalAuditDto>> GetExpiredSecretsAsync(
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var results = new List<ServicePrincipalAuditDto>();

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            var app = await GetApplicationByAppIdAsync(sp.AppId, cancellationToken);
            var secrets = CollectPasswordCredentials(sp, app, utcNow);
            var expired = CredentialAnalyzer.GetExpired(secrets).ToList();
            if (expired.Count == 0)
                continue;

            results.Add(new ServicePrincipalAuditDto
            {
                ServicePrincipalId = sp.Id ?? string.Empty,
                AppId = sp.AppId ?? string.Empty,
                DisplayName = sp.DisplayName ?? string.Empty,
                ExpiredSecrets = expired
            });

            if (results.Count >= cap)
                break;
        }

        return results;
    }

    public async Task<IReadOnlyList<ServicePrincipalAuditDto>> GetSecretsExpiringWithinDaysAsync(
        int days,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        if (days <= 0)
            throw new ArgumentOutOfRangeException(nameof(days), "days must be positive.");

        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var results = new List<ServicePrincipalAuditDto>();

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            var app = await GetApplicationByAppIdAsync(sp.AppId, cancellationToken);
            var secrets = CollectPasswordCredentials(sp, app, utcNow);
            var expiring = CredentialAnalyzer.GetExpiringWithinDays(secrets, days, utcNow).ToList();
            if (expiring.Count == 0)
                continue;

            results.Add(new ServicePrincipalAuditDto
            {
                ServicePrincipalId = sp.Id ?? string.Empty,
                AppId = sp.AppId ?? string.Empty,
                DisplayName = sp.DisplayName ?? string.Empty,
                ExpiringSecrets = expiring,
                DaysUntilExpiry = expiring.Min(e => e.DaysUntilExpiry)
            });

            if (results.Count >= cap)
                break;
        }

        return results;
    }

    public async Task<CountResultDto<ServicePrincipalAuditDto>> CountAllSecretsExpiredAsync(
        bool includeList = false,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var matches = new List<ServicePrincipalAuditDto>();

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            var app = await GetApplicationByAppIdAsync(sp.AppId, cancellationToken);
            var secrets = CollectPasswordCredentials(sp, app, utcNow).Where(s => !s.EndDateUnknown).ToList();
            if (secrets.Count == 0)
                continue;

            if (!CredentialAnalyzer.AllSecretsExpired(secrets))
                continue;

            matches.Add(new ServicePrincipalAuditDto
            {
                ServicePrincipalId = sp.Id ?? string.Empty,
                AppId = sp.AppId ?? string.Empty,
                DisplayName = sp.DisplayName ?? string.Empty,
                AllSecretsExpired = true,
                HasZeroActiveSecrets = true
            });
        }

        return new CountResultDto<ServicePrincipalAuditDto>
        {
            Count = matches.Count,
            Items = includeList ? matches.Take(cap).ToList() : []
        };
    }

    public async Task<IReadOnlyList<ServicePrincipalAuditDto>> GetZeroActiveSecretsAsync(
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var results = new List<ServicePrincipalAuditDto>();

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            var app = await GetApplicationByAppIdAsync(sp.AppId, cancellationToken);
            var secrets = CollectPasswordCredentials(sp, app, utcNow);
            if (CredentialAnalyzer.HasAnyActiveSecret(secrets))
                continue;

            results.Add(new ServicePrincipalAuditDto
            {
                ServicePrincipalId = sp.Id ?? string.Empty,
                AppId = sp.AppId ?? string.Empty,
                DisplayName = sp.DisplayName ?? string.Empty,
                HasZeroActiveSecrets = true,
                AllSecretsExpired = secrets.Any() && CredentialAnalyzer.AllSecretsExpired(secrets)
            });

            if (results.Count >= cap)
                break;
        }

        return results;
    }

    public async Task<IReadOnlyList<ServicePrincipalAuditDto>> GetServicePrincipalsWithCertificatesAsync(
        int? limit = null,
        bool includeExpiredCerts = true,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var results = new List<ServicePrincipalAuditDto>();

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            var certs = CredentialAnalyzer
                .FromKeyCredentials(sp.KeyCredentials, "servicePrincipal", utcNow, includeExpiredCerts)
                .ToList();
            if (certs.Count == 0)
                continue;

            results.Add(new ServicePrincipalAuditDto
            {
                ServicePrincipalId = sp.Id ?? string.Empty,
                AppId = sp.AppId ?? string.Empty,
                DisplayName = sp.DisplayName ?? string.Empty,
                Certificates = certs
            });

            if (results.Count >= cap)
                break;
        }

        return results;
    }

    public async Task<ServicePrincipalAuditDto?> GetServicePrincipalCredentialDetailAsync(
        string? servicePrincipalId = null,
        string? appId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(servicePrincipalId) && string.IsNullOrWhiteSpace(appId))
            throw new ArgumentException("servicePrincipalId or appId is required.");

        ServicePrincipal? sp = null;
        if (!string.IsNullOrWhiteSpace(servicePrincipalId))
        {
            sp = await GraphRetryHelper.ExecuteWithRetryAsync(
                ct => _graph.ServicePrincipals[servicePrincipalId].GetAsync(cancellationToken: ct),
                cancellationToken);
        }
        else
        {
            var response = await GraphRetryHelper.ExecuteWithRetryAsync(
                ct => _graph.ServicePrincipals.GetAsync(req =>
                {
                    req.QueryParameters.Filter = $"appId eq '{EscapeOData(appId!)}'";
                    req.QueryParameters.Top = 1;
                }, ct),
                cancellationToken);
            sp = response?.Value?.FirstOrDefault();
        }

        if (sp is null)
            return null;

        var utcNow = DateTimeOffset.UtcNow;
        var application = await GetApplicationByAppIdAsync(sp.AppId, cancellationToken);
        var secrets = CollectPasswordCredentials(sp, application, utcNow).ToList();
        var certs = CredentialAnalyzer.FromKeyCredentials(sp.KeyCredentials, "servicePrincipal", utcNow)
            .Concat(CredentialAnalyzer.FromKeyCredentials(application?.KeyCredentials, "application", utcNow))
            .ToList();

        return new ServicePrincipalAuditDto
        {
            ServicePrincipalId = sp.Id ?? string.Empty,
            AppId = sp.AppId ?? string.Empty,
            DisplayName = sp.DisplayName ?? string.Empty,
            ExpiredSecrets = CredentialAnalyzer.GetExpired(secrets).ToList(),
            ExpiringSecrets = secrets.Where(s => s.IsActive).ToList(),
            Certificates = certs,
            HasZeroActiveSecrets = !CredentialAnalyzer.HasAnyActiveSecret(secrets),
            AllSecretsExpired = secrets.Count > 0 && CredentialAnalyzer.AllSecretsExpired(secrets)
        };
    }

    public async Task<IReadOnlyList<ManifestTagMatchDto>> GetServicePrincipalsByManifestTagAsync(
        string tag,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tag))
            throw new ArgumentException("tag is required.", nameof(tag));

        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var spByAppId = await LoadServicePrincipalsByAppIdAsync(cancellationToken);
        var results = new List<ManifestTagMatchDto>();

        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.Applications.GetAsync(req =>
            {
                req.QueryParameters.Filter = $"tags/any(t: t eq '{EscapeOData(tag)}')";
                req.QueryParameters.Select = ["id", "appId", "displayName", "tags"];
                req.QueryParameters.Top = _pageSize;
            }, ct),
            cancellationToken);

        if (response?.Value is null)
            return results;

        var pageIterator = PageIterator<Application, ApplicationCollectionResponse>
            .CreatePageIterator(_graph, response, app =>
            {
                if (results.Count >= cap)
                    return false;

                spByAppId.TryGetValue(app.AppId ?? string.Empty, out var sp);
                results.Add(new ManifestTagMatchDto
                {
                    ApplicationId = app.Id ?? string.Empty,
                    AppId = app.AppId ?? string.Empty,
                    ApplicationDisplayName = app.DisplayName ?? string.Empty,
                    Tags = app.Tags ?? [],
                    ServicePrincipalId = sp?.Id,
                    ServicePrincipalDisplayName = sp?.DisplayName
                });
                return true;
            });

        await pageIterator.IterateAsync(cancellationToken);
        return results;
    }

    public async Task<CountResultDto<ApplicationRegistrationDto>> CountApplicationRegistrationsAsync(
        bool includeList = true,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var listCap = CredentialAnalyzer.NormalizeLimit(limit, defaultLimit: 500);
        var count = 0;
        var items = new List<ApplicationRegistrationDto>();

        await foreach (var app in StreamApplicationsAsync(cancellationToken))
        {
            count++;
            if (includeList && items.Count < listCap)
                items.Add(MapApplication(app));
        }

        return new CountResultDto<ApplicationRegistrationDto>
        {
            Count = count,
            Items = includeList ? items : []
        };
    }

    public async Task<IReadOnlyList<ApplicationRegistrationDto>> ListApplicationRegistrationsAsync(
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit, defaultLimit: 500);
        var results = new List<ApplicationRegistrationDto>();

        await foreach (var app in StreamApplicationsAsync(cancellationToken))
        {
            results.Add(MapApplication(app));
            if (results.Count >= cap)
                break;
        }

        return results;
    }

    public async Task<CountResultDto<ServicePrincipalAuditDto>> CountServicePrincipalsAsync(
        CancellationToken cancellationToken = default)
    {
        var count = 0;
        await foreach (var _ in StreamServicePrincipalsAsync(cancellationToken))
            count++;

        return new CountResultDto<ServicePrincipalAuditDto>
        {
            Count = count,
            Items = []
        };
    }

    public async Task<IReadOnlyList<OrphanAppDto>> GetOrphanServicePrincipalsAsync(
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var spAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            if (!string.IsNullOrEmpty(sp.AppId))
                spAppIds.Add(sp.AppId);
        }

        var orphans = new List<OrphanAppDto>();
        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.Applications.GetAsync(req =>
            {
                req.QueryParameters.Select = ["id", "appId", "displayName", "tags"];
                req.QueryParameters.Top = _pageSize;
            }, ct),
            cancellationToken);

        if (response?.Value is null)
            return orphans;

        var pageIterator = PageIterator<Application, ApplicationCollectionResponse>
            .CreatePageIterator(_graph, response, app =>
            {
                if (orphans.Count >= cap)
                    return false;

                var appId = app.AppId ?? string.Empty;
                if (string.IsNullOrEmpty(appId) || spAppIds.Contains(appId))
                    return true;

                orphans.Add(new OrphanAppDto
                {
                    ApplicationId = app.Id ?? string.Empty,
                    AppId = appId,
                    DisplayName = app.DisplayName ?? string.Empty,
                    Tags = app.Tags ?? []
                });
                return true;
            });

        await pageIterator.IterateAsync(cancellationToken);
        return orphans;
    }

    public async Task<IReadOnlyList<ServicePrincipalAuditDto>> SearchServicePrincipalsAsync(
        string? displayNameStartsWith = null,
        string? appId = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit, defaultLimit: 50);
        var results = new List<ServicePrincipalAuditDto>();

        string? filter = null;
        if (!string.IsNullOrWhiteSpace(appId))
            filter = $"appId eq '{EscapeOData(appId)}'";
        else if (!string.IsNullOrWhiteSpace(displayNameStartsWith))
            filter = $"startsWith(displayName,'{EscapeOData(displayNameStartsWith)}')";

        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.ServicePrincipals.GetAsync(req =>
            {
                if (filter is not null)
                    req.QueryParameters.Filter = filter;
                req.QueryParameters.Select = ["id", "appId", "displayName"];
                req.QueryParameters.Top = Math.Min(cap, _pageSize);
            }, ct),
            cancellationToken);

        foreach (var sp in response?.Value ?? [])
        {
            results.Add(new ServicePrincipalAuditDto
            {
                ServicePrincipalId = sp.Id ?? string.Empty,
                AppId = sp.AppId ?? string.Empty,
                DisplayName = sp.DisplayName ?? string.Empty
            });
            if (results.Count >= cap)
                break;
        }

        return results;
    }

    public async Task<AuditReportDto> RunFullAuditAsync(
        string? tagFilter = null,
        CancellationToken cancellationToken = default)
    {
        var expired = await GetExpiredSecretsAsync(cancellationToken: cancellationToken);
        var zero = await GetZeroActiveSecretsAsync(cancellationToken: cancellationToken);
        var certs = await GetServicePrincipalsWithCertificatesAsync(cancellationToken: cancellationToken);
        var orphans = await GetOrphanServicePrincipalsAsync(cancellationToken: cancellationToken);
        var allExpired = await CountAllSecretsExpiredAsync(includeList: true, cancellationToken: cancellationToken);

        IReadOnlyList<ManifestTagMatchDto> tagMatches = [];
        if (!string.IsNullOrWhiteSpace(tagFilter))
            tagMatches = await GetServicePrincipalsByManifestTagAsync(tagFilter, cancellationToken: cancellationToken);

        return new AuditReportDto
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            TagFilter = tagFilter,
            ExpiredSecrets = expired,
            ZeroActiveSecrets = zero,
            WithCertificates = certs,
            OrphanApplications = orphans,
            AllSecretsExpired = allExpired,
            ManifestTagMatches = tagMatches
        };
    }

    private async IAsyncEnumerable<Application> StreamApplicationsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.Applications.GetAsync(req =>
            {
                req.QueryParameters.Select = ["id", "appId", "displayName", "tags", "createdDateTime"];
                req.QueryParameters.Top = _pageSize;
            }, ct),
            cancellationToken);

        if (response?.Value is null)
            yield break;

        var queue = new Queue<Application>(response.Value);
        string? nextLink = response.OdataNextLink;

        while (queue.Count > 0 || nextLink is not null)
        {
            if (queue.Count == 0 && nextLink is not null)
            {
                var next = await GraphRetryHelper.ExecuteWithRetryAsync(
                    ct => _graph.Applications.WithUrl(nextLink).GetAsync(cancellationToken: ct),
                    cancellationToken);
                foreach (var app in next?.Value ?? [])
                    queue.Enqueue(app);
                nextLink = next?.OdataNextLink;
            }

            if (queue.Count == 0)
                yield break;

            yield return queue.Dequeue();
        }
    }

    private static ApplicationRegistrationDto MapApplication(Application app) =>
        new()
        {
            ApplicationId = app.Id ?? string.Empty,
            AppId = app.AppId ?? string.Empty,
            DisplayName = app.DisplayName ?? string.Empty,
            Tags = app.Tags ?? [],
            CreatedDateTime = app.CreatedDateTime
        };

    private async IAsyncEnumerable<ServicePrincipal> StreamServicePrincipalsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.ServicePrincipals.GetAsync(req =>
            {
                req.QueryParameters.Select =
                    ["id", "appId", "displayName", "passwordCredentials", "keyCredentials", "tags"];
                req.QueryParameters.Top = _pageSize;
            }, ct),
            cancellationToken);

        if (response?.Value is null)
            yield break;

        var queue = new Queue<ServicePrincipal>(response.Value);
        string? nextLink = response.OdataNextLink;

        while (queue.Count > 0 || nextLink is not null)
        {
            if (queue.Count == 0 && nextLink is not null)
            {
                var next = await GraphRetryHelper.ExecuteWithRetryAsync(
                    ct => _graph.ServicePrincipals.WithUrl(nextLink).GetAsync(cancellationToken: ct),
                    cancellationToken);
                foreach (var sp in next?.Value ?? [])
                    queue.Enqueue(sp);
                nextLink = next?.OdataNextLink;
            }

            if (queue.Count == 0)
                yield break;

            yield return queue.Dequeue();
        }
    }

    private async Task<Dictionary<string, ServicePrincipal>> LoadServicePrincipalsByAppIdAsync(
        CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, ServicePrincipal>(StringComparer.OrdinalIgnoreCase);
        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            if (!string.IsNullOrEmpty(sp.AppId) && !map.ContainsKey(sp.AppId))
                map[sp.AppId] = sp;
        }

        return map;
    }

    private async Task<Application?> GetApplicationByAppIdAsync(
        string? appId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return null;

        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.Applications.GetAsync(req =>
            {
                req.QueryParameters.Filter = $"appId eq '{EscapeOData(appId)}'";
                req.QueryParameters.Select = ["id", "appId", "displayName", "passwordCredentials", "keyCredentials", "tags"];
                req.QueryParameters.Top = 1;
            }, ct),
            cancellationToken);

        return response?.Value?.FirstOrDefault();
    }

    private static List<CredentialSummaryDto> CollectPasswordCredentials(
        ServicePrincipal sp,
        Application? app,
        DateTimeOffset utcNow)
    {
        return CredentialAnalyzer.FromPasswordCredentials(sp.PasswordCredentials, "servicePrincipal", utcNow)
            .Concat(CredentialAnalyzer.FromPasswordCredentials(app?.PasswordCredentials, "application", utcNow))
            .ToList();
    }

    private static string EscapeOData(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);
}
