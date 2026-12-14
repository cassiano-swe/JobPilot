using FluentValidation;
using JobPilot.Application.Abstractions.Documents;
using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Resumes;
using JobPilot.Application.UseCases.Resumes.Create;
using JobPilot.Application.UseCases.Resumes.Delete;
using JobPilot.Application.UseCases.Resumes.Default;
using JobPilot.Application.UseCases.Resumes.Get;
using JobPilot.Application.UseCases.Resumes.List;
using JobPilot.Application.UseCases.Resumes.Update;
using NSubstitute;
using Xunit;

namespace JobPilot.Application.UnitTests.Resumes;

public sealed class ResumeHandlerTests
{
    private static readonly Resume Result = new(Guid.NewGuid(), 1, "Resume", false, Guid.NewGuid(), 1, "text", "resume.pdf", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    [Fact]
    public async Task Create_ExtractsValidatesAndDelegatesWithCancellation()
    {
        var extractor = Substitute.For<IPdfTextExtractor>();
        var repository = Substitute.For<IResumeRepository>();
        using var stream = new MemoryStream([1]);
        using var cancellation = new CancellationTokenSource();
        extractor.ExtractAsync(stream, cancellation.Token).Returns("text");
        repository.CreateAsync(Arg.Any<Guid>(), Arg.Any<ResumeInput>(), "resume.pdf", cancellation.Token).Returns(Result);
        var handler = new CreateResumeHandler(extractor, repository, new ResumeValidator());

        var actual = await handler.HandleAsync(Guid.NewGuid(), "Resume", "resume.pdf", stream, cancellation.Token);

        Assert.Same(Result, actual);
        await repository.Received(1).CreateAsync(Arg.Any<Guid>(), new ResumeInput("Resume", "text"), "resume.pdf", cancellation.Token);
    }

    [Fact]
    public async Task Create_NoTextOrInvalidFileName_DoesNotPersist()
    {
        var extractor = Substitute.For<IPdfTextExtractor>();
        var repository = Substitute.For<IResumeRepository>();
        extractor.ExtractAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(" ");
        var handler = new CreateResumeHandler(extractor, repository, new ResumeValidator());

        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(Guid.NewGuid(), "Resume", "", Stream.Null, default));
        await Assert.ThrowsAsync<ResumeTextRequiredException>(() => handler.HandleAsync(Guid.NewGuid(), "Resume", "resume.pdf", Stream.Null, default));
        Assert.Empty(repository.ReceivedCalls());
    }

    [Fact]
    public async Task Create_InvalidName_DoesNotParseOrPersist()
    {
        var extractor = Substitute.For<IPdfTextExtractor>();
        var repository = Substitute.For<IResumeRepository>();
        var handler = new CreateResumeHandler(extractor, repository, new ResumeValidator());

        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(Guid.NewGuid(), " ", "resume.pdf", Stream.Null, default));

        Assert.Empty(extractor.ReceivedCalls());
        Assert.Empty(repository.ReceivedCalls());
    }

    [Fact]
    public async Task GetListUpdateDelete_DelegateAndClassifyMissing()
    {
        var repository = Substitute.For<IResumeRepository>();
        var owner = Guid.NewGuid();
        var id = Guid.NewGuid();
        repository.GetAsync(owner, id, default).Returns(Result);
        repository.ListAsync(owner, 10, 2, default).Returns([new ResumeSummary(id, 1, "Resume", false, Result.CurrentVersionId, 1, Result.CreatedAt, Result.UpdatedAt)]);
        repository.UpdateAsync(owner, id, 1, Arg.Any<ResumeInput>(), default).Returns(Result);
        repository.SetDefaultAsync(owner, id, 1, true, default).Returns(Result);
        repository.DeleteAsync(owner, id, 1, default).Returns(true);

        Assert.Same(Result, await new GetResumeHandler(repository).HandleAsync(owner, id, default));
        Assert.Single(await new ListResumesHandler(repository).HandleAsync(owner, 10, 2, default));
        Assert.Same(Result, await new UpdateResumeHandler(repository, new ResumeValidator()).HandleAsync(owner, id, 1, new("Resume", "text"), default));
        Assert.Same(Result, await new SetResumeDefaultHandler(repository).HandleAsync(owner, id, 1, true, default));
        await new DeleteResumeHandler(repository).HandleAsync(owner, id, 1, default);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => new GetResumeHandler(Substitute.For<IResumeRepository>()).HandleAsync(owner, id, default));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => new UpdateResumeHandler(Substitute.For<IResumeRepository>(), new ResumeValidator()).HandleAsync(owner, id, 1, new("Resume", "text"), default));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => new SetResumeDefaultHandler(Substitute.For<IResumeRepository>()).HandleAsync(owner, id, 1, true, default));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => new DeleteResumeHandler(Substitute.For<IResumeRepository>()).HandleAsync(owner, id, 1, default));
    }
}
