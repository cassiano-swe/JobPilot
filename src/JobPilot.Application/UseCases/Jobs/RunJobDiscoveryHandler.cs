using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class RunJobDiscoveryHandler(IJobProvider provider, IJobRepository repository)
{
    public async Task<int> HandleAsync(Guid owner, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var board in provider.Boards)
        {
            var attempt = await repository.BeginDiscoveryAsync(owner, board, cancellationToken);
            if (attempt is null) continue;
            var jobs = await provider.FetchAsync(board, cancellationToken);
            await repository.ImportAsync(owner, board, attempt.Value, jobs, cancellationToken);
            count += jobs.Count;
        }
        return count;
    }
}
