using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Infrastructure.Data;
using Erp.Modules.HRM.Entities;
using Erp.Modules.Stakeholders.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erp.Web.Services
{
    /// <summary>
    /// Refuses sign-in to a disabled or deleted user, and to a user whose HRM employee is inactive or deleted (the employee left),
    /// however the employee was deactivated. Open sessions of such users end at the next security-stamp check.
    /// </summary>
    public class ErpSignInManager : SignInManager<ApplicationUser>
    {
        private readonly AppDbContext _db;

        public ErpSignInManager(UserManager<ApplicationUser> userManager, IHttpContextAccessor contextAccessor,
            IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory, IOptions<IdentityOptions> optionsAccessor,
            ILogger<SignInManager<ApplicationUser>> logger, IAuthenticationSchemeProvider schemes, IUserConfirmation<ApplicationUser> confirmation,
            AppDbContext db)
            : base(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
        {
            _db = db;
        }

        /// <summary>Why this user may not sign in, or null when they may.</summary>
        public async Task<string?> BlockedReasonAsync(ApplicationUser user)
        {
            if (user.IsDeleted) return "The login was deleted.";
            if (!user.IsActive) return "The login is disabled.";
            var employee = await _db.Set<Employee>().AsNoTracking().Where(e => e.UserId == user.Id)
                .Select(e => new { e.IsActive, e.IsDeleted }).FirstOrDefaultAsync();
            if (employee is not null && (!employee.IsActive || employee.IsDeleted)) return "The employee is no longer active.";
            return null;
        }

        public override async Task<bool> CanSignInAsync(ApplicationUser user) =>
            await BlockedReasonAsync(user) is null && await base.CanSignInAsync(user);

        public override async Task<ApplicationUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal)
        {
            var user = await base.ValidateSecurityStampAsync(principal);
            return user is not null && await BlockedReasonAsync(user) is null ? user : null;
        }
    }

    /// <summary>Adds the claims the app reads on every request without going to the database.</summary>
    public class ErpClaimsPrincipalFactory : UserClaimsPrincipalFactory<ApplicationUser, ApplicationRole>
    {
        public const string MustChangePasswordClaim = "must_change_password";
        public const string FullNameClaim = "full_name";
        /// <summary>The login of a stakeholder who is not an employee. It holds them to their own pages even if their role is taken away.</summary>
        public const string OutsideStakeholderClaim = "outside_stakeholder";
        private readonly AppDbContext _db;

        public ErpClaimsPrincipalFactory(UserManager<ApplicationUser> userManager, RoleManager<ApplicationRole> roleManager, IOptions<IdentityOptions> options, AppDbContext db)
            : base(userManager, roleManager, options) => _db = db;

        protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
        {
            var identity = await base.GenerateClaimsAsync(user);
            if (user.MustChangePassword) identity.AddClaim(new Claim(MustChangePasswordClaim, "true"));
            if (!string.IsNullOrWhiteSpace(user.FullName)) identity.AddClaim(new Claim(FullNameClaim, user.FullName));
            if (await _db.Set<Employee>().AnyAsync(e => e.UserId == user.Id && !e.IsDeleted))
                identity.AddClaim(new Claim(Erp.Core.Security.SectionPermissions.EmployeeClaim, "true"));
            else if (await _db.Set<Stakeholder>().AnyAsync(s => s.UserId == user.Id))
                identity.AddClaim(new Claim(OutsideStakeholderClaim, "true"));
            return identity;
        }
    }
}
