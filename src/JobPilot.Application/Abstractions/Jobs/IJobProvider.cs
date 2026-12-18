using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobProvider
{
    IReadOnlyList<string> Boards { get; }
    Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken);
}
