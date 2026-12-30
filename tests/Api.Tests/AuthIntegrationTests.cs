using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Seeding;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;
using Xunit;

namespace Api.Tests;

public class AuthIntegrationTests : IAsyncLifetime
{
    // Secrets come from environment variables or .env. Nothing is hardcoded here.
    private static readonly string JwtSigningKey;
    private static readonly string AdminEmail;
    private static readonly string AdminPassword;

    // Throwaway passwords for users created inside the test database.
    private static readonly string TestPassword = NewPassword();
    private static readonly string WrongPassword = NewPassword();

    static AuthIntegrationTests()
    {
        LoadDotEnv();
        JwtSigningKey = GetSetting("JWT_SIGNING_KEY", () => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
        AdminEmail = GetSetting("ADMIN_EMAIL", () => "admin@realestate.com");
        AdminPassword = GetSetting("ADMIN_PASSWORD", NewPassword);
    }

    private static string NewPassword() =>
        $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(12))}";

    // An empty or missing value falls back to a generated one (useful in CI).
    private static string GetSetting(string name, Func<string> fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback() : value;
    }

    // Searches upwards from the test output folder. Existing environment variables win.
    private static void LoadDotEnv()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, ".env")))
            dir = dir.Parent;
        if (dir is null) return;

        foreach (var raw in File.ReadAllLines(Path.Combine(dir.FullName, ".env")))
        {
            var line = raw.Trim();
            var separator = line.IndexOf('=');
            if (line.StartsWith('#') || separator <= 0) continue;

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim().Trim('"');
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }
    }

    private readonly MsSqlContainer _sqlContainer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .Build();

    // SQL Server inside a container starts slowly; wait until it accepts logins
    // before the host boots (Program.cs seeds at startup and would throw otherwise).
    private static async Task WaitForSqlServerAsync(string connectionString)
    {
        for (var attempt = 1; attempt <= 60; attempt++)
        {
            try
            {
                await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
                await connection.OpenAsync();
                return;
            }
            catch (Exception) when (attempt < 60)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }

        throw new TimeoutException("SQL Server did not become ready within 120 seconds.");
    }

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _sqlContainer.StartAsync();

        var connectionString = _sqlContainer.GetConnectionString();

        // SQL Server inside the container takes a few seconds to start accepting
        // connections after StartAsync returns. Probe it until it accepts a login
        // so the host startup (which seeds in Program.cs) does not fail.
        await WaitForSqlServerAsync(connectionString);

        // Run migrations BEFORE the host boots, because Program.cs seeds at startup.
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        await using (var ctx = new ApplicationDbContext(options))
        {
            await ctx.Database.MigrateAsync();
        }

        // Use a non-Development environment so Program.cs does not load the repo .env
        // (which would override the test container connection string with the dev one).
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", connectionString);
        Environment.SetEnvironmentVariable("JWT_SIGNING_KEY", JwtSigningKey);
        Environment.SetEnvironmentVariable("JWT_ISSUER", "RealEstatePlatform");
        Environment.SetEnvironmentVariable("JWT_AUDIENCE", "RealEstatePlatform");
        Environment.SetEnvironmentVariable("ADMIN_EMAIL", AdminEmail);
        Environment.SetEnvironmentVariable("ADMIN_PASSWORD", AdminPassword);
        Environment.SetEnvironmentVariable("RateLimitOptions__AuthLimit", "100");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((context, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["JWT_SIGNING_KEY"] = JwtSigningKey,
                    ["JWT_ISSUER"] = "RealEstatePlatform",
                    ["JWT_AUDIENCE"] = "RealEstatePlatform",
                    ["ADMIN_EMAIL"] = AdminEmail,
                    ["ADMIN_PASSWORD"] = AdminPassword,
                    ["RateLimitOptions:AuthLimit"] = "100"
                });
            });
        });

        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _sqlContainer.DisposeAsync();
    }

    private async Task<string> GetCsrfTokenAsync()
    {
        var response = await _client.GetAsync("/api/v1/auth/csrf");
        if (!response.IsSuccessStatusCode)
            return string.Empty;
        var body = await response.Content.ReadFromJsonAsync<CsrfResponse>();
        return body?.Token ?? string.Empty;
    }

    private static (string? Access, string? Antiforgery) ExtractCookies(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies)) return (null, null);
        var list = cookies.ToList();
        var access = list.FirstOrDefault(c => c.StartsWith("access_token="));
        var antiforgery = list.FirstOrDefault(c => c.Contains(".AspNetCore.Antiforgery"));
        return (access, antiforgery);
    }

    // 1
    [Fact]
    public async Task Register_Login_Me_Logout_Flow_Success()
    {
        var email = $"test_{Guid.NewGuid()}@realestate.com";
        var password = TestPassword;

        var csrf1 = await GetCsrfTokenAsync();
        var regMsg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        {
            Content = JsonContent.Create(new { Email = email, Password = password })
        };
        regMsg.Headers.Add("X-CSRF-TOKEN", csrf1);
        var regRes = await _client.SendAsync(regMsg);
        Assert.Equal(HttpStatusCode.Created, regRes.StatusCode);

        // cookie flags on antiforgery? check csrf response cookies
        var csrfRes = await _client.GetAsync("/api/v1/auth/csrf");
        var setCookies = csrfRes.Headers.TryGetValues("Set-Cookie", out var sc) ? sc.ToList() : new List<string>();
        // not strictly required here

        var csrf2 = await GetCsrfTokenAsync();
        var loginMsg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password })
        };
        loginMsg.Headers.Add("X-CSRF-TOKEN", csrf2);
        var loginRes = await _client.SendAsync(loginMsg);
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);

        var (accessCookie, _) = ExtractCookies(loginRes);
        Assert.NotNull(accessCookie);
        Assert.Contains("HttpOnly", accessCookie!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Strict", accessCookie!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Secure", accessCookie!, StringComparison.OrdinalIgnoreCase);

        var meRes = await _client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);
        var userInfo = await meRes.Content.ReadFromJsonAsync<UserInfoModel>();
        Assert.NotNull(userInfo);
        Assert.Equal(email, userInfo!.Email);
        Assert.Contains("Seeker", userInfo.Roles);

        // logout requires auth; with same client (cookies auto) should succeed
        var csrf3 = await GetCsrfTokenAsync();
        var logoutMsg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        logoutMsg.Headers.Add("X-CSRF-TOKEN", csrf3);
        var logoutRes = await _client.SendAsync(logoutMsg);
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);

        // access_token expired
        var logoutCookies = logoutRes.Headers.TryGetValues("Set-Cookie", out var lc) ? lc.ToList() : new List<string>();
        var expired = logoutCookies.FirstOrDefault(c => c.Contains("access_token"));
        // either deleted (expires in past) or absent; if present check
        if (expired != null)
        {
            Assert.True(expired.Contains("expires=", StringComparison.OrdinalIgnoreCase) ||
                        expired.Contains("Max-Age=0", StringComparison.OrdinalIgnoreCase) ||
                        expired.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        }

        var meAfter = await _client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAfter.StatusCode);
    }

    // 2
    [Fact]
    public async Task Register_DuplicateEmail_ReturnsConflict()
    {
        var email = $"dup_{Guid.NewGuid()}@realestate.com";
        var password = TestPassword;
        var csrf = await GetCsrfTokenAsync();
        var m1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        m1.Headers.Add("X-CSRF-TOKEN", csrf);
        await _client.SendAsync(m1);

        var csrf2 = await GetCsrfTokenAsync();
        var m2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        m2.Headers.Add("X-CSRF-TOKEN", csrf2);
        var res = await _client.SendAsync(m2);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    // 3
    [Fact]
    public async Task Login_WrongPassword_ReturnsUnauthorized()
    {
        await AssertLoginFails(WrongPassword);
    }

    [Fact]
    public async Task Login_UnknownEmail_ReturnsUnauthorized()
    {
        var email = $"nope_{Guid.NewGuid()}@realestate.com";
        var csrf = await GetCsrfTokenAsync();
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = email, Password = TestPassword }) };
        msg.Headers.Add("X-CSRF-TOKEN", csrf);
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Login_LockedAccount_ReturnsUnauthorized()
    {
        var email = $"lock_{Guid.NewGuid()}@realestate.com";
        var password = TestPassword;
        var csrf = await GetCsrfTokenAsync();
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        r.Headers.Add("X-CSRF-TOKEN", csrf);
        await _client.SendAsync(r);

        for (int i = 0; i < 5; i++)
        {
            var c = await GetCsrfTokenAsync();
            var m = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            { Content = JsonContent.Create(new { Email = email, Password = WrongPassword }) };
            m.Headers.Add("X-CSRF-TOKEN", c);
            await _client.SendAsync(m);
        }

        var c6 = await GetCsrfTokenAsync();
        var m6 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        m6.Headers.Add("X-CSRF-TOKEN", c6);
        var res = await _client.SendAsync(m6);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Login_IdenticalBodiesForWrongPasswordUnknownEmailLocked()
    {
        // wrong password
        var email = $"ident_{Guid.NewGuid()}@realestate.com";
        var password = TestPassword;
        var csrf = await GetCsrfTokenAsync();
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        r.Headers.Add("X-CSRF-TOKEN", csrf);
        await _client.SendAsync(r);

        var c1 = await GetCsrfTokenAsync();
        var m1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = email, Password = WrongPassword }) };
        m1.Headers.Add("X-CSRF-TOKEN", c1);
        var r1 = await _client.SendAsync(m1);
        var b1 = await r1.Content.ReadAsStringAsync();

        // unknown email
        var c2 = await GetCsrfTokenAsync();
        var m2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = $"unknown_{Guid.NewGuid()}@realestate.com", Password = WrongPassword }) };
        m2.Headers.Add("X-CSRF-TOKEN", c2);
        var r2 = await _client.SendAsync(m2);
        var b2 = await r2.Content.ReadAsStringAsync();

        // locked account: register then fail 5 times to lock, then login with correct password
        var lockEmail = $"lockident_{Guid.NewGuid()}@realestate.com";
        var lockPassword = TestPassword;
        var creg = await GetCsrfTokenAsync();
        var rreg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = lockEmail, Password = lockPassword }) };
        rreg.Headers.Add("X-CSRF-TOKEN", creg);
        await _client.SendAsync(rreg);

        for (int i = 0; i < 5; i++)
        {
            var c = await GetCsrfTokenAsync();
            var m = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            { Content = JsonContent.Create(new { Email = lockEmail, Password = WrongPassword }) };
            m.Headers.Add("X-CSRF-TOKEN", c);
            await _client.SendAsync(m);
        }

        var c3 = await GetCsrfTokenAsync();
        var m3 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = lockEmail, Password = lockPassword }) };
        m3.Headers.Add("X-CSRF-TOKEN", c3);
        var r3 = await _client.SendAsync(m3);
        var b3 = await r3.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, r1.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, r2.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, r3.StatusCode);
        Assert.Equal(b1, b2);
        Assert.Equal(b1, b3);
    }

    private async Task AssertLoginFails(string wrongPassword)
    {
        var email = $"user_{Guid.NewGuid()}@realestate.com";
        var password = TestPassword;
        var csrf = await GetCsrfTokenAsync();
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        r.Headers.Add("X-CSRF-TOKEN", csrf);
        await _client.SendAsync(r);

        var c2 = await GetCsrfTokenAsync();
        var m2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = email, Password = wrongPassword }) };
        m2.Headers.Add("X-CSRF-TOKEN", c2);
        var res = await _client.SendAsync(m2);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // CSRF
    [Fact]
    public async Task Register_MissingCsrfToken_ReturnsBadRequest()
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = "csrf@realestate.com", Password = TestPassword }) };
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Register_CsrfCookieWithoutHeader_ReturnsBadRequest()
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = "csrfcookie@realestate.com", Password = TestPassword }) };
        // trigger cookie set
        await _client.GetAsync("/api/v1/auth/csrf");
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Register_CsrfWrongToken_ReturnsBadRequest()
    {
        await _client.GetAsync("/api/v1/auth/csrf");
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = "csrfwrong@realestate.com", Password = TestPassword }) };
        msg.Headers.Add("X-CSRF-TOKEN", "totally-fake-token");
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Register_CsrfStaleTokenBeforeLogin_ReturnsBadRequest()
    {
        var email = $"stale_{Guid.NewGuid()}@realestate.com";
        var password = TestPassword;
        var oldToken = await GetCsrfTokenAsync();
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        r.Headers.Add("X-CSRF-TOKEN", oldToken);
        await _client.SendAsync(r);

        var newToken = await GetCsrfTokenAsync();
        var login = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        { Content = JsonContent.Create(new { Email = email, Password = password }) };
        login.Headers.Add("X-CSRF-TOKEN", newToken);
        await _client.SendAsync(login);

        // use stale token now while authenticated
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        { Content = JsonContent.Create(new { Email = $"stale2_{Guid.NewGuid()}@realestate.com", Password = TestPassword }) };
        msg.Headers.Add("X-CSRF-TOKEN", oldToken);
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // Rate limit
    [Fact]
    public async Task Login_RateLimit_Returns429()
    {
        // Build a dedicated client with a low limit of 5/min to avoid interference
        // with the shared 100/min limit used by the other tests. Unset the global
        // env var override so the in-memory "5" takes effect.
        Environment.SetEnvironmentVariable("RateLimitOptions__AuthLimit", null);
        try
        {
            var connStr = _sqlContainer.GetConnectionString();
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((context, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = connStr,
                        ["JWT_SIGNING_KEY"] = JwtSigningKey,
                        ["JWT_ISSUER"] = "RealEstatePlatform",
                        ["JWT_AUDIENCE"] = "RealEstatePlatform",
                        ["ADMIN_EMAIL"] = AdminEmail,
                        ["ADMIN_PASSWORD"] = AdminPassword,
                        ["RateLimitOptions:AuthLimit"] = "5"
                    });
                });
            });
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = true
            });

            HttpStatusCode last = HttpStatusCode.OK;
            for (int i = 0; i < 6; i++)
            {
                var csrfRes = await client.GetAsync("/api/v1/auth/csrf");
                var csrfBody = await csrfRes.Content.ReadFromJsonAsync<CsrfResponse>();
                var c = csrfBody?.Token ?? string.Empty;
                var m = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
                { Content = JsonContent.Create(new { Email = $"rl_{Guid.NewGuid()}@realestate.com", Password = WrongPassword }) };
                m.Headers.Add("X-CSRF-TOKEN", c);
                var res = await client.SendAsync(m);
                last = res.StatusCode;
            }
            Assert.Equal(HttpStatusCode.TooManyRequests, last);

            client.Dispose();
            await factory.DisposeAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable("RateLimitOptions__AuthLimit", "100");
        }
    }

    // Rate limit: "auth" policy (5/min) applies only to Login and Register.
    // csrf/me/logout use the "general" policy (100/min), so calling them 10 times
    // with AuthLimit=5 must never return 429.
    [Fact]
    public async Task AuthLimit_AuthOnly_CsrfAndMeNeverReturn429()
    {
        Environment.SetEnvironmentVariable("RateLimitOptions__AuthLimit", null);
        try
        {
            var connStr = _sqlContainer.GetConnectionString();
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((context, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = connStr,
                        ["JWT_SIGNING_KEY"] = JwtSigningKey,
                        ["JWT_ISSUER"] = "RealEstatePlatform",
                        ["JWT_AUDIENCE"] = "RealEstatePlatform",
                        ["ADMIN_EMAIL"] = AdminEmail,
                        ["ADMIN_PASSWORD"] = AdminPassword,
                        ["RateLimitOptions:AuthLimit"] = "5"
                    });
                });
            });
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = true
            });

            try
            {
                for (int i = 0; i < 10; i++)
                {
                    var csrfRes = await client.GetAsync("/api/v1/auth/csrf");
                    Assert.NotEqual(HttpStatusCode.TooManyRequests, csrfRes.StatusCode);

                    var meRes = await client.GetAsync("/api/v1/auth/me");
                    Assert.NotEqual(HttpStatusCode.TooManyRequests, meRes.StatusCode);
                }
            }
            finally
            {
                client.Dispose();
                await factory.DisposeAsync();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("RateLimitOptions__AuthLimit", "100");
        }
    }

    // Logout requires authentication; an anonymous POST /logout must return 401.
    [Fact]
    public async Task Logout_Anonymous_Returns401()
    {
        var csrf = await GetCsrfTokenAsync();
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        msg.Headers.Add("X-CSRF-TOKEN", csrf);
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // Seeder
    [Fact]
    public async Task Seeder_IsSafeToRunTwice_AndSeedsAdmin()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var configuration = sp.GetRequiredService<IConfiguration>();
        await IdentitySeeder.SeedAsync(sp, configuration);
        await IdentitySeeder.SeedAsync(sp, configuration);
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var admin = await db.Users.FirstOrDefaultAsync(u => u.Email == AdminEmail);
        Assert.NotNull(admin);
    }

    private record CsrfResponse(string Token);
    private record UserInfoModel(Guid Id, string Email, IEnumerable<string> Roles);
}