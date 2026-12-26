using System.Security.Claims;
using Erp.Modules.Construction.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Erp.Web.Services
{
    public static class RegisterOnlyUser
    {
        /// <summary>HRM checks these roles by name, so someone holding one has work outside the register.</summary>
        private static readonly string[] OtherWork = { "Admin", "HR", "Manager" };

        /// <summary>Someone whose only work in the system is the material register (the Site Incharge role).</summary>
        public static bool IsRegisterOnly(this ClaimsPrincipal user) =>
            user.Identity?.IsAuthenticated == true
            && ConstructionPermissions.IsRegisterOnly(user.FindAll(ConstructionPermissions.ClaimType).Select(c => c.Value))
            && !OtherWork.Any(user.IsInRole);
    }

    /// <summary>
    /// Holds a register-only user to the material register and their own account pages. Needed because HRM, CRM and Projects have
    /// no permissions of their own: any signed-in user could open them by address.
    /// </summary>
    public class RegisterOnlyFilter : IAsyncActionFilter
    {
        public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (!context.HttpContext.User.IsRegisterOnly()) return next();

            var area = context.RouteData.Values["area"] as string ?? "";
            var controller = context.RouteData.Values["controller"] as string ?? "";
            var action = context.RouteData.Values["action"] as string ?? "";
            bool Is(string a, string c) => string.Equals(area, a, StringComparison.OrdinalIgnoreCase) && string.Equals(controller, c, StringComparison.OrdinalIgnoreCase);

            if (Is("Construction", "MaterialRegister") || Is("", "Account")) return next();
            if (Is("", "Home"))
            {
                if (!string.Equals(action, "Index", StringComparison.OrdinalIgnoreCase)) return next();   // the error and privacy pages
                context.Result = new RedirectToActionResult("Index", "MaterialRegister", new { area = "Construction" });
                return Task.CompletedTask;
            }
            context.Result = context.HttpContext.Request.Path.StartsWithSegments("/api")
                ? new StatusCodeResult(StatusCodes.Status403Forbidden)
                : new RedirectToActionResult("AccessDenied", "Account", new { area = "" });
            return Task.CompletedTask;
        }
    }
}
