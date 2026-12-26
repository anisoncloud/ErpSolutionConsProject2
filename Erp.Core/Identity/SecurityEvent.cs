namespace Erp.Core.Identity
{
    /// <summary>One entry of the security log: sign-ins, password changes, and changes to users and roles. Append-only.</summary>
    public class SecurityEvent
    {
        public long Id { get; set; }
        public DateTime At { get; set; } = DateTime.UtcNow;
        /// <summary>See <see cref="SecurityEventTypes"/>.</summary>
        public string Type { get; set; } = string.Empty;
        /// <summary>Who did it (the signed-in user), or the name typed at a failed sign-in.</summary>
        public string? Actor { get; set; }
        /// <summary>The user the event is about, when it is not the actor.</summary>
        public string? TargetUser { get; set; }
        public string? TargetRole { get; set; }
        public string? Details { get; set; }
        public string? IpAddress { get; set; }
    }

    public static class SecurityEventTypes
    {
        public const string SignIn = "SignIn";
        public const string SignInFailed = "SignInFailed";
        public const string SignInBlocked = "SignInBlocked";
        public const string LockedOut = "LockedOut";
        public const string SignOut = "SignOut";
        public const string PasswordChanged = "PasswordChanged";
        public const string PasswordReset = "PasswordReset";
        public const string UserCreated = "UserCreated";
        public const string UserEnabled = "UserEnabled";
        public const string UserDisabled = "UserDisabled";
        public const string UserUnlocked = "UserUnlocked";
        /// <summary>The email a user signs in with was changed.</summary>
        public const string EmailChanged = "EmailChanged";
        public const string RolesChanged = "RolesChanged";
        public const string RoleCreated = "RoleCreated";
        public const string RoleUpdated = "RoleUpdated";
        public const string RoleDeleted = "RoleDeleted";

        public static readonly IReadOnlyList<string> All = new[]
        {
            SignIn, SignInFailed, SignInBlocked, LockedOut, SignOut, PasswordChanged, PasswordReset,
            UserCreated, UserEnabled, UserDisabled, UserUnlocked, EmailChanged, RolesChanged, RoleCreated, RoleUpdated, RoleDeleted
        };
    }
}
