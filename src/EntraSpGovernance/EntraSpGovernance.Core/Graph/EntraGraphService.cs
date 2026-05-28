using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Models.ODataErrors;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

public sealed class EntraGraphService
{
    private readonly GraphServiceClient _graph;
    private readonly int _pageSize;
    private readonly AppRegistrationCreateCoordinator _createCoordinator = new();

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

    public async Task<CountResultDto<ApplicationRegistrationSecretCountDto>> QueryAppRegistrationCredentialsAsync(
        AppRegistrationSecretQuery query,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        query = AppRegistrationSecretQueryFactory.Normalize(query);
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var count = 0;
        var items = new List<ApplicationRegistrationSecretCountDto>();

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
        {
            if (string.IsNullOrEmpty(app.Id))
                continue;

            var full = await GetApplicationByObjectIdAsync(app.Id, cancellationToken);
            var application = full ?? app;
            var secrets = CredentialAnalyzer
                .FromPasswordCredentials(application.PasswordCredentials, "application", utcNow)
                .ToList();

            if (!AppRegistrationSecretQueryMatcher.Matches(
                    application.DisplayName ?? string.Empty,
                    secrets,
                    query,
                    utcNow))
            {
                continue;
            }

            count++;
            if (items.Count < cap)
            {
                items.Add(AppRegistrationSecretQueryMatcher.ToResult(application, secrets, query, utcNow));
            }
        }

        return new CountResultDto<ApplicationRegistrationSecretCountDto>
        {
            Count = count,
            Items = items
        };
    }

    public async Task<AppRegistrationSecretCountSummaryDto> SummarizeAppRegistrationSecretCountsAsync(
        CancellationToken cancellationToken = default)
    {
        var utcNow = DateTimeOffset.UtcNow;
        var histogram = new Dictionary<int, int>();
        var total = 0;

        await foreach (var app in StreamApplicationsAsync(cancellationToken: cancellationToken))
        {
            if (string.IsNullOrEmpty(app.Id))
                continue;

            var full = await GetApplicationByObjectIdAsync(app.Id, cancellationToken);
            var secretCount = CredentialAnalyzer
                .FromPasswordCredentials(full?.PasswordCredentials, "application", utcNow)
                .Count();

            total++;
            histogram[secretCount] = histogram.GetValueOrDefault(secretCount) + 1;
        }

        return new AppRegistrationSecretCountSummaryDto
        {
            TotalAppRegistrations = total,
            WithNoSecrets = histogram.GetValueOrDefault(0),
            WithExactlyOneSecret = histogram.GetValueOrDefault(1),
            WithExactlyTwoSecrets = histogram.GetValueOrDefault(2),
            WithThreeOrMoreSecrets = histogram.Where(kv => kv.Key >= 3).Sum(kv => kv.Value),
            CountByTotalSecrets = histogram
        };
    }

    public async Task<CountResultDto<ApplicationRegistrationCredentialAuditDto>> GetAppRegistrationsWithExpiredSecretsAsync(
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var result = await QueryAppRegistrationCredentialsAsync(
            new AppRegistrationSecretQuery { MinExpiredSecrets = 1, IncludeCredentialDetails = true },
            limit,
            cancellationToken);
        return MapToCredentialAuditResult(result, includeExpired: true, includeExpiring: false);
    }

    public async Task<CountResultDto<ApplicationRegistrationCredentialAuditDto>> GetAppRegistrationsWithSecretsExpiringWithinDaysAsync(
        int days,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        if (days <= 0)
            return await GetAppRegistrationsWithExpiredSecretsAsync(limit, cancellationToken);

        var result = await QueryAppRegistrationCredentialsAsync(
            new AppRegistrationSecretQuery
            {
                ExpiringWithinDays = CredentialAnalyzer.NormalizeExpiringDays(days),
                IncludeCredentialDetails = true
            },
            limit,
            cancellationToken);
        return MapToCredentialAuditResult(result, includeExpired: false, includeExpiring: true);
    }

    public async Task<CountResultDto<ApplicationRegistrationDto>> GetAppRegistrationsWithNoSecretsAsync(
        bool noActiveSecretsOnly = false,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = noActiveSecretsOnly
            ? new AppRegistrationSecretQuery { MaxActiveSecrets = 0, IncludeCredentialDetails = false }
            : new AppRegistrationSecretQuery { MaxTotalSecrets = 0, IncludeCredentialDetails = false };

        var result = await QueryAppRegistrationCredentialsAsync(query, limit, cancellationToken);
        return new CountResultDto<ApplicationRegistrationDto>
        {
            Count = result.Count,
            Items = result.Items.Select(i => new ApplicationRegistrationDto
            {
                ApplicationId = i.ApplicationId,
                AppId = i.AppId,
                DisplayName = i.DisplayName
            }).ToList()
        };
    }

    private static CountResultDto<ApplicationRegistrationCredentialAuditDto> MapToCredentialAuditResult(
        CountResultDto<ApplicationRegistrationSecretCountDto> source,
        bool includeExpired,
        bool includeExpiring)
    {
        var items = source.Items.Select(i => new ApplicationRegistrationCredentialAuditDto
        {
            ApplicationId = i.ApplicationId,
            AppId = i.AppId,
            DisplayName = i.DisplayName,
            ExpiredSecrets = includeExpired ? i.ExpiredSecretsList.ToList() : [],
            ExpiringSecrets = includeExpiring ? i.ExpiringSecretsList.ToList() : [],
            DaysUntilExpiry = i.SoonestDaysUntilExpiry
        }).ToList();

        return new CountResultDto<ApplicationRegistrationCredentialAuditDto>
        {
            Count = source.Count,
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
        CancellationToken cancellationToken = default)
    {
        var cap = CredentialAnalyzer.NormalizeLimit(limit);
        var utcNow = DateTimeOffset.UtcNow;
        var results = new List<ServicePrincipalAuditDto>();

        await foreach (var sp in StreamServicePrincipalsAsync(cancellationToken))
        {
            var certs = CredentialAnalyzer
                .FromKeyCredentials(sp.KeyCredentials, "servicePrincipal", utcNow)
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

    public async Task<ApplicationRegistrationDto?> FindAppRegistrationByDisplayNameAsync(
        string displayName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("displayName is required.", nameof(displayName));

        var manifest = await GetAppRegistrationManifestAttributesAsync(displayName, appId: null, cancellationToken);
        if (manifest is null)
            return null;

        return new ApplicationRegistrationDto
        {
            ApplicationId = manifest.ApplicationId,
            AppId = manifest.AppId,
            DisplayName = manifest.DisplayName,
            Tags = manifest.RawTags
        };
    }

    public Task<AppProvisioningResultDto> CreateAppRegistrationAsync(
        string displayName,
        IReadOnlyList<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("displayName is required.", nameof(displayName));

        return _createCoordinator.ExecuteOnceAsync(
            AppRegistrationCreateCoordinator.KeyForDisplayName(displayName),
            ct => CreateAppRegistrationCoreAsync(displayName, tags, ct),
            cancellationToken);
    }

    public async Task<AppProvisioningResultDto> CreateServicePrincipalForAppAsync(
        string? appId,
        string? displayName = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedAppId = await ResolveAppClientIdAsync(appId, displayName, cancellationToken);
        if (string.IsNullOrWhiteSpace(resolvedAppId))
        {
            return new AppProvisioningResultDto
            {
                Status = ProvisioningStatus.Error,
                DisplayName = displayName ?? string.Empty,
                Message =
                    "appId (client ID) is required. Pass the appId from create_app_registration, " +
                    "or pass displayName so the app can be resolved after create."
            };
        }

        return await _createCoordinator.ExecuteOnceAsync(
            AppRegistrationCreateCoordinator.KeyForAppId(resolvedAppId),
            ct => CreateServicePrincipalCoreAsync(resolvedAppId, ct),
            cancellationToken);
    }

    private async Task<AppProvisioningResultDto> CreateAppRegistrationCoreAsync(
        string displayName,
        IReadOnlyList<string>? tags,
        CancellationToken cancellationToken)
    {
        var existing = await FindAppRegistrationByDisplayNameAsync(displayName, cancellationToken);
        if (existing is not null)
        {
            var (_, existingAppId) = await EnsureApplicationIdsAsync(
                null, existing.DisplayName, cancellationToken);
            if (string.IsNullOrWhiteSpace(existingAppId))
                existingAppId = existing.AppId;

            return new AppProvisioningResultDto
            {
                Status = ProvisioningStatus.SkippedExists,
                DisplayName = existing.DisplayName,
                ApplicationId = existing.ApplicationId,
                AppId = existingAppId,
                Message = "App registration already exists."
            };
        }

        try
        {
            var application = new Application
            {
                DisplayName = displayName,
                Tags = tags?.ToList() ?? []
            };

            var created = await GraphRetryHelper.ExecuteWithRetryAsync(
                ct => _graph.Applications.PostAsync(application, cancellationToken: ct),
                cancellationToken);

            var (applicationId, clientAppId) = await EnsureApplicationIdsAsync(
                created, displayName, cancellationToken);

            if (string.IsNullOrWhiteSpace(clientAppId))
            {
                return new AppProvisioningResultDto
                {
                    Status = ProvisioningStatus.Error,
                    DisplayName = displayName,
                    ApplicationId = applicationId,
                    Message =
                        "App registration was created but appId (client ID) is not available yet. " +
                        "Call create_enterprise_app_for_registration with the same displayName to resolve appId, or retry shortly."
                };
            }

            return new AppProvisioningResultDto
            {
                Status = ProvisioningStatus.Created,
                DisplayName = created?.DisplayName ?? displayName,
                ApplicationId = applicationId,
                AppId = clientAppId,
                Message = "App registration created."
            };
        }
        catch (Exception ex)
        {
            return ToProvisioningError(displayName, ex);
        }
    }

    private async Task<AppProvisioningResultDto> CreateServicePrincipalCoreAsync(
        string appId,
        CancellationToken cancellationToken)
    {
        var existing = await FindServicePrincipalByAppIdAsync(appId, cancellationToken);
        if (existing is not null)
        {
            return new AppProvisioningResultDto
            {
                Status = ProvisioningStatus.SkippedExists,
                DisplayName = existing.DisplayName ?? string.Empty,
                AppId = appId,
                ServicePrincipalId = existing.Id ?? string.Empty,
                Message = "Enterprise application (service principal) already exists."
            };
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var sp = new ServicePrincipal { AppId = appId };
                var created = await GraphRetryHelper.ExecuteWithRetryAsync(
                    ct => _graph.ServicePrincipals.PostAsync(sp, cancellationToken: ct),
                    cancellationToken);

                return new AppProvisioningResultDto
                {
                    Status = ProvisioningStatus.Created,
                    DisplayName = created?.DisplayName ?? string.Empty,
                    AppId = appId,
                    ServicePrincipalId = created?.Id ?? string.Empty,
                    Message = "Enterprise application (service principal) created."
                };
            }
            catch (Exception ex) when (attempt == 0 && IsApplicationNotYetVisibleError(ex))
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken);
            }
            catch (Exception ex)
            {
                return ToProvisioningError(displayName: string.Empty, ex, appId);
            }
        }

        return ToProvisioningError(
            string.Empty,
            new InvalidOperationException("Service principal create failed after retry."),
            appId);
    }

    private static bool IsApplicationNotYetVisibleError(Exception ex)
    {
        var message = ex.Message;
        if (ex.InnerException is not null)
            message += " " + ex.InnerException.Message;

        return message.Contains("does not reference a valid application", StringComparison.OrdinalIgnoreCase)
            || message.Contains("No application found", StringComparison.OrdinalIgnoreCase);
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

    private async Task<string?> ResolveAppClientIdAsync(
        string? appId,
        string? displayName,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(appId))
            return appId.Trim();

        if (string.IsNullOrWhiteSpace(displayName))
            return null;

        var registration = await FindAppRegistrationByDisplayNameAsync(displayName, cancellationToken);
        return string.IsNullOrWhiteSpace(registration?.AppId) ? null : registration.AppId;
    }

    private async Task<(string ApplicationId, string AppId)> EnsureApplicationIdsAsync(
        Application? created,
        string displayName,
        CancellationToken cancellationToken)
    {
        var applicationId = created?.Id ?? string.Empty;
        var appId = created?.AppId ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(applicationId) && !string.IsNullOrWhiteSpace(appId))
            return (applicationId, appId);

        Application? hydrated = null;
        if (!string.IsNullOrWhiteSpace(applicationId))
            hydrated = await GetApplicationByObjectIdAsync(applicationId, cancellationToken);
        else if (!string.IsNullOrWhiteSpace(appId))
            hydrated = await GetApplicationByAppIdAsync(appId, cancellationToken);

        if (hydrated is not null)
        {
            applicationId = hydrated.Id ?? applicationId;
            appId = hydrated.AppId ?? appId;
        }

        if (string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(applicationId))
        {
            await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken);
            var retry = await GetApplicationByObjectIdAsync(applicationId, cancellationToken);
            if (retry is not null)
            {
                applicationId = retry.Id ?? applicationId;
                appId = retry.AppId ?? appId;
            }
        }

        if (!string.IsNullOrWhiteSpace(applicationId) && !string.IsNullOrWhiteSpace(appId))
            return (applicationId, appId);

        var found = await FindAppRegistrationByDisplayNameAsync(displayName, cancellationToken);
        if (found is not null)
            return (found.ApplicationId, found.AppId);

        return (applicationId, appId);
    }

    private async Task<ServicePrincipal?> FindServicePrincipalByAppIdAsync(
        string appId,
        CancellationToken cancellationToken)
    {
        var response = await GraphRetryHelper.ExecuteWithRetryAsync(
            ct => _graph.ServicePrincipals.GetAsync(req =>
            {
                req.QueryParameters.Filter = $"appId eq '{EscapeOData(appId)}'";
                req.QueryParameters.Select = ["id", "appId", "displayName"];
                req.QueryParameters.Top = 1;
            }, ct),
            cancellationToken);

        return response?.Value?.FirstOrDefault();
    }

    private static AppProvisioningResultDto ToProvisioningError(
        string displayName,
        Exception ex,
        string? appId = null)
    {
        var message = ex switch
        {
            ODataError odata => odata.Error?.Message ?? odata.Message ?? ex.Message,
            _ => ex.Message
        };

        return new AppProvisioningResultDto
        {
            Status = ProvisioningStatus.Error,
            DisplayName = displayName,
            AppId = appId ?? string.Empty,
            Message = message.Trim()
        };
    }

    private static string EscapeOData(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);
}
