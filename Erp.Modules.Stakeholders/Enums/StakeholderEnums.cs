namespace Erp.Modules.Stakeholders.Enums
{
    /// <summary>What a stakeholder's account holds. Only refundable deposits for now; shares and project investments come later.</summary>
    public enum StakeholderAccountKind { Deposit = 1 }

    public enum EntryType { Opening = 1, Deposit = 2, Withdrawal = 3 }

    public enum EntryStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }

    /// <summary>What a deposit pays for.</summary>
    public enum DepositUse
    {
        /// <summary>Not for the monthly plan: an open deposit, or something extra.</summary>
        Extra = 1,
        /// <summary>The monthly plan, the oldest unpaid month first, then months in advance.</summary>
        OldestDues = 2,
        /// <summary>The monthly plan, the chosen months first; anything left goes to the oldest unpaid month.</summary>
        ChosenMonths = 3
    }

    public enum PaymentMethod { Cash = 1, BankTransfer = 2, Cheque = 3, MobileBanking = 4 }

    public enum DueStatus { Paid = 1, Due = 2, Overdue = 3, Upcoming = 4 }
}
