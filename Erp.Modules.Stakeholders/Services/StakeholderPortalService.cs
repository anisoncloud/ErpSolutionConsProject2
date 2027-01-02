using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Repositories;
using Erp.Modules.Stakeholders.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Stakeholders.Services
{
    /// <summary>
    /// The stakeholder's own pages. The record always comes from the signed-in user, never from an id in the request, and only posted
    /// entries are shown. The office's notes and drafts are left out.
    /// </summary>
    public interface IStakeholderPortalService
    {
        /// <summary>Null when no stakeholder record is linked to the signed-in user.</summary>
        Task<StakeholderDetailsDto?> GetMineAsync();
        /// <summary>Null for anything that is not a posted entry of the signed-in stakeholder.</summary>
        Task<EntryDetailsDto?> GetMyReceiptAsync(int entryId);
        Task UpdateMyContactAsync(string? phone, string? address);
        /// <summary>What the "add deposit" page needs; null when there is no record or it is inactive.</summary>
        Task<EntryFormOptions?> SubmitOptionsAsync();
        /// <summary>Tells the office about a deposit already paid. The slip is required. Whose it is comes from the signed-in user.</summary>
        Task SubmitDepositAsync(EntryEditDto dto, SlipUpload? slip);
        /// <summary>Takes back a submission the office has not decided on.</summary>
        Task WithdrawSubmissionAsync(int entryId);
        /// <summary>The slip of one of the signed-in stakeholder's own submissions or posted entries.</summary>
        Task<SlipFile?> GetMySlipAsync(int entryId);
    }

    public class StakeholderPortalService : IStakeholderPortalService
    {
        /// <summary>Submissions one stakeholder may have waiting, so nobody can flood the office or fill the database.</summary>
        public const int MaxWaiting = 5;
        private const string TakenBack = "Taken back by the stakeholder";

        private readonly IStakeholdersUnitOfWork _uow;
        private readonly IStakeholderUserContext _user;

        public StakeholderPortalService(IStakeholdersUnitOfWork uow, IStakeholderUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        private async Task<Stakeholder?> MineAsync(bool track = false)
        {
            _user.Require(StakeholderPermissions.PortalOwn);
            if (_user.UserId is not Guid userId || userId == Guid.Empty) return null;
            var q = _uow.Stakeholders.Query();
            if (!track) q = q.AsNoTracking();
            return await q.FirstOrDefaultAsync(s => s.UserId == userId && !s.IsDeleted);
        }

        public async Task<StakeholderDetailsDto?> GetMineAsync()
        {
            if (await MineAsync() is not { } s) return null;
            var dto = await StakeholderShared.BuildDetailsAsync(_uow, s, DateTime.Today);
            dto.Drafts.Clear();
            dto.Profile.Notes = null;
            var since = DateTime.UtcNow.AddDays(-60);
            dto.Submissions = (await _uow.StakeholderEntries.Query().AsNoTracking()
                .Where(e => e.StakeholderId == s.Id && e.SubmittedByStakeholder
                    && (e.Status == EntryStatus.Draft || (e.Status == EntryStatus.Cancelled && e.CancelReason != TakenBack && e.UpdatedAt >= since)))
                .OrderByDescending(e => e.Id).ToListAsync()).Select(e => StakeholderShared.ToListItem(e, "")).ToList();
            return dto;
        }

        public async Task<EntryDetailsDto?> GetMyReceiptAsync(int entryId)
        {
            if (await MineAsync() is not { } s) return null;
            var e = await _uow.StakeholderEntries.Query().AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == entryId && x.StakeholderId == s.Id && x.Status == EntryStatus.Posted);
            if (e is null) return null;
            var dto = await StakeholderShared.BuildEntryAsync(_uow, e, s, DateTime.Today);
            dto.Notes = null;
            dto.AccountCode = null;
            return dto;
        }

        public async Task<EntryFormOptions?> SubmitOptionsAsync()
        {
            _user.Require(StakeholderPermissions.PortalDeposit);
            return await MineAsync() is { IsActive: true } s ? await StakeholderShared.FormOptionsAsync(_uow, s) : null;
        }

        public async Task SubmitDepositAsync(EntryEditDto dto, SlipUpload? slip)
        {
            _user.Require(StakeholderPermissions.PortalDeposit);
            var s = await MineAsync() ?? throw new StakeholderDomainException("Your login is not linked to a stakeholder record.");
            if (!s.IsActive) throw new StakeholderDomainException("Your record is inactive, so new deposits are not accepted. Please contact the office.");
            EntrySlip.Check(slip?.Content);
            var today = DateTime.Today;
            var by = _user.UserName;
            await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                if (await _uow.StakeholderEntries.Query().CountAsync(e => e.StakeholderId == s.Id && e.SubmittedByStakeholder && e.Status == EntryStatus.Draft) >= MaxWaiting)
                    throw new StakeholderDomainException($"{MaxWaiting} of your deposits are waiting for the office. Please wait until they are checked.");
                var account = await _uow.StakeholderAccounts.Query().Include(a => a.Plans)
                    .FirstAsync(a => a.StakeholderId == s.Id && a.Kind == StakeholderAccountKind.Deposit);
                // Only these fields are the stakeholder's to say; the account is left for the office.
                var input = new EntryInput(dto.EntryDate, dto.Amount, null, dto.Method, dto.Reference, null, dto.Use, dto.Months);
                StakeholderShared.CheckPlan(account, EntryType.Deposit, input, today);
                var entry = StakeholderEntry.Submit(await StakeholderShared.NextNumberAsync(_uow, "DEP", today.Year, by), s.Id, account.Id, input, today, by);
                await _uow.StakeholderEntries.AddAsync(entry);
                await _uow.SaveChangesAsync();
                await _uow.EntrySlips.AddAsync(EntrySlip.Create(entry.Id, slip!.FileName, slip.Content, by));
                await _uow.SaveChangesAsync();
                return entry.Id;
            });
        }

        public async Task WithdrawSubmissionAsync(int entryId)
        {
            var s = await MineAsync() ?? throw new StakeholderDomainException("Your login is not linked to a stakeholder record.");
            await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                var e = await _uow.StakeholderEntries.Query().FirstOrDefaultAsync(x => x.Id == entryId && x.StakeholderId == s.Id && x.SubmittedByStakeholder)
                        ?? throw new StakeholderDomainException("The deposit was not found.");
                if (e.Status != EntryStatus.Draft) throw new StakeholderDomainException("The office has already decided on this deposit.");
                e.Cancel(TakenBack, _user.UserName);
                await _uow.SaveChangesAsync();
                return e.Id;
            });
        }

        public async Task<SlipFile?> GetMySlipAsync(int entryId)
        {
            if (await MineAsync() is not { } s) return null;
            var allowed = await _uow.StakeholderEntries.ExistsAsync(e => e.Id == entryId && e.StakeholderId == s.Id
                && (e.SubmittedByStakeholder || e.Status == EntryStatus.Posted));
            return allowed ? await StakeholderShared.SlipAsync(_uow, entryId) : null;
        }

        public async Task UpdateMyContactAsync(string? phone, string? address)
        {
            var s = await MineAsync(track: true) ?? throw new StakeholderDomainException("Your login is not linked to a stakeholder record.");
            s.UpdateOwnContact(phone, address, _user.UserName);
            await StakeholderShared.InTransactionAsync(_uow, async () => { await _uow.SaveChangesAsync(); return s.Id; });
        }
    }
}
