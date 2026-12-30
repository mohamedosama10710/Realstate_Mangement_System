using System.Net;
using System.Threading.RateLimiting;
using Api.Middlewares;
using FluentValidation;
using Identity.Infrastructure;
using Identity.Infrastructure.Seeding;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Load .env from the repo root in Development only.
if (builder.Environment.IsDevelopment())
{
    var envPath = Path.Combine(builder.Environment.ContentRootPath, "..", "..", ".env");
    if (File.Exists(envPath))
    {
        DotNetEnv.Env.Load(envPath);
    }
}

// Re-read configuration to pick up loaded .env values
builder.Configuration.AddEnvironmentVariables();

// Configure Forwarded Headers for reverse proxy (Next.js / Docker)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Clear known networks/proxies to trust local Docker/Next.js proxy headers
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Add Identity Module & JWT
builder.Services.AddIdentityModule(builder.Configuration);

// Add FluentValidation from Identity.Core
builder.Services.AddValidatorsFromAssemblyContaining<Identity.Core.DTOs.RegisterRequestValidator>();

// Add Problem Details & Exception Handler
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();

// Antiforgery configuration
builder.Services.AddAntiforgery(options =>
    options.HeaderName = "X-CSRF-TOKEN");

// Rate Limiting (configurable via RateLimitOptions:AuthLimit, default 5/min)
var authLimit = builder.Configuration.GetValue<int?>("RateLimitOptions:AuthLimit") ?? 5;
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("general", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 100,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

// Seed roles and admin
using (var scope = app.Services.CreateScope())
{
    await IdentitySeeder.SeedAsync(scope.ServiceProvider, app.Configuration);
}

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { Status = "Healthy" }));

app.Run();

public partial class Program { }

