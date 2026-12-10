using JobPilot.Application.Abstractions.Persistence;
using JobPilot.Application.UseCases.CandidateProfiles;
using JobPilot.Application.UseCases.CandidateProfiles.Create;
using JobPilot.Application.UseCases.CandidateProfiles.Get;
using JobPilot.Application.UseCases.CandidateProfiles.Update;
using JobPilot.Application.UseCases.CandidateProfiles.Delete;
using JobPilot.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace JobPilot.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ => NpgsqlDataSource.Create(configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.")));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ICandidateProfileRepository, CandidateProfileRepository>();
        services.AddScoped<CandidateProfileValidator>();
        services.AddScoped<CreateCandidateProfileHandler>();
        services.AddScoped<GetCandidateProfileHandler>();
        services.AddScoped<UpdateCandidateProfileHandler>();
        services.AddScoped<DeleteCandidateProfileHandler>();
        return services;
    }
}
