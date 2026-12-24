using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using Microsoft.Extensions.Logging;

namespace JobPilot.Infrastructure.Jobs;

public sealed class ResilientJobProvider(
    IJobProvider provider,
    IExternalRequestGate requestGate,
    IJobRetryDelay retryDelay,
    TimeProvider timeProvider,
    ILogger<ResilientJobProvider>? logger = null) : IJobProvider
{
    private const int MaximumAttempts = 3;
    public static readonly TimeSpan RetryTimeBudget = TimeSpan.FromSeconds(10);

    public IReadOnlyList<string> Boards => provider.Boards;

    public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
    {
        var spentOnDelay = TimeSpan.Zero;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var jobs = await requestGate.RunAsync(
                    token => provider.FetchAsync(board, token),
                    cancellationToken);
                logger?.LogInformation("Job provider attempt {Attempt} completed with category {Outcome}.", attempt, "success");
                return jobs;
            }
            catch (JobProviderException exception) when (exception.IsTransient && attempt < MaximumAttempts)
            {
                logger?.LogWarning("Job provider attempt {Attempt} failed with category {FailureCategory}.", attempt, "transient");
                var remaining = RetryTimeBudget - spentOnDelay;
                var started = timeProvider.GetTimestamp();
                if (remaining <= TimeSpan.Zero ||
                    !await retryDelay.WaitAsync(attempt, exception.RetryAfter, remaining, cancellationToken))
                    throw;
                spentOnDelay += timeProvider.GetElapsedTime(started);
            }
            catch (JobProviderException exception)
            {
                logger?.LogWarning("Job provider attempt {Attempt} failed with category {FailureCategory}.",
                    attempt, exception.IsTransient ? "transient" : "non-transient");
                throw;
            }
        }
    }
}
