using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.Jobs;

public sealed class JobDiscoveryHandlerTests
{
    [Fact]
    public async Task ManualRun_IsolatesProviderFailureAndReportsSafeFailureAfterRemainingBoards()
    {
        var provider = Substitute.For<IJobProvider>();
        provider.Boards.Returns(["failed", "successful"]);
        provider.FetchAsync("failed", Arg.Any<CancellationToken>()).Returns<Task<IReadOnlyList<ProviderJob>>>(_ => throw new JobProviderException());
        provider.FetchAsync("successful", Arg.Any<CancellationToken>()).Returns([Job]);
        var repository = SuccessfulRepository();
        var source = new RunJobSourceDiscoveryHandler(provider, repository, SuccessfulLock());
        var telemetry = Substitute.For<IJobDiscoveryTelemetry>();
        var handler = new RunJobDiscoveryHandler(provider, source, telemetry);

        await Assert.ThrowsAsync<JobProviderException>(() => handler.HandleAsync(Guid.NewGuid(), default));

        await repository.Received(1).ImportAsync(
            Arg.Any<Guid>(), "successful", 1, Arg.Any<IReadOnlyList<ProviderJob>>(), Arg.Any<CancellationToken>());
        telemetry.Received(1).Record(Arg.Any<Guid>(), "failed", "manual", Arg.Is<JobSourceDiscoveryResult>(x => x.Status == JobSourceDiscoveryStatus.ProviderFailed), Arg.Any<TimeSpan>());
        telemetry.Received(1).Record(Arg.Any<Guid>(), "successful", "manual", Arg.Is<JobSourceDiscoveryResult>(x => x.Status == JobSourceDiscoveryStatus.Processed), Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task ScheduledRun_ContinuesAfterLocalizedSourceFailure()
    {
        var provider = Substitute.For<IJobProvider>();
        provider.Boards.Returns(["failed", "successful"]);
        provider.FetchAsync("successful", Arg.Any<CancellationToken>()).Returns([Job]);
        var owners = Substitute.For<IJobDiscoveryOwnerRepository>();
        owners.ListActiveAsync(null, 100, Arg.Any<CancellationToken>()).Returns([Guid.NewGuid()]);
        var repository = SuccessfulRepository();
        repository.BeginDiscoveryAsync(Arg.Any<Guid>(), "failed", Arg.Any<CancellationToken>())
            .Returns<Task<long?>>(_ => throw new JobDiscoverySourceException());
        var handler = new RunScheduledJobDiscoveryHandler(provider, owners,
            new RunJobSourceDiscoveryHandler(provider, repository, SuccessfulLock()),
            Substitute.For<IJobDiscoveryTelemetry>());

        var result = await handler.HandleAsync(default);

        Assert.Equal(1, result.Failed);
        Assert.Equal(1, result.Processed);
        await repository.Received(1).ImportAsync(Arg.Any<Guid>(), "successful", 1, Arg.Any<IReadOnlyList<ProviderJob>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SourceRun_SkipsBusySourceBeforeReservationOrProviderCall()
    {
        var provider = Substitute.For<IJobProvider>();
        var repository = Substitute.For<IJobRepository>();
        var discoveryLock = Substitute.For<IJobDiscoveryLock>();
        discoveryLock.TryAcquireAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((IJobDiscoveryLease?)null);
        var handler = new RunJobSourceDiscoveryHandler(provider, repository, discoveryLock);

        var result = await handler.HandleAsync(Guid.NewGuid(), "board", default);

        Assert.Equal(JobSourceDiscoveryStatus.Busy, result.Status);
        await repository.DidNotReceiveWithAnyArgs().BeginDiscoveryAsync(default, default!, default);
        await provider.DidNotReceiveWithAnyArgs().FetchAsync(default!, default);
    }

    [Fact]
    public async Task ScheduledRun_UsesOnlyRepositoryOwnersAndAggregatesSourceOutcomes()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var provider = Substitute.For<IJobProvider>();
        provider.Boards.Returns(["board"]);
        provider.FetchAsync("board", Arg.Any<CancellationToken>()).Returns([Job]);
        var owners = Substitute.For<IJobDiscoveryOwnerRepository>();
        owners.ListActiveAsync(null, 100, Arg.Any<CancellationToken>()).Returns([first, second]);
        var repository = SuccessfulRepository();
        var handler = new RunScheduledJobDiscoveryHandler(
            provider,
            owners,
            new RunJobSourceDiscoveryHandler(provider, repository, SuccessfulLock()),
            Substitute.For<IJobDiscoveryTelemetry>());

        var result = await handler.HandleAsync(default);

        Assert.Equal(new JobDiscoveryRunResult(2, 2, 0, 0, 0), result);
        await repository.Received(1).BeginDiscoveryAsync(first, "board", Arg.Any<CancellationToken>());
        await repository.Received(1).BeginDiscoveryAsync(second, "board", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SourceRun_PropagatesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var provider = Substitute.For<IJobProvider>();
        var repository = Substitute.For<IJobRepository>();
        var discoveryLock = Substitute.For<IJobDiscoveryLock>();
        discoveryLock.TryAcquireAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), cancellation.Token)
            .Returns<Task<IJobDiscoveryLease?>>(_ => throw new OperationCanceledException(cancellation.Token));
        var handler = new RunJobSourceDiscoveryHandler(provider, repository, discoveryLock);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.HandleAsync(Guid.NewGuid(), "board", cancellation.Token));
    }

    private static IJobRepository SuccessfulRepository()
    {
        var repository = Substitute.For<IJobRepository>();
        repository.BeginDiscoveryAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(1L);
        repository.ImportAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<IReadOnlyList<ProviderJob>>(), Arg.Any<CancellationToken>()).Returns(true);
        return repository;
    }

    private static IJobDiscoveryLock SuccessfulLock()
    {
        var discoveryLock = Substitute.For<IJobDiscoveryLock>();
        discoveryLock.TryAcquireAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => new TestLease());
        discoveryLock.TryAcquireScheduledAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => new TestLease());
        return discoveryLock;
    }

    private static ProviderJob Job { get; } = new(
        "1", "Engineer", null, "Description", null, null, null,
        "https://example.test/1", new string('A', 64));

    private sealed class TestLease : IJobDiscoveryLease
    {
        public CancellationToken ConnectionLost => CancellationToken.None;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
