using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Application.UseCases.Jobs;

public sealed class RunJobDiscoveryHandler(IJobProvider provider, IJobRepository repository)
{
    public async Task<int> HandleAsync(Guid owner, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var board in provider.Boards)
        {
            var jobs = await provider.FetchAsync(board, cancellationToken);
            await repository.ImportAsync(owner, board, jobs, cancellationToken);
            count += jobs.Count;
        }
        return count;
    }
}
