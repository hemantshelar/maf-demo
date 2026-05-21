using Microsoft.Kiota.Abstractions;

namespace EntraSpGovernance.Core.Graph;

internal static class GraphRetryHelper
{
    private const int MaxRetries = 5;

    public static async Task<T> ExecuteWithRetryAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                return await action(cancellationToken);
            }
            catch (ApiException ex) when (ex.ResponseStatusCode == 429 && attempt < MaxRetries - 1)
            {
                var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));
                if (ex.ResponseHeaders?.TryGetValue("Retry-After", out var values) == true &&
                    int.TryParse(values.FirstOrDefault(), out var seconds))
                {
                    delay = TimeSpan.FromSeconds(seconds);
                }

                await Task.Delay(delay, cancellationToken);
            }
        }

        return await action(cancellationToken);
    }
}
