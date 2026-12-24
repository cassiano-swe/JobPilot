using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.Jobs;

public sealed class RunJobSourceDiscoveryHandlerTests
{
    [Fact]
    public async Task HandleAsync_LeaseLostDuringUncooperativeFetch_DoesNotImport()
    {
        using var lost = new CancellationTokenSource();
        var lease = Substitute.For<IJobDiscoveryLease>();
        lease.ConnectionLost.Returns(lost.Token);
        var discoveryLock = Substitute.For<IJobDiscoveryLock>();
        discoveryLock.TryAcquireAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(lease);
        var repository = Substitute.For<IJobRepository>();
        repository.BeginDiscoveryAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(1L);
        var provider = Substitute.For<IJobProvider>();
        provider.FetchAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            lost.Cancel();
            return Task.FromResult<IReadOnlyList<ProviderJob>>([]);
        });

        var result = await new RunJobSourceDiscoveryHandler(provider, repository, discoveryLock)
            .HandleAsync(Guid.NewGuid(), "board", default);

        Assert.Equal(JobSourceDiscoveryStatus.LeaseLost, result.Status);
        await repository.DidNotReceiveWithAnyArgs().ImportAsync(default, default!, default, default!, default);
    }
}
