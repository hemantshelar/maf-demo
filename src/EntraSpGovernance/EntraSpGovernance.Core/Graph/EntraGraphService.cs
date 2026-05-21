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
        days = CredentialAnalyzer.NormalizeExpiringDays(days);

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

    public async Task<CountResultDto<ApplicationRegistrationCredentialAuditDto>>
        GetAppRegistrationsWithSecretsExpiringWithinDaysAsync(
        int days,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        days = CredentialAnalyzer.NormalizeExpiringDays(days);

        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var count = 0;
        var items = new List<ApplicationRegistrationCredentialAuditDto>();

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
        {
            if (string.IsNullOrEmpty(app.Id))
                continue;

            var full = await GetApplicationByObjectIdAsync(app.Id, cancellationToken);
            var secrets = CredentialAnalyzer
                .FromPasswordCredentials(full?.PasswordCredentials, "application", utcNow)
                .ToList();
            var expiring = CredentialAnalyzer.GetExpiringWithinDays(secrets, days, utcNow).ToList();
            if (expiring.Count == 0)
                continue;

            count++;
            if (items.Count < cap)
            {
                items.Add(new ApplicationRegistrationCredentialAuditDto
                {
                    ApplicationId = app.Id ?? string.Empty,
                    AppId = app.AppId ?? string.Empty,
                    DisplayName = app.DisplayName ?? string.Empty,
                    ExpiringSecrets = expiring,
                    DaysUntilExpiry = expiring.Min(e => e.DaysUntilExpiry)
                });
            }
        }

        return new CountResultDto<ApplicationRegistrationCredentialAuditDto>
        {
            Count = count,
            Items = items
        };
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

    public async Task<IReadOnlyList<ManifestTagMatchDto>> GetAppRegistrationsByManifestAttributeAsync(
        string attributeKey,
        string value,
        ManifestAttributeMatchMode matchMode = ManifestAttributeMatchMode.Exact,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(attributeKey))
            throw new ArgumentException("attributeKey is required.", nameof(attributeKey));
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("value is required.", nameof(value));

        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var spByAppId = await LoadServicePrincipalsByAppIdAsync(cancellationToken);
        var tagPrefix = $"{attributeKey.Trim()}:";
        var results = new List<ManifestTagMatchDto>();

        await foreach (var app in StreamApplicationsAsync(tagPrefix, cancellationToken))
        {
            if (results.Count >= cap)
                break;

            var tags = app.Tags ?? [];
            string? matchedSegment = null;
            var matched = false;

            foreach (var tag in tags)
            {
                if (ManifestTagParser.MatchesAttribute(tag, attributeKey, value, matchMode, out matchedSegment))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched)
                continue;

            spByAppId.TryGetValue(app.AppId ?? string.Empty, out var sp);
            results.Add(new ManifestTagMatchDto
            {
                ApplicationId = app.Id ?? string.Empty,
                AppId = app.AppId ?? string.Empty,
                ApplicationDisplayName = app.DisplayName ?? string.Empty,
                Tags = tags,
                ServicePrincipalId = sp?.Id,
                ServicePrincipalDisplayName = sp?.DisplayName,
                MatchedAttributeKey = attributeKey.Trim(),
                MatchedAttributeValue = matchedSegment
            });
        }

        return results;
    }

    public async Task<ApplicationManifestAttributesDto?> GetAppRegistrationManifestAttributesAsync(
        string? displayName = null,
        string? appId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(appId))
            throw new ArgumentException("displayName or appId is required.");

        Application? app;
        if (!string.IsNullOrWhiteSpace(appId))
        {
            app = await GetApplicationByAppIdAsync(appId, cancellationToken);
        }
        else
        {
            var response = await GraphRetryHelper.ExecuteWithRetryAsync(
                ct => _graph.Applications.GetAsync(req =>
                {
                    req.QueryParameters.Filter = $"displayName eq '{EscapeOData(displayName!)}'";
                    req.QueryParameters.Select = ["id", "appId", "displayName", "tags"];
                    req.QueryParameters.Top = 2;
                }, ct),
                cancellationToken);

            var matches = response?.Value ?? [];
            if (matches.Count == 0)
                return null;
            if (matches.Count > 1)
                throw new InvalidOperationException(
                    $"Multiple app registrations named '{displayName}'. Use appId to disambiguate.");

            app = matches[0];
        }

        if (app is null)
            return null;

        var rawTags = app.Tags ?? [];
        return new ApplicationManifestAttributesDto
        {
            ApplicationId = app.Id ?? string.Empty,
            AppId = app.AppId ?? string.Empty,
            DisplayName = app.DisplayName ?? string.Empty,
            RawTags = rawTags,
            Attributes = ManifestTagParser.ParseAttributes(rawTags)
        };
    }

    public async Task<IReadOnlyList<string>> ListManifestAttributeKeysAsync(
        CancellationToken cancellationToken = default)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
        {
            foreach (var tag in app.Tags ?? [])
            {
                if (ManifestTagParser.TryParseKeyValue(tag, out var key, out _))
                    keys.Add(key);
            }
        }

        return keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<string>> ListManifestAttributeValuesAsync(
        string attributeKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(attributeKey))
            throw new ArgumentException("attributeKey is required.", nameof(attributeKey));

        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
        {
            foreach (var tag in app.Tags ?? [])
            {
                if (!ManifestTagParser.TryParseKeyValue(tag, out var key, out var valuePart))
                    continue;
                if (!key.Equals(attributeKey.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var token in ManifestTagParser.EnumerateValueTokens(valuePart))
                    values.Add(token);
            }
        }

        return values.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<CountResultDto<ApplicationRegistrationDto>> GetAppRegistrationsWithoutManifestTagsAsync(
        bool includeList = true,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var listCap = CredentialAnalyzer.NormalizeLimit(limit);
        var count = 0;
        var items = new List<ApplicationRegistrationDto>();

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
        {
            if (ManifestTagParser.HasManifestTags(app.Tags))
                continue;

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

    public async Task<CountResultDto<ApplicationRegistrationDto>> CountApplicationRegistrationsAsync(
        bool includeList = true,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var listCap = CredentialAnalyzer.NormalizeLimit(limit, defaultLimit: 500);
        var count = 0;
        var items = new List<ApplicationRegistrationDto>();

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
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

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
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
        string? tagKeyPrefix = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.Applications.GetAsync(req =>
            {
                if (!string.IsNullOrWhiteSpace(tagKeyPrefix))
                    req.QueryParameters.Filter = $"tags/any(t: startswith(t, '{EscapeOData(tagKeyPrefix)}'))";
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

    private Task<Application?> GetApplicationByObjectIdAsync(
        string applicationObjectId,
        CancellationToken cancellationToken) =>
        GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.Applications[applicationObjectId].GetAsync(req =>
            {
                req.QueryParameters.Select = ["id", "appId", "displayName", "passwordCredentials", "tags"];
            }, ct),
            cancellationToken);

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

        var app = response?.Value?.FirstOrDefault();
        if (app?.Id is not null)
            return await GetApplicationByObjectIdAsync(app.Id, cancellationToken);

        return app;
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
