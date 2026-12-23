using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// Everything the voucher workflow needs for customer/supplier documents: choosing and validating the party,
    /// keeping the draft's allocation intentions, creating the open item at posting, matching credits to charges, and the
    /// guards around reversal. Runs on the caller's unit of work, so it takes part in the posting transaction.
    /// </summary>
    internal class PartyPosting
    {
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;

        public PartyPosting(IAccountingUnitOfWork uow, IAccountingUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        /// <summary>The party must exist, be active and be of the kind the voucher type needs.</summary>
        public async Task<Party> RequirePartyAsync(int partyId, VoucherType type)
        {
            var kind = PartyVoucherRules.KindFor(type);
            var party = partyId > 0 ? await _uow.Parties.GetAsync(partyId, _user.CompanyId) : null;
            if (party is null) throw new AccountingDomainException($"Choose the {kind.ToString().ToLowerInvariant()}.");
            if (party.Kind != kind) throw new AccountingDomainException($"{party.Name} is a {party.Kind.ToString().ToLowerInvariant()}; this voucher needs a {kind.ToString().ToLowerInvariant()}.");
            if (!party.IsActive) throw new AccountingDomainException($"{party.Name} is inactive.");
            return party;
        }

        // ---- drafts ----

        /// <summary>Replaces the draft's allocation intentions. Nothing is matched until the voucher is posted.</summary>
        public async Task SyncAllocationsAsync(Voucher voucher, Party party, decimal partyAmount, IEnumerable<AllocationDto>? requested)
        {
            foreach (var old in await _uow.Allocations.FindAsync(a => a.VoucherId == voucher.Id && !a.IsApplied && !a.IsDeleted))
                old.IsDeleted = true;

            var wanted = (requested ?? Enumerable.Empty<AllocationDto>()).Where(a => a.Amount != 0 || a.OpenItemId != 0).ToList();
            if (wanted.Count == 0) return;
            if (wanted.Select(a => a.OpenItemId).Distinct().Count() != wanted.Count)
                throw new AccountingDomainException("A document appears more than once in the allocations.");
            if (wanted.Sum(a => a.Amount) > partyAmount)
                throw new AccountingDomainException($"The allocations ({wanted.Sum(a => a.Amount):N2}) exceed the amount ({partyAmount:N2}).");

            foreach (var w in wanted)
            {
                var item = await _uow.OpenItems.GetAsync(w.OpenItemId, _user.CompanyId);
                if (item is null || item.PartyId != party.Id) throw new AccountingDomainException("An allocated document does not belong to this party.");
                if (!item.IsCharge) throw new AccountingDomainException($"{item.VoucherNo} is a credit; allocate against invoices or bills.");
                if (w.Amount <= 0) throw new AccountingDomainException($"{item.VoucherNo}: enter an amount greater than zero.");
                if (w.Amount > item.OutstandingAmount)
                    throw new AccountingDomainException($"{item.VoucherNo}: only {item.OutstandingAmount:N2} is outstanding.");
                await _uow.Allocations.AddAsync(Allocation.Intend(_user.CompanyId, voucher.Id, item.Id, w.Amount, _user.UserName));
            }
        }

        public async Task DiscardDraftAllocationsAsync(int voucherId)
        {
            foreach (var a in await _uow.Allocations.FindAsync(a => a.VoucherId == voucherId && !a.IsApplied && !a.IsDeleted))
                a.IsDeleted = true;
        }

        // ---- posting ----

        /// <summary>Problems that block posting a party voucher: inactive party, credit limit, allocations that are no longer possible.</summary>
        public async Task<List<string>> CheckAsync(Voucher voucher)
        {
            var errors = new List<string>();
            var line = voucher.Lines.FirstOrDefault(l => l.PartyId != null);
            if (line is null) return errors;

            var party = await _uow.Parties.GetAsync(line.PartyId!.Value, _user.CompanyId);
            if (party is null) { errors.Add("The customer/supplier was not found."); return errors; }
            if (!party.IsActive) errors.Add($"{party.Name} is inactive.");
            if (line.AccountId != party.ControlAccountId) errors.Add($"The receivable/payable account no longer matches {party.Name}'s control account.");

            var isCharge = PartyVoucherRules.IsCharge(party.Kind, line.Debit, line.Credit);
            if (isCharge && party.Kind == PartyKind.Customer && party.CreditLimit > 0)
            {
                var items = await _uow.OpenItems.ListAsync(_user.CompanyId, partyId: party.Id, onlyOutstanding: true);
                var owed = items.Where(i => i.IsCharge).Sum(i => i.OutstandingAmount) - items.Where(i => !i.IsCharge).Sum(i => i.OutstandingAmount);
                var amount = line.Debit;
                if (owed + amount > party.CreditLimit)
                    errors.Add($"{party.Name} would owe {owed + amount:N2}, over the credit limit of {party.CreditLimit:N2}.");
            }

            foreach (var d in await _uow.Allocations.FindAsync(a => a.VoucherId == voucher.Id && !a.IsApplied && !a.IsDeleted))
            {
                var charge = await _uow.OpenItems.GetByIdAsync(d.ChargeItemId);
                if (charge is null || charge.OutstandingAmount < d.Amount)
                    errors.Add($"{charge?.VoucherNo ?? "A document"} no longer has {d.Amount:N2} outstanding. Edit the allocations.");
                if (isCharge) errors.Add("Only a receipt, payment or credit note can be allocated to invoices.");
            }
            return errors;
        }

        /// <summary>Creates the open item for the posted party line and applies the voucher's allocation intentions.</summary>
        public async Task OnPostedAsync(Voucher voucher)
        {
            var line = voucher.Lines.FirstOrDefault(l => l.PartyId != null);
            if (line is null) return;
            var party = await _uow.Parties.GetAsync(line.PartyId!.Value, _user.CompanyId)
                        ?? throw new AccountingDomainException("The customer/supplier was not found.");
            var isCharge = PartyVoucherRules.IsCharge(party.Kind, line.Debit, line.Credit);
            var due = line.DueDate ?? (isCharge ? party.DueDateFor(voucher.VoucherDate) : voucher.VoucherDate);

            var item = OpenItem.Create(voucher, party, line, isCharge, due, _user.UserName);
            await _uow.OpenItems.AddAsync(item);
            await _uow.SaveChangesAsync(); // the item needs an id before allocations can point at it

            foreach (var d in await _uow.Allocations.FindAsync(a => a.VoucherId == voucher.Id && !a.IsApplied && !a.IsDeleted))
            {
                var charge = await _uow.OpenItems.GetAsync(d.ChargeItemId, _user.CompanyId)
                             ?? throw new AccountingDomainException("An allocated document was not found.");
                d.Apply(item, charge, voucher.VoucherDate);
            }
        }

        // ---- reversal ----

        /// <summary>A voucher whose document has been matched must be unmatched first, or the sub-ledger would disagree with the books.</summary>
        public async Task EnsureReversibleAsync(Voucher voucher)
        {
            var item = await _uow.OpenItems.GetByVoucherAsync(voucher.Id);
            if (item is { AllocatedAmount: > 0 })
                throw new AccountingDomainException(
                    $"{voucher.VoucherNo} has been matched against other documents ({item.AllocatedAmount:N2}). Remove the matches first (Remove match, beside each one on this page), then reverse it.");
        }

        /// <summary>The reversal's item cancels the original's: the two are matched against each other in full.</summary>
        public async Task SettleReversalAsync(Voucher original, Voucher mirror)
        {
            var origItem = await _uow.OpenItems.GetByVoucherAsync(original.Id);
            var mirrorItem = await _uow.OpenItems.GetByVoucherAsync(mirror.Id);
            if (origItem is null || mirrorItem is null) return;
            var (credit, charge) = origItem.IsCharge ? (mirrorItem, origItem) : (origItem, mirrorItem);
            await _uow.Allocations.AddAsync(Allocation.Manual(_user.CompanyId, credit, charge, origItem.OutstandingAmount, mirror.VoucherDate, _user.UserName));
        }

        // ---- reading ----

        public async Task FillDetailAsync(Voucher voucher, VoucherDetailDto dto)
        {
            var line = voucher.Lines.FirstOrDefault(l => l.PartyId != null);
            if (line is null) return;
            var party = await _uow.Parties.GetAsync(line.PartyId!.Value, _user.CompanyId);
            dto.PartyId = line.PartyId.Value;
            dto.PartyName = party is null ? null : $"{party.Code} {party.Name}";
            dto.DueDate = line.DueDate;
            dto.PartyAmount = line.Debit > 0 ? line.Debit : line.Credit;

            // allocations made by this voucher (intended while a draft, applied after posting)
            var made = (await _uow.Allocations.FindAsync(a => a.VoucherId == voucher.Id && !a.IsDeleted)).ToList();
            var ids = made.Select(a => a.ChargeItemId).ToList();
            var item = await _uow.OpenItems.GetByVoucherAsync(voucher.Id);
            var touching = item is null ? new List<Allocation>()
                : (await _uow.Allocations.FindAsync(a => a.IsApplied && !a.IsDeleted && (a.ChargeItemId == item.Id || a.CreditItemId == item.Id))).ToList();
            ids.AddRange(touching.Select(a => a.ChargeItemId));
            ids.AddRange(touching.Where(a => a.CreditItemId != null).Select(a => a.CreditItemId!.Value));
            var docs = ids.Count == 0 ? new Dictionary<int, OpenItem>()
                : (await _uow.OpenItems.FindAsync(i => ids.Contains(i.Id))).ToDictionary(i => i.Id);

            dto.Allocations = made.Select(a => ToDto(a.ChargeItemId, a.Amount, docs)).ToList();
            if (item is null) return;
            dto.Item = new ItemSummaryDto
            {
                OpenItemId = item.Id, IsCharge = item.IsCharge, OriginalAmount = item.OriginalAmount,
                OutstandingAmount = item.OutstandingAmount, DueDate = item.DueDate, Status = item.StatusAt(DateTime.Today),
                Matches = touching.Select(a =>
                {
                    var match = ToDto(item.IsCharge ? a.CreditItemId ?? 0 : a.ChargeItemId, a.Amount, docs);
                    // the match between a voucher and its reversal stays: it is what cancels the two
                    var ownReversal = match.VoucherId is int other && (other == voucher.ReversedByVoucherId || other == voucher.ReversesVoucherId);
                    match.RemovableMatchId = ownReversal ? null : a.Id;
                    return match;
                }).ToList()
            };
        }

        private static AllocationDto ToDto(int itemId, decimal amount, IReadOnlyDictionary<int, OpenItem> docs)
        {
            docs.TryGetValue(itemId, out var d);
            return new AllocationDto
            {
                OpenItemId = itemId, Amount = amount, DocumentNo = d?.VoucherNo, DocumentDate = d?.DocumentDate,
                Outstanding = d?.OutstandingAmount ?? 0, VoucherId = d?.VoucherId
            };
        }
    }
}
