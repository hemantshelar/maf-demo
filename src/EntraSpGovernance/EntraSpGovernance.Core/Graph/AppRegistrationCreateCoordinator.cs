using System.Collections.Concurrent;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Graph;

/// <summary>
/// Per-key lock and in-process result cache so duplicate LLM tool calls cannot create two Entra objects.
/// </summary>
public sealed class AppRegistrationCreateCoordinator
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, AppProvisioningResultDto> _results = new(StringComparer.OrdinalIgnoreCase);

    public static string KeyForDisplayName(string displayName) =>
        $"appreg:{displayName.Trim()}";

    public static string KeyForAppId(string appId) =>
        $"sp:{appId.Trim()}";

    public async Task<AppProvisioningResultDto> ExecuteOnceAsync(
        string scopeKey,
        Func<CancellationToken, Task<AppProvisioningResultDto>> operation,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(scopeKey))
            throw new ArgumentException("scopeKey is required.", nameof(scopeKey));

        if (TryGetIdempotentReplay(scopeKey, out var cached))
            return cached;

        var gate = _locks.GetOrAdd(scopeKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryGetIdempotentReplay(scopeKey, out cached))
                return cached;

            var result = await operation(cancellationToken).ConfigureAwait(false);
            if (result.Status is ProvisioningStatus.Created or ProvisioningStatus.SkippedExists)
                _results[scopeKey] = result;

            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    private bool TryGetIdempotentReplay(string scopeKey, out AppProvisioningResultDto result)
    {
        if (!_results.TryGetValue(scopeKey, out var prior))
        {
            result = null!;
            return false;
        }

        if (prior.Status is not (ProvisioningStatus.Created or ProvisioningStatus.SkippedExists))
        {
            result = null!;
            return false;
        }

        result = prior.Status == ProvisioningStatus.Created
            ? new AppProvisioningResultDto
            {
                Status = ProvisioningStatus.SkippedExists,
                DisplayName = prior.DisplayName,
                ApplicationId = prior.ApplicationId,
                AppId = prior.AppId,
                ServicePrincipalId = prior.ServicePrincipalId,
                Message = "Operation already completed in this session; returning existing result."
            }
            : prior;

        return true;
    }
}
