using System.Security.Claims;
using Erp.Modules.Construction.Security;
using Erp.Modules.Stakeholders.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Erp.Web.Services
{
    /// <summary>
    /// Users who belong to one section of the system: a site incharge who only keeps the material register, and an outside
    /// stakeholder who only sees their own deposits.
    /// </summary>
    public static class SectionOnlyUser
    {
        private const string Permission = ConstructionPermissions.ClaimType;

        /// <summary>HRM checks these roles by name, so someone holding one has work outside a single section.</summary>
        private static readonly string[] OtherWork = { "Admin", "HR", "Manager" };

        private static List<string> WorkPermissions(ClaimsPrincipal user) =>
            user.FindAll(Permission).Select(c => c.Value).Where(p => p is not (StakeholderPermissions.PortalOwn or StakeholderPermissions.PortalDeposit)).ToList();

        /// <summary>Someone whose only work in the system is the material register (the Site Incharge role), stakeholder or not.</summary>
        public static bool IsRegisterOnly(this ClaimsPrincipal user) =>
            user.Identity?.IsAuthenticated == true && ConstructionPermissions.IsRegisterOnly(WorkPermissions(user)) && !OtherWork.Any(user.IsInRole);

        /// <summary>
        /// A stakeholder with no work here: by their role or permission, or by the login having been made for a stakeholder record (so
        /// taking the role away does not open the rest). Staff, who hold the Employee role or any other permission, are not held.
        /// </summary>
        public static bool IsStakeholderOnly(this ClaimsPrincipal user) =>
            user.Identity?.IsAuthenticated == true
            && (user.HasClaim(ErpClaimsPrincipalFactory.OutsideStakeholderClaim, "true") || user.IsInRole(StakeholderPermissions.PortalRole)
                || user.HasClaim(Permission, StakeholderPermissions.PortalOwn))
            && WorkPermissions(user).Count == 0 && !OtherWork.Any(user.IsInRole) && !user.IsInRole("Employee");

        /// <summary>False for a page outside the section such a user is held to. Everyone else is decided by the page's own policy.</summary>
        public static bool InSection(this ClaimsPrincipal user, string? area, string? controller)
        {
            var register = user.IsRegisterOnly();
            if (!register && !user.IsStakeholderOnly()) return true;
            bool Is(string a, string c) => string.Equals(area ?? "", a, StringComparison.OrdinalIgnoreCase) && string.Equals(controller, c, StringComparison.OrdinalIgnoreCase);
            // The stakeholder pages check their own permission, so a site incharge who is a stakeholder too can open them.
            return Is("", "Account") || Is("", "Home") || Is("Stakeholders", "My") || (register && Is("Construction", "MaterialRegister"));
        }
    }

    /// <summary>
    /// Holds such a user to their section and their own account pages, also where a page would let them in for another reason (a site
    /// incharge is an employee too, and would reach their own HRM profile).
    /// </summary>
    public class SectionOnlyFilter : IAsyncActionFilter
    {
        public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var user = context.HttpContext.User;
            var register = user.IsRegisterOnly();
            if (!register && !user.IsStakeholderOnly()) return next();

            var area = context.RouteData.Values["area"] as string ?? "";
            var controller = context.RouteData.Values["controller"] as string ?? "";
            var action = context.RouteData.Values["action"] as string ?? "";
            if (user.InSection(area, controller))
            {
                // Their section is their home page; the error and privacy pages stay open.
                if (area != "" || !string.Equals(controller, "Home", StringComparison.OrdinalIgnoreCase) || !string.Equals(action, "Index", StringComparison.OrdinalIgnoreCase)) return next();
                context.Result = register
                    ? new RedirectToActionResult("Index", "MaterialRegister", new { area = "Construction" })
                    : new RedirectToActionResult("Index", "My", new { area = "Stakeholders" });
                return Task.CompletedTask;
            }
            context.Result = context.HttpContext.Request.Path.StartsWithSegments("/api")
                ? new StatusCodeResult(StatusCodes.Status403Forbidden)
                : new RedirectToActionResult("AccessDenied", "Account", new { area = "" });
            return Task.CompletedTask;
        }
    }
}
