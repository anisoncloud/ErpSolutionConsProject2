namespace Erp.Modules.Construction.Enums
{
    public enum ProjectStatus
    {
        Planning = 0,
        Running = 1,
        OnHold = 2,
        Completed = 3
    }

    /// <summary>Posting sends the draft journal to Accounting.</summary>
    public enum SiteExpenseStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }

    public enum WorkOrderStatus { Open = 1, Completed = 2, Cancelled = 3 }

    /// <summary>A bill raises what is owed to the contractor; a payment lowers it.</summary>
    public enum ContractorTransactionKind { Bill = 1, Payment = 2 }

    public enum ContractorTransactionStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }

    /// <summary>Received: written on site. Entered: the office has entered the goods in the system.</summary>
    public enum MaterialRegisterStatus { Received = 1, Entered = 2, Cancelled = 3 }

    /// <summary>Salary sheets and staff advances.</summary>
    public enum SalarySheetStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }
}
