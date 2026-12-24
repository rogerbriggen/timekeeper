using System.Security.Claims;

namespace Timekeeper.Server.Auth;

public interface ICurrentUser
{
    string UserId { get; }
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string UserId => accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("There is no authenticated user.");
}
