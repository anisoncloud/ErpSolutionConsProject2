using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;

namespace Erp.Modules.Accounting.Services
{
    public interface IPartyService
    {
        Task<List<PartyDto>> ListAsync(PartyKind kind, bool activeOnly = false);
        Task<PartyDto?> GetAsync(int id);
        Task<int> SaveAsync(PartyDto dto);
        Task SetActiveAsync(int id, bool active);
        Task<PartyStatementDto?> GetStatementAsync(int id);
        Task<AgingReportDto> GetAgingAsync(PartyKind kind, DateTime asOf);
        /// <summary>Outstanding charges of a party, oldest first (for the allocation picker).</summary>
        Task<List<OpenItemDto>> GetOutstandingChargesAsync(int partyId);
        /// <summary>Matches an unallocated credit (advance, credit note) to a charge after the fact.</summary>
        Task AllocateAsync(ManualAllocationDto dto);
        /// <summary>Removes an applied match: both documents get the amount back as outstanding. The ledger does not change.</summary>
        Task RemoveMatchAsync(int allocationId);
        /// <summary>Control accounts a party of this kind may use.</summary>
        Task<List<AccountNodeDto>> GetControlAccountsAsync(PartyKind kind);
    }

    public class PartyService : IPartyService
    {
        private const string Entity = "Party";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;

        public PartyService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
        }

        public async Task<List<PartyDto>> ListAsync(PartyKind kind, bool activeOnly = false)
        {
            var parties = (await _uow.Parties.ListAsync(_user.CompanyId, kind)).Where(p => !activeOnly || p.IsActive).ToList();
            var items = await _uow.OpenItems.ListAsync(_user.CompanyId, kind, onlyOutstanding: true);
            var balances = items.GroupBy(i => i.PartyId).ToDictionary(g => g.Key, g => g.Sum(i => i.IsCharge ? i.OutstandingAmount : -i.OutstandingAmount));
            return parties.Select(p => ToDto(p, balances.GetValueOrDefault(p.Id))).ToList();
        }

        public async Task<PartyDto?> GetAsync(int id)
        {
            var party = await _uow.Parties.GetAsync(id, _user.CompanyId);
            if (party is null) return null;
            var items = await _uow.OpenItems.ListAsync(_user.CompanyId, partyId: id, onlyOutstanding: true);
            return ToDto(party, items.Sum(i => i.IsCharge ? i.OutstandingAmount : -i.OutstandingAmount));
        }

        public async Task<int> SaveAsync(PartyDto dto)
        {
            _user.Require(AccountingPermissions.AccountManage);
            var control = (await _uow.Accounts.ListAsync(_user.CompanyId)).FirstOrDefault(a => a.Id == dto.ControlAccountId)
                          ?? throw new AccountingDomainException("Choose the control account.");
            var code = (dto.Code ?? string.Empty).Trim();

            if (dto.Id == 0)
            {
                if (await _uow.Parties.CodeExistsAsync(_user.CompanyId, dto.Kind, code))
                    throw new AccountingDomainException($"The code '{code.ToUpperInvariant()}' is already used.");
                var party = Party.Create(_user.CompanyId, dto.Kind, code, dto.Name, control, _user.UserName);
                Apply(party, dto, control, hasDocuments: false);
                await _uow.Parties.AddAsync(party);
                await _uow.SaveChangesAsync();
                await _audit.LogAsync("Create", Entity, party.Id, after: Snapshot(party));
                await _uow.SaveChangesAsync();
                return party.Id;
            }

            var existing = await _uow.Parties.GetAsync(dto.Id, _user.CompanyId) ?? throw new AccountingDomainException("The party was not found.");
            if (await _uow.Parties.CodeExistsAsync(_user.CompanyId, existing.Kind, code, existing.Id))
                throw new AccountingDomainException($"The code '{code.ToUpperInvariant()}' is already used.");
            var before = Snapshot(existing);
            var hasDocuments = (await _uow.OpenItems.ListAsync(_user.CompanyId, partyId: existing.Id)).Count > 0;
            Apply(existing, dto, control, hasDocuments);
            await _audit.LogAsync("Update", Entity, existing.Id, before, Snapshot(existing));
            await _uow.SaveChangesAsync();
            return existing.Id;
        }

        public async Task SetActiveAsync(int id, bool active)
        {
            _user.Require(AccountingPermissions.AccountManage);
            var party = await _uow.Parties.GetAsync(id, _user.CompanyId) ?? throw new AccountingDomainException("The party was not found.");
            var before = Snapshot(party);
            party.SetActive(active, _user.UserName);
            await _audit.LogAsync(active ? "Activate" : "Deactivate", Entity, id, before, Snapshot(party));
            await _uow.SaveChangesAsync();
        }

        public async Task<PartyStatementDto?> GetStatementAsync(int id)
        {
            var party = await GetAsync(id);
            if (party is null) return null;
            var items = await _uow.OpenItems.ListAsync(_user.CompanyId, partyId: id, onlyOutstanding: true);
            return new PartyStatementDto { Party = party, Items = items.Select(i => ToDto(i, DateTime.Today)).ToList() };
        }

        public async Task<AgingReportDto> GetAgingAsync(PartyKind kind, DateTime asOf)
        {
            _user.Require(AccountingPermissions.ReportView);
            asOf = asOf.Date;
            // Items hold their current state: allocations made after asOf are not rewound, so the report is exact for today.
            var items = (await _uow.OpenItems.ListAsync(_user.CompanyId, kind, onlyOutstanding: true)).Where(i => i.DocumentDate <= asOf).ToList();
            var rows = new List<AgingRowDto>();
            foreach (var g in items.GroupBy(i => i.PartyId).OrderBy(g => g.First().Party!.Code))
            {
                var row = new AgingRowDto { PartyId = g.Key, PartyName = $"{g.First().Party!.Code} {g.First().Party!.Name}" };
                foreach (var i in g)
                {
                    var amount = i.OutstandingAmount;
                    if (!i.IsCharge) { row.Advances += amount; continue; }
                    var late = (asOf - i.DueDate).Days;
                    if (late <= 0) row.NotDue += amount;
                    else if (late <= 30) row.Days1To30 += amount;
                    else if (late <= 60) row.Days31To60 += amount;
                    else if (late <= 90) row.Days61To90 += amount;
                    else row.Over90 += amount;
                }
                rows.Add(row);
            }

            // Control-account balance from the ledger up to asOf (receivable: debit - credit; payable: credit - debit).
            // GetTotalsAsync reports everything before `from` as the opening balance.
            var controlIds = (await _uow.Parties.ListAsync(_user.CompanyId, kind)).Select(p => p.ControlAccountId).Distinct().ToList();
            decimal control = 0;
            foreach (var accountId in controlIds)
            {
                var t = (await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, asOf.AddDays(1), asOf.AddDays(1), accountId)).FirstOrDefault();
                if (t is null) continue;
                var net = t.OpenDebit - t.OpenCredit;
                control += kind == PartyKind.Customer ? net : -net;
            }
            return new AgingReportDto { Kind = kind, AsOf = asOf, Rows = rows, ControlAccountBalance = control };
        }

        public async Task<List<OpenItemDto>> GetOutstandingChargesAsync(int partyId) =>
            (await _uow.OpenItems.ListAsync(_user.CompanyId, partyId: partyId, onlyOutstanding: true))
                .Where(i => i.IsCharge).Select(i => ToDto(i, DateTime.Today)).ToList();

        public async Task AllocateAsync(ManualAllocationDto dto)
        {
            _user.Require(AccountingPermissions.VoucherPost);
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                var credit = await _uow.OpenItems.GetAsync(dto.CreditItemId, _user.CompanyId) ?? throw new AccountingDomainException("The credit was not found.");
                var charge = await _uow.OpenItems.GetAsync(dto.ChargeItemId, _user.CompanyId) ?? throw new AccountingDomainException("The invoice/bill was not found.");
                var allocation = Allocation.Manual(_user.CompanyId, credit, charge, dto.Amount, DateTime.Today, _user.UserName);
                await _uow.Allocations.AddAsync(allocation);
                await _uow.SaveChangesAsync();
                await _audit.LogAsync("Allocate", "OpenItem", charge.Id, after: new { credit = credit.VoucherNo, charge = charge.VoucherNo, dto.Amount });
                await _uow.SaveChangesAsync();
            });
        }

        public async Task RemoveMatchAsync(int allocationId)
        {
            _user.Require(AccountingPermissions.VoucherPost);
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                var match = await _uow.Allocations.FirstOrDefaultAsync(a => a.Id == allocationId && a.IsApplied && !a.IsDeleted && a.CompanyId == _user.CompanyId)
                            ?? throw new AccountingDomainException("The match was not found. It may already have been removed.");
                var credit = await _uow.OpenItems.GetAsync(match.CreditItemId ?? 0, _user.CompanyId) ?? throw new AccountingDomainException("The credit was not found.");
                var charge = await _uow.OpenItems.GetAsync(match.ChargeItemId, _user.CompanyId) ?? throw new AccountingDomainException("The invoice/bill was not found.");
                var creditVoucher = await _uow.Vouchers.GetByIdAsync(credit.VoucherId);
                if (creditVoucher?.ReversedByVoucherId == charge.VoucherId || creditVoucher?.ReversesVoucherId == charge.VoucherId)
                    throw new AccountingDomainException("This match joins a voucher to its reversal and cannot be removed.");
                match.Unapply(credit, charge);
                match.UpdatedBy = _user.UserName;
                match.UpdatedAt = DateTime.UtcNow;
                await _audit.LogAsync("RemoveMatch", "OpenItem", charge.Id, before: new { credit = credit.VoucherNo, charge = charge.VoucherNo, match.Amount });
                await _uow.SaveChangesAsync();
            });
        }

        public async Task<List<AccountNodeDto>> GetControlAccountsAsync(PartyKind kind)
        {
            var type = kind == PartyKind.Customer ? AccountType.Asset : AccountType.Liability;
            return (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.IsControlAccount && !a.IsGroup && a.IsActive && a.AccountType == type)
                .OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList();
        }

        private void Apply(Party party, PartyDto d, Account control, bool hasDocuments) =>
            party.Update(d.Code, d.Name, control, d.ContactPerson, d.Phone, d.Email, d.Address, d.Tin, d.Bin, d.CreditLimit, d.PaymentTermsDays, _user.UserName, hasDocuments);

        private static PartyDto ToDto(Party p, decimal balance) => new()
        {
            Id = p.Id, Kind = p.Kind, Code = p.Code, Name = p.Name, ContactPerson = p.ContactPerson, Phone = p.Phone, Email = p.Email,
            Address = p.Address, Tin = p.Tin, Bin = p.Bin, CreditLimit = p.CreditLimit, PaymentTermsDays = p.PaymentTermsDays,
            ControlAccountId = p.ControlAccountId, ControlAccountName = p.ControlAccount is null ? null : $"{p.ControlAccount.Code} {p.ControlAccount.Name}",
            IsActive = p.IsActive, CrmCompanyId = p.CrmCompanyId, Balance = balance
        };

        private static OpenItemDto ToDto(OpenItem i, DateTime today) => new()
        {
            Id = i.Id, PartyId = i.PartyId, PartyName = i.Party?.Name, VoucherId = i.VoucherId, VoucherNo = i.VoucherNo, VoucherType = i.VoucherType,
            DocumentDate = i.DocumentDate, DueDate = i.DueDate, IsCharge = i.IsCharge, OriginalAmount = i.OriginalAmount,
            OutstandingAmount = i.OutstandingAmount, Status = i.StatusAt(today), DaysOverdue = i.IsCharge ? Math.Max(0, (today - i.DueDate).Days) : 0
        };

        private static object Snapshot(Party p) => new { p.Kind, p.Code, p.Name, p.ControlAccountId, p.CreditLimit, p.PaymentTermsDays, p.IsActive, p.Tin, p.Bin };
    }
}
