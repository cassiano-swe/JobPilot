using Microsoft.AspNetCore.Mvc;
using JobPilot.Infrastructure;
using JobPilot.Infrastructure.Security;
using JobPilot.WebApi.Middleware;
using JobPilot.WebApi.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.OpenApi.Models;
using Hangfire;
using Hangfire.PostgreSql;
using JobPilot.WebApi.BackgroundJobs;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddSimpleConsole(options => options.IncludeScopes = true);
builder.Services.AddSingleton(service => JwtSettings.Load(service.GetRequiredService<IConfiguration>()));
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
{
    var problem = new ValidationProblemDetails(context.ModelState) { Status = 400, Title = "Validation failed", Instance = context.HttpContext.Request.Path };
    problem.Extensions["errorCode"] = "VALIDATION_ERROR";
    problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
    return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
});
builder.Services.AddHealthChecks();
builder.Services.AddInfrastructure(builder.Configuration);
var backgroundJobs = builder.Configuration.GetSection(BackgroundJobSettings.SectionName).Get<BackgroundJobSettings>() ?? new();
if (backgroundJobs.Enabled)
{
    _ = backgroundJobs.ResolveTimeZone();
    var postgres = builder.Configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.");
    builder.Services.AddHangfire(configuration => configuration
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(
            options => options.UseNpgsqlConnection(postgres),
            new PostgreSqlStorageOptions
            {
                SchemaName = "hangfire",
                PrepareSchemaIfNecessary = true,
                EnableTransactionScopeEnlistment = true
            }));
    builder.Services.AddHangfireServer(options => options.WorkerCount = 1);
    builder.Services.AddScoped<ScheduledJobDiscoveryJob>();
}
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => { var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? []; if (origins.Length > 0) policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod(); }));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<JwtSettings>((options, jwt) =>
{
    options.TokenValidationParameters = jwt.CreateValidationParameters();
    options.MapInboundClaims = false;
    options.IncludeErrorDetails = false;
});
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(
    new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.DocumentFilter<HealthDocumentationFilter>();
    options.OperationFilter<AuthorizationDocumentationFilter>();
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{typeof(Program).Assembly.GetName().Name}.xml"));
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "JobPilot Business API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
});
var app = builder.Build();
_ = app.Services.GetRequiredService<JwtSettings>();
if (backgroundJobs.Enabled)
{
    var manager = app.Services.GetRequiredService<IRecurringJobManager>();
    manager.AddOrUpdate<ScheduledJobDiscoveryJob>(
        BackgroundJobSettings.RecurringJobId,
        job => job.RunAsync(null, CancellationToken.None),
        backgroundJobs.Cron,
        new RecurringJobOptions { TimeZone = backgroundJobs.ResolveTimeZone(), MisfireHandling = MisfireHandlingMode.Relaxed });
}
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    if (backgroundJobs.Enabled)
        app.MapHangfireDashboard("/hangfire", new DashboardOptions
        {
            Authorization = [new DevelopmentDashboardAuthorizationFilter(builder.Configuration["BackgroundJobs:DashboardTrustedPeer"])]
        }).AllowAnonymous();
}
app.UseRouting();
app.UseCors();
app.UseStatusCodePages(async statusContext =>
{
    var context = statusContext.HttpContext;
    var status = context.Response.StatusCode;
    if (status is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden))
        return;

    var problem = new ProblemDetails
    {
        Status = status,
        Title = status == StatusCodes.Status401Unauthorized ? "Authentication required" : "Access denied",
        Instance = context.Request.Path
    };
    problem.Extensions["traceId"] = context.TraceIdentifier;
    await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json",
        cancellationToken: context.RequestAborted);
});
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();
app.Run();
public partial class Program { }
