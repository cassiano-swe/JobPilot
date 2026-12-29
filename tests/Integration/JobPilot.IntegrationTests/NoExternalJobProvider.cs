using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.IntegrationTests;

internal sealed class NoExternalJobProvider : IJobProvider
{
    public IReadOnlyList<string> Boards => throw new InvalidOperationException("Refresh must not access provider configuration.");

    public Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Refresh must not contact a provider.");
}
