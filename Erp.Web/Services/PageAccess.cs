using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Erp.Web.Services
{
    /// <summary>
    /// Whether a user can open a page, read from the page's own [Authorize] attributes. The menu, the home page and links between
    /// sections all ask here, so they never offer a page that would be refused.
    /// </summary>
    public class PageAccess
    {
        private readonly IActionDescriptorCollectionProvider _actions;
        private readonly IAuthorizationPolicyProvider _policies;
        private readonly IAuthorizationService _authorization;
        private readonly ConcurrentDictionary<string, (bool Found, AuthorizationPolicy? Policy)> _cache = new(StringComparer.OrdinalIgnoreCase);

        public PageAccess(IActionDescriptorCollectionProvider actions, IAuthorizationPolicyProvider policies, IAuthorizationService authorization)
        {
            _actions = actions;
            _policies = policies;
            _authorization = authorization;
        }

        public async Task<bool> CanOpenAsync(ClaimsPrincipal user, string? area, string controller, string action)
        {
            if (user.Identity?.IsAuthenticated != true || !user.InSection(area, controller)) return false;
            var key = $"{area}/{controller}/{action}";
            if (!_cache.TryGetValue(key, out var page)) _cache[key] = page = await FindAsync(area ?? "", controller, action);
            return page.Found && (page.Policy is null || (await _authorization.AuthorizeAsync(user, null, page.Policy)).Succeeded);
        }

        private async Task<(bool, AuthorizationPolicy?)> FindAsync(string area, string controller, string action)
        {
            static bool Same(string? a, string b) => string.Equals(a ?? "", b, StringComparison.OrdinalIgnoreCase);
            var page = _actions.ActionDescriptors.Items.OfType<ControllerActionDescriptor>().FirstOrDefault(d =>
                Same(d.ControllerName, controller) && Same(d.ActionName, action) && Same(d.RouteValues.TryGetValue("area", out var a) ? a : "", area)
                && (d.ActionConstraints?.OfType<HttpMethodActionConstraint>().All(c => c.HttpMethods.Contains("GET")) ?? true));
            if (page is null) return (false, null);
            return (true, await AuthorizationPolicy.CombineAsync(_policies, page.EndpointMetadata.OfType<IAuthorizeData>()));
        }
    }

    /// <summary>
    /// A link only for those who can open it: <c>if-allowed="text"</c> leaves the words without the link for the others,
    /// <c>if-allowed="hide"</c> leaves nothing.
    /// </summary>
    [HtmlTargetElement("a", Attributes = "if-allowed")]
    public class IfAllowedTagHelper : TagHelper
    {
        private readonly PageAccess _access;
        public IfAllowedTagHelper(PageAccess access) => _access = access;

        [HtmlAttributeName("if-allowed")] public string Otherwise { get; set; } = "hide";
        [HtmlAttributeName("asp-area")] public string? Area { get; set; }
        [HtmlAttributeName("asp-controller")] public string? Controller { get; set; }
        [HtmlAttributeName("asp-action")] public string? Action { get; set; }
        [HtmlAttributeNotBound, ViewContext] public ViewContext ViewContext { get; set; } = null!;

        public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
        {
            string? Here(string key) => ViewContext.RouteData.Values[key] as string;
            if (await _access.CanOpenAsync(ViewContext.HttpContext.User, Area ?? Here("area"), Controller ?? Here("controller") ?? "", Action ?? Here("action") ?? "Index")) return;
            if (Otherwise == "text") output.TagName = null;
            else output.SuppressOutput();
        }
    }
}
