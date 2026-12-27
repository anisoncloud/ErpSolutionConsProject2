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
    }

    public class StakeholderPortalService : IStakeholderPortalService
    {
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

        public async Task UpdateMyContactAsync(string? phone, string? address)
        {
            var s = await MineAsync(track: true) ?? throw new StakeholderDomainException("Your login is not linked to a stakeholder record.");
            s.UpdateOwnContact(phone, address, _user.UserName);
            await StakeholderShared.InTransactionAsync(_uow, async () => { await _uow.SaveChangesAsync(); return s.Id; });
        }
    }
}
