using System.Security.Claims;
using Identity.Core.Abstractions;
using Identity.Core.DTOs;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class AuthController : ControllerBase
{
    private readonly IIdentityService _identityService;
    private readonly IAntiforgery _antiforgery;

    public AuthController(IIdentityService identityService, IAntiforgery antiforgery)
    {
        _identityService = identityService;
        _antiforgery = antiforgery;
    }

    [EnableRateLimiting("general")]
    [HttpGet("csrf")]
    public IActionResult GetCsrfToken()
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { token = tokens.RequestToken });
    }

    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        await ValidateCsrfTokenAsync();

        var (success, errors) = await _identityService.RegisterAsync(request);
        if (!success)
        {
            if (errors.Any(e => e.Contains("already taken") || e.Contains("already in use")))
            {
                return Conflict(new ProblemDetails
                {
                    Title = "Registration Failed",
                    Detail = "Email is already in use.",
                    Status = StatusCodes.Status409Conflict
                });
            }

            return BadRequest(new ProblemDetails
            {
                Title = "Validation Failed",
                Detail = string.Join("; ", errors),
                Status = StatusCodes.Status400BadRequest
            });
        }

        return StatusCode(StatusCodes.Status201Created, new AuthResponse("User registered successfully."));
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        await ValidateCsrfTokenAsync();

        var (success, userId, token) = await _identityService.LoginAsync(request);
        if (!success || token == null)
        {
            return Unauthorized(new ProblemDetails
            {
                Title = "Authentication Failed",
                Detail = "Invalid email or password.",
                Status = StatusCodes.Status401Unauthorized
            });
        }

        Response.Cookies.Append("access_token", token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Expires = DateTimeOffset.UtcNow.AddMinutes(15)
        });

        return Ok(new AuthResponse("Logged in successfully."));
    }

    [Authorize]
    [EnableRateLimiting("general")]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await ValidateCsrfTokenAsync();

        Response.Cookies.Delete("access_token");
        Response.Cookies.Delete(".AspNetCore.Antiforgery"); // Default antiforgery cookie name

        return NoContent();
    }

    [Authorize]
    [EnableRateLimiting("general")]
    [HttpGet("me")]
    public async Task<IActionResult> GetMe()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (userIdClaim == null || !Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized();
        }

        var userInfo = await _identityService.GetCurrentUserAsync(userId);
        if (userInfo == null)
        {
            return NotFound();
        }

        return Ok(userInfo);
    }

    private async Task ValidateCsrfTokenAsync()
    {
        // CSRF protection: require X-CSRF-TOKEN header on all non-GET requests.
        // ValidateRequestAsync alone allows requests that have neither the antiforgery
        // cookie nor the X-CSRF-TOKEN header (e.g. JSON POST without any cookie), which
        // would bypass CSRF protection entirely. Explicitly require the header first.
        if (!HttpContext.Request.Headers.ContainsKey("X-CSRF-TOKEN"))
        {
            throw new AntiforgeryValidationException("CSRF token missing.");
        }

        // Require X-CSRF-TOKEN header validation for non-GET/HEAD endpoints
        await _antiforgery.ValidateRequestAsync(HttpContext);
    }
}
