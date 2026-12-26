using Erp.Core.Identity;
using Erp.Infrastructure.Identity;
using Erp.Web.Models;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Controllers
{
    /// <summary>
    /// Sign-in, sign-out and the user's own account. There is no self-registration: logins are created by an administrator from
    /// an employee (Administration > Users) or by HRM when an employee is added.
    /// </summary>
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ErpSignInManager _signInManager;
        private readonly ISecurityLog _log;
        private readonly IUserAdministrationService _admin;

        public AccountController(UserManager<ApplicationUser> userManager, ErpSignInManager signInManager, ISecurityLog log, IUserAdministrationService admin)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _log = log;
            _admin = admin;
        }

        private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

        /// <summary>My account: who I am, my roles and what they let me do.</summary>
        [Authorize, HttpGet]
        public async Task<IActionResult> Index()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            var details = await _admin.GetUserAsync(user.Id);
            return details is null ? Challenge() : View(details);
        }

        [AllowAnonymous, HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            return View(new LoginViewModel());
        }

        [AllowAnonymous, HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid) return View(model);

            var result = await _signInManager.PasswordSignInAsync(model.Email, model.Password, model.RememberMe, lockoutOnFailure: true);
            var user = await _userManager.FindByEmailAsync(model.Email);

            if (result.Succeeded && user is not null)
            {
                user.LastSignInAt = DateTime.UtcNow;
                await _userManager.UpdateAsync(user);
                await _log.WriteAsync(SecurityEventTypes.SignIn, user.Email, ip: Ip);
                if (user.MustChangePassword) return RedirectToAction(nameof(ChangePassword), new { returnUrl });
                // Only a local address: never send the user off to another site after signing in.
                return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
            }

            if (result.IsLockedOut)
            {
                await _log.WriteAsync(SecurityEventTypes.LockedOut, model.Email, details: "Too many wrong passwords.", ip: Ip);
                ModelState.AddModelError(string.Empty, "This login is locked after too many wrong passwords. Try again in 15 minutes, or ask an administrator to unlock it.");
            }
            else if (result.IsNotAllowed && user is not null)
            {
                var reason = await _signInManager.BlockedReasonAsync(user);
                await _log.WriteAsync(SecurityEventTypes.SignInBlocked, model.Email, details: reason, ip: Ip);
                ModelState.AddModelError(string.Empty, "This login cannot be used. Ask an administrator.");
            }
            else
            {
                await _log.WriteAsync(SecurityEventTypes.SignInFailed, model.Email, details: user is null ? "Unknown email." : "Wrong password.", ip: Ip);
                ModelState.AddModelError(string.Empty, "Invalid email or password.");
            }
            return View(model);
        }

        [AllowAnonymous, HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            var name = User.Identity?.Name;
            await _signInManager.SignOutAsync();
            if (name is not null) await _log.WriteAsync(SecurityEventTypes.SignOut, name, ip: Ip);
            return RedirectToAction(nameof(Login));
        }

        [Authorize, HttpGet]
        public async Task<IActionResult> ChangePassword(string? returnUrl = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            ViewData["ReturnUrl"] = returnUrl;
            return View(new ChangePasswordViewModel { Required = user.MustChangePassword });
        }

        [Authorize, HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, string? returnUrl = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is null) return Challenge();
            model.Required = user.MustChangePassword;
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid) return View(model);
            if (model.NewPassword == model.CurrentPassword)
            {
                ModelState.AddModelError(nameof(model.NewPassword), "Choose a password different from the current one.");
                return View(model);
            }

            var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
            if (!result.Succeeded)
            {
                foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
                return View(model);
            }
            user.MustChangePassword = false;
            user.UpdatedAt = DateTime.UtcNow;
            user.UpdatedBy = user.Email;
            await _userManager.UpdateAsync(user);
            await _signInManager.RefreshSignInAsync(user);   // drops the "must change password" claim
            await _log.WriteAsync(SecurityEventTypes.PasswordChanged, user.Email, ip: Ip);
            TempData["Success"] = "Your password was changed.";
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
        }

        [AllowAnonymous, HttpGet]
        public IActionResult AccessDenied() => View();
    }
}
