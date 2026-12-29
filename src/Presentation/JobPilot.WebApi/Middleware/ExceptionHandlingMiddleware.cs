using FluentValidation;
using JobPilot.Application.Exceptions;
using Microsoft.AspNetCore.Mvc;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Application.UseCases.JobMatches;

namespace JobPilot.WebApi.Middleware;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try { await next(context); }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            if (context.Response.HasStarted) { logger.LogError("Response already started after exception of type {ExceptionType}; trace {TraceIdentifier}", exception.GetType().Name, context.TraceIdentifier); throw; }
            var validation = exception as ValidationException;
            var (status, type, title, detail) = exception switch
            {
                ResourceNotFoundException => (StatusCodes.Status404NotFound, (string?)null, "Resource not found", (string?)null),
                CandidateProfileAlreadyExistsException => (StatusCodes.Status409Conflict, (string?)null, "Candidate profile already exists", (string?)null),
                OptimisticConcurrencyException => (StatusCodes.Status409Conflict, "about:blank", "Concurrency conflict", "The resource has been modified by another operation. Refresh the resource and try again."),
                InvalidResumeDocumentException => (StatusCodes.Status400BadRequest, "about:blank", "Invalid resume document", exception.Message),
                ResumeTextRequiredException => (StatusCodes.Status422UnprocessableEntity, "about:blank", "Resume text required", exception.Message),
                JobProviderException => (StatusCodes.Status502BadGateway, "about:blank", "Job provider unavailable", "The job provider could not complete the request."),
                JobMatchCapacityException => (StatusCodes.Status503ServiceUnavailable, "about:blank", "Match refresh capacity exceeded", "The match refresh could not complete within its limits."),
                JobDiscoveryCapacityException => (StatusCodes.Status503ServiceUnavailable, "about:blank", "Job discovery busy", "Job discovery capacity is temporarily exhausted."),
                InvalidLinkedInAlertException => (StatusCodes.Status400BadRequest, "about:blank", "Invalid LinkedIn alert", exception.Message),
                LinkedInAlertNoJobsException => (StatusCodes.Status422UnprocessableEntity, "about:blank", "LinkedIn alert contains no jobs", exception.Message),
                ValidationException => (StatusCodes.Status400BadRequest, "about:blank", "Validation failed", ""),
                _ => (StatusCodes.Status500InternalServerError, "about:blank", "An unexpected error occurred", "An unexpected error occurred.")
            };
            if (status == StatusCodes.Status500InternalServerError)
                logger.LogError("Unhandled exception of type {ExceptionType}; trace {TraceIdentifier}", exception.GetType().Name, context.TraceIdentifier);

            ProblemDetails problem = validation is not null
                ? new ValidationProblemDetails(validation.Errors.GroupBy(e => e.PropertyName).ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()))
                : new ProblemDetails();
            problem.Title = title;
            problem.Detail = validation is null ? detail : string.Join(" ", validation.Errors.Select(error => error.ErrorMessage).Distinct());
            problem.Type = type; problem.Status = status; problem.Instance = context.Request.Path;
            problem.Extensions["traceId"] = context.TraceIdentifier;
            if (validation is not null) problem.Extensions["errorCode"] = "VALIDATION_ERROR";
            if (exception is ResourceNotFoundException) problem.Extensions["errorCode"] = "RESOURCE_NOT_FOUND";
            if (exception is CandidateProfileAlreadyExistsException) problem.Extensions["errorCode"] = "CANDIDATE_PROFILE_ALREADY_EXISTS";
            if (exception is OptimisticConcurrencyException) problem.Extensions["errorCode"] = "CONCURRENCY_CONFLICT";
            if (exception is InvalidResumeDocumentException) problem.Extensions["errorCode"] = "INVALID_RESUME_DOCUMENT";
            if (exception is ResumeTextRequiredException) problem.Extensions["errorCode"] = "RESUME_TEXT_REQUIRED";
            if (exception is JobProviderException) problem.Extensions["errorCode"] = "JOB_PROVIDER_ERROR";
            if (exception is JobMatchCapacityException) problem.Extensions["errorCode"] = "JOB_MATCH_CAPACITY";
            if (exception is JobDiscoveryCapacityException) problem.Extensions["errorCode"] = "JOB_DISCOVERY_CAPACITY";
            if (exception is InvalidLinkedInAlertException) problem.Extensions["errorCode"] = "INVALID_LINKEDIN_ALERT";
            if (exception is LinkedInAlertNoJobsException) problem.Extensions["errorCode"] = "LINKEDIN_ALERT_NO_JOBS";
            context.Response.Clear();
            context.Response.StatusCode = status;
            if (problem is ValidationProblemDetails validationProblem)
                await context.Response.WriteAsJsonAsync(validationProblem, options: null, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
            else
                await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
        }
    }
}
