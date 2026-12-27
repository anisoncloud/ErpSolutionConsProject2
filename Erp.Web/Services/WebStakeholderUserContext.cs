using System.Security.Claims;
using Erp.Modules.Stakeholders.Security;
using Erp.Modules.Stakeholders.Services;

namespace Erp.Web.Services
{
    /// <summary>The current HTTP user as seen by Stakeholders.</summary>
    public class WebStakeholderUserContext : IStakeholderUserContext
    {
        private readonly IHttpContextAccessor _http;
        public WebStakeholderUserContext(IHttpContextAccessor http) => _http = http;

        private ClaimsPrincipal? User => _http.HttpContext?.User;
        public Guid? UserId => Guid.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        public string? UserName => User?.Identity?.Name;
        public bool HasPermission(string permission) => User?.HasClaim(StakeholderPermissions.ClaimType, permission) ?? false;
    }
}
