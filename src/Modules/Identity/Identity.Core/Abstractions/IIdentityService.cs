using Identity.Core.DTOs;

namespace Identity.Core.Abstractions;

public interface IIdentityService
{
    Task<(bool Success, IEnumerable<string> Errors)> RegisterAsync(RegisterRequest request);
    Task<(bool Success, Guid? UserId, string? Token)> LoginAsync(LoginRequest request);
    Task<UserInfo?> GetCurrentUserAsync(Guid userId);
}
