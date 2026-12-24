using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;

namespace Erp.Modules.Accounting.MappingDto
{
    public static class AccountingMappingExtensions
    {
        public static AccountNodeDto ToNodeDto(this Account a) => new()
        {
            Id = a.Id, ParentId = a.ParentId, Code = a.Code, Name = a.Name, NameBn = a.NameBn, Level = a.Level,
            AccountType = a.AccountType, NormalBalance = a.NormalBalance, IsGroup = a.IsGroup, IsActive = a.IsActive,
            IsBankAccount = a.IsBankAccount, IsCashAccount = a.IsCashAccount, IsControlAccount = a.IsControlAccount,
            IsSystem = a.IsSystem, HasPostings = a.HasPostings, CurrencyCode = a.CurrencyCode, OpeningBalance = a.OpeningBalance
        };

        public static AccountSaveDto ToSaveDto(this Account a) => new()
        {
            Id = a.Id, ParentId = a.ParentId, Code = a.Code, Name = a.Name, NameBn = a.NameBn, IsGroup = a.IsGroup,
            CurrencyCode = a.CurrencyCode, IsBankAccount = a.IsBankAccount, IsCashAccount = a.IsCashAccount,
            IsControlAccount = a.IsControlAccount, TaxCodeId = a.TaxCodeId,
            OpeningBalance = a.OpeningBalance, OpeningBalanceDate = a.OpeningBalanceDate
        };

        public static VoucherDetailDto ToDetailDto(this Voucher v) => new()
        {
            Id = v.Id, VoucherType = v.VoucherType, VoucherNo = v.VoucherNo, VoucherDate = v.VoucherDate,
            Reference = v.Reference, Narration = v.Narration, CurrencyCode = v.CurrencyCode, ExchangeRate = v.ExchangeRate,
            Status = v.Status, IsEditable = v.IsEditable && !v.LockedToSource, IsDeletable = v.IsDeletable,
            SourceModule = v.SourceModule, CreatedBy = v.CreatedBy, CreatedAt = v.CreatedAt,
            TotalDebit = v.TotalDebit, TotalCredit = v.TotalCredit,
            SubmittedBy = v.SubmittedBy, ApprovedBy = v.ApprovedBy, PostedBy = v.PostedBy, PostedAt = v.PostedAt,
            RejectionReason = v.RejectionReason, ReversesVoucherId = v.ReversesVoucherId, ReversedByVoucherId = v.ReversedByVoucherId,
            Lines = v.Lines.OrderBy(l => l.LineNo).Select(l => new VoucherLineDto
            {
                LineNo = l.LineNo, AccountId = l.AccountId, AccountCode = l.Account?.Code, AccountName = l.Account?.Name,
                Debit = l.Debit, Credit = l.Credit, Narration = l.Narration, CostCenter = l.CostCenter, PartyId = l.PartyId,
                TaxCodeId = l.TaxCodeId, IsTaxLine = l.IsTaxLine, TaxBase = l.TaxBase, TaxRate = l.TaxRate
            }).ToList()
        };

        public static FiscalPeriodDto ToDto(this FiscalPeriod p) => new()
        {
            Id = p.Id, PeriodNumber = p.PeriodNumber, Name = p.Name, StartDate = p.StartDate, EndDate = p.EndDate,
            Status = p.Status, StatusChangedBy = p.StatusChangedBy, StatusChangedAt = p.StatusChangedAt, StatusReason = p.StatusReason
        };

        public static FiscalYearDto ToDto(this FiscalYear y) => new()
        {
            Id = y.Id, Name = y.Name, StartDate = y.StartDate, EndDate = y.EndDate, IsClosed = y.IsClosed,
            ClosedAt = y.ClosedAt, ClosedBy = y.ClosedBy, ClosingVoucherId = y.ClosingVoucherId,
            Periods = y.Periods.OrderBy(p => p.PeriodNumber).Select(p => p.ToDto()).ToList()
        };
    }
}
