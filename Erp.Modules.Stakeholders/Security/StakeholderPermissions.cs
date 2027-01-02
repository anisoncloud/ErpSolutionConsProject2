namespace Erp.Modules.Stakeholders.Security
{
    /// <summary>Permission names; each is an authorization policy satisfied by a role claim of type <see cref="ClaimType"/>.</summary>
    public static class StakeholderPermissions
    {
        public const string ClaimType = "permission";
        /// <summary>The standard role of an outside stakeholder's login.</summary>
        public const string PortalRole = "Stakeholder";

        public const string StakeholderView = "STK.Stakeholder.View";
        /// <summary>Profiles and monthly plans.</summary>
        public const string StakeholderManage = "STK.Stakeholder.Manage";

        public const string EntryView = "STK.Entry.View";
        /// <summary>Draft opening balances, deposits and withdrawals.</summary>
        public const string EntryManage = "STK.Entry.Manage";
        /// <summary>Posting opening balances and deposits (sends their journals to Accounting) and reversing them.</summary>
        public const string EntryPost = "STK.Entry.Post";
        /// <summary>Approving (posting) withdrawals and reversing them.</summary>
        public const string WithdrawalApprove = "STK.Withdrawal.Approve";

        public const string SetupManage = "STK.Setup.Manage";

        /// <summary>The stakeholder's own pages: only the record linked to the signed-in user, whoever that is.</summary>
        public const string PortalOwn = "STK.Portal.Own";
        /// <summary>
        /// Sending in one's own deposits with a slip. No standard role holds it: for now the office enters every deposit. Ticking it for
        /// the Stakeholder role turns it on.
        /// </summary>
        public const string PortalDeposit = "STK.Portal.Deposit";

        public static readonly IReadOnlyList<string> All = new[]
        {
            StakeholderView, StakeholderManage, EntryView, EntryManage, EntryPost, WithdrawalApprove, SetupManage, PortalOwn, PortalDeposit
        };
    }
}
