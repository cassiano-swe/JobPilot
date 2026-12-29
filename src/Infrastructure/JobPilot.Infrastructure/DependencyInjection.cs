using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Application.UseCases.CandidateProfiles.Create;
using JobPilot.Application.UseCases.CandidateProfiles.Get;
using JobPilot.Application.UseCases.CandidateProfiles.Update;
using JobPilot.Application.UseCases.CandidateProfiles.Delete;
using JobPilot.Application.Abstractions.Documents;
using JobPilot.Application.UseCases.Resumes;
using JobPilot.Application.UseCases.Resumes.Create;
using JobPilot.Application.UseCases.Resumes.Delete;
using JobPilot.Application.UseCases.Resumes.Default;
using JobPilot.Application.UseCases.Resumes.Get;
using JobPilot.Application.UseCases.Resumes.List;
using JobPilot.Application.UseCases.Resumes.Update;
using JobPilot.Infrastructure.Documents;
using JobPilot.Infrastructure.Persistence.Repositories;
using JobPilot.Application.UseCases.SearchProfiles;
using JobPilot.Application.UseCases.SearchProfiles.Active;
using JobPilot.Application.UseCases.SearchProfiles.Create;
using JobPilot.Application.UseCases.SearchProfiles.Delete;
using JobPilot.Application.UseCases.SearchProfiles.Get;
using JobPilot.Application.UseCases.SearchProfiles.List;
using JobPilot.Application.UseCases.SearchProfiles.Update;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Infrastructure.Jobs;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;
using JobPilot.Application.UseCases.JobMatches;

namespace JobPilot.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ => NpgsqlDataSource.Create(configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.")));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ICandidateProfileRepository, CandidateProfileRepository>();
        services.AddScoped<IResumeRepository, ResumeRepository>();
        services.AddScoped<ISearchProfileRepository, SearchProfileRepository>();
        services.AddScoped<IJobRepository, JobRepository>();
        services.AddScoped<IJobMatchRepository, JobMatchRepository>();
        services.AddSingleton<IJobDescriptionProjector, JobDescriptionProjector>();
        services.AddSingleton<DeterministicJobFilter>();
        services.AddScoped<JobMatchListQueryValidator>();
        services.AddScoped<RefreshJobMatchesHandler>();
        services.AddScoped<ListJobMatchesHandler>();
        services.AddScoped<DismissJobMatchHandler>();
        services.AddScoped<IJobDiscoveryOwnerRepository, JobDiscoveryOwnerRepository>();
        services.AddSingleton<IJobDiscoveryLock>(_ =>
        {
            var connectionString = configuration.GetConnectionString("Postgres")
                ?? throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.");
            var builder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                ApplicationName = "JobPilot.DiscoveryLocks",
                MinPoolSize = 0,
                MaxPoolSize = 2
            };
            return new PostgresJobDiscoveryLock(NpgsqlDataSource.Create(builder.ConnectionString));
        });
        services.AddSingleton<IJobDiscoveryTelemetry, JobDiscoveryTelemetry>();
        services.AddScoped<ILinkedInAlertRepository, LinkedInAlertRepository>();
        services.AddSingleton<ILinkedInAlertParser, LinkedInAlertParser>();
        services.AddSingleton(service => new GreenhouseJobProvider(
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan },
            service.GetRequiredService<IConfiguration>()));
        services.AddSingleton<IExternalRequestGate, ExternalRequestGate>();
        services.AddSingleton<IJobRetryDelay, JobRetryDelay>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IJobProvider>(service => new ResilientJobProvider(
            service.GetRequiredService<GreenhouseJobProvider>(),
            service.GetRequiredService<IExternalRequestGate>(),
            service.GetRequiredService<IJobRetryDelay>(),
            service.GetRequiredService<TimeProvider>(),
            service.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ResilientJobProvider>>()));
        services.AddScoped<JobPaginationValidator>();
        services.AddScoped<RunJobDiscoveryHandler>();
        services.AddScoped<RunJobSourceDiscoveryHandler>();
        services.AddScoped<RunScheduledJobDiscoveryHandler>();
        services.AddScoped<ListJobsHandler>();
        services.AddScoped<ImportLinkedInAlertHandler>();
        services.AddSingleton<IPdfTextExtractor, PdfTextExtractor>();
        services.AddScoped<CandidateProfileValidator>();
        services.AddScoped<CreateCandidateProfileHandler>();
        services.AddScoped<GetCandidateProfileHandler>();
        services.AddScoped<UpdateCandidateProfileHandler>();
        services.AddScoped<DeleteCandidateProfileHandler>();
        services.AddScoped<ResumeValidator>();
        services.AddScoped<CreateResumeHandler>();
        services.AddScoped<GetResumeHandler>();
        services.AddScoped<ListResumesHandler>();
        services.AddScoped<UpdateResumeHandler>();
        services.AddScoped<SetResumeDefaultHandler>();
        services.AddScoped<DeleteResumeHandler>();
        services.AddScoped<SearchProfileValidator>();
        services.AddScoped<CreateSearchProfileHandler>();
        services.AddScoped<GetSearchProfileHandler>();
        services.AddScoped<ListSearchProfilesHandler>();
        services.AddScoped<UpdateSearchProfileHandler>();
        services.AddScoped<SetSearchProfileActiveHandler>();
        services.AddScoped<DeleteSearchProfileHandler>();
        return services;
    }
}
