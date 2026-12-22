using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;
using Xunit;
using NSubstitute;
using Microsoft.AspNetCore.Http.Features;
using JobPilot.WebApi.Middleware;
using JobPilot.Application.Exceptions;
using System.Text.Json;
namespace JobPilot.WebApi.UnitTests;

public class AdditionalMiddlewareTests
{
    [Theory]
    [InlineData(200, LogLevel.Information)]
    [InlineData(400, LogLevel.Warning)]
    [InlineData(500, LogLevel.Error)]
    public async Task LogsStructuredCompletionWithoutSensitiveData(int status, LogLevel level)
    {
        var logger = new CaptureLogger<RequestLoggingMiddleware>();
        var context = new DefaultHttpContext();
        context.TraceIdentifier = "trace-123";
        context.Request.Method = "POST";
        context.Request.Path = "/example/private-id";
        context.Request.QueryString = new QueryString("?token=secret");
        context.Request.Headers.Authorization = "Bearer secret";
        context.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse("/example/{id}"), 0, EndpointMetadataCollection.Empty, "example"));
        await new RequestLoggingMiddleware(c => { c.Response.StatusCode = status; return Task.CompletedTask; }, logger).InvokeAsync(context);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(level, entry.Level);
        Assert.Equal("POST", entry.Values["Method"]);
        Assert.Equal("/example/{id}", entry.Values["Route"]);
        Assert.Equal(status, entry.Values["StatusCode"]);
        Assert.Equal("trace-123", entry.Values["TraceIdentifier"]);
        Assert.True((double)entry.Values["ElapsedMilliseconds"]! >= 0);
        Assert.DoesNotContain("secret", string.Join(" ", entry.Values.Values));
        Assert.DoesNotContain("private-id", string.Join(" ", entry.Values.Values));
    }

    [Fact]
    public async Task LogsCancellationAsWarningAndPropagates()
    {
        var logger = new CaptureLogger<RequestLoggingMiddleware>();
        var context = new DefaultHttpContext();
        using var cts = new CancellationTokenSource(); cts.Cancel(); context.RequestAborted = cts.Token;
        var middleware = new RequestLoggingMiddleware(_ => throw new OperationCanceledException(cts.Token), logger);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => middleware.InvokeAsync(context));
        Assert.Equal(499, Assert.Single(logger.Entries).Values["StatusCode"]);
    }

    [Fact]
    public async Task ValidationFailureProducesTraceableProblem()
    {
        var context = new DefaultHttpContext(); context.TraceIdentifier = "trace-456"; context.Response.Body = new MemoryStream();
        var middleware = new ExceptionHandlingMiddleware(_ => throw new ValidationException("invalid"), new CaptureLogger<ExceptionHandlingMiddleware>());
        await middleware.InvokeAsync(context);
        Assert.Equal(400, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();
        Assert.Contains("trace-456", body); Assert.Contains("Validation failed", body);
    }

    [Fact]
    public async Task StartedResponsePropagatesExceptionWithoutRewriting()
    {
        var context = new DefaultHttpContext();
        var responseFeature = Substitute.For<IHttpResponseFeature>();
        responseFeature.HasStarted.Returns(true);
        context.Features.Set(responseFeature);
        var logger = new CaptureLogger<ExceptionHandlingMiddleware>();
        var middleware = new ExceptionHandlingMiddleware(_ => throw new InvalidOperationException("failure"), logger);
        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(context));
        Assert.Equal(LogLevel.Error, Assert.Single(logger.Entries).Level);
    }

    [Theory]
    [InlineData("document", 400, "INVALID_RESUME_DOCUMENT")]
    [InlineData("text", 422, "RESUME_TEXT_REQUIRED")]
    public async Task ResumeFailuresProduceSafeTraceableProblems(string failure, int status, string errorCode)
    {
        Exception exception = failure == "document" ? new InvalidResumeDocumentException() : new ResumeTextRequiredException();
        var context = new DefaultHttpContext { TraceIdentifier = "resume-trace" };
        context.Response.Body = new MemoryStream();
        await new ExceptionHandlingMiddleware(_ => throw exception, new CaptureLogger<ExceptionHandlingMiddleware>()).InvokeAsync(context);
        Assert.Equal(status, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(errorCode, body.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal("resume-trace", body.RootElement.GetProperty("traceId").GetString());
    }

    [Theory]
    [InlineData("invalid", 400, "INVALID_LINKEDIN_ALERT")]
    [InlineData("empty", 422, "LINKEDIN_ALERT_NO_JOBS")]
    public async Task LinkedInAlertFailuresProduceSafeTraceableProblems(string failure, int status, string errorCode)
    {
        Exception exception = failure == "invalid" ? new InvalidLinkedInAlertException() : new LinkedInAlertNoJobsException();
        var context = new DefaultHttpContext { TraceIdentifier = "linkedin-trace" };
        context.Response.Body = new MemoryStream();
        await new ExceptionHandlingMiddleware(_ => throw exception, new CaptureLogger<ExceptionHandlingMiddleware>()).InvokeAsync(context);
        Assert.Equal(status, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(errorCode, body.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal("linkedin-trace", body.RootElement.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task ExceptionCancellationIsPropagated()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cts.Token };
        var middleware = new ExceptionHandlingMiddleware(_ => throw new OperationCanceledException(cts.Token), new CaptureLogger<ExceptionHandlingMiddleware>());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => middleware.InvokeAsync(context));
    }
}

internal sealed class CaptureLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, Dictionary<string, object?> Values)> Entries { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var values = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
        Entries.Add((level, values.ToDictionary(pair => pair.Key, pair => pair.Value)));
    }
}
