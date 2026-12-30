using System.IO;
using System.Text;
using Identity.Core.Abstractions;
using Identity.Infrastructure.Entities;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Identity.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration["ConnectionStrings__DefaultConnection"];

        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(connectionString, b => b.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName)));

        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
        {
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = true;

            options.User.RequireUniqueEmail = true;

            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.AllowedForNewUsers = true;
        })
        .AddEntityFrameworkStores<ApplicationDbContext>()
        .AddDefaultTokenProviders();

        // Fail-fast validation of JWT_SIGNING_KEY at startup.
        var signingKeyString = configuration["JWT_SIGNING_KEY"];
        if (string.IsNullOrEmpty(signingKeyString) || Encoding.UTF8.GetBytes(signingKeyString).Length < 32)
        {
            throw new InvalidOperationException("JWT_SIGNING_KEY must be configured and at least 32 bytes long.");
        }

        // Use IssuerSigningKeyResolver to read the key at validation time (not registration
        // time). This keeps token generation (JwtTokenGenerator) and validation in sync
        // when configuration providers are layered (env vars, in-memory test overrides, .env).
        var jwtConfig = configuration;
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.RequireHttpsMetadata = false; // Allow local HTTP dev
            options.SaveToken = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKeyResolver = (token, securityToken, kid, validationParameters) =>
                {
                    var secret = jwtConfig["JWT_SIGNING_KEY"];
                    if (string.IsNullOrEmpty(secret) || Encoding.UTF8.GetBytes(secret).Length < 32)
                        throw new InvalidOperationException("JWT_SIGNING_KEY must be configured and at least 32 bytes long.");
                    return new[] { new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)) };
                },
                ValidateIssuer = true,
                ValidIssuer = configuration["JWT_ISSUER"] ?? "RealEstatePlatform",
                ValidateAudience = true,
                ValidAudience = configuration["JWT_AUDIENCE"] ?? "RealEstatePlatform",
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
            };

            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (context.Request.Cookies.TryGetValue("access_token", out var token))
                    {
                        context.Token = token;
                    }
                    return Task.CompletedTask;
                },
                OnAuthenticationFailed = context => Task.CompletedTask,
                OnTokenValidated = context => Task.CompletedTask
            };
        });

        services.AddScoped<JwtTokenGenerator>();
        services.AddScoped<IIdentityService, IdentityService>();

        return services;
    }
}
