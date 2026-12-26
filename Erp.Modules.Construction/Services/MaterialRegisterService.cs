using Erp.Core.Contracts.Construction;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Repositories;
using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    /// <summary>
    /// The material register: what each site received, delivery by delivery. A written record for the office, which enters the
    /// goods in Purchase &amp; Inventory from it; the register itself moves no stock and sends nothing to Accounting.
    /// </summary>
    public interface IMaterialRegisterService
    {
        /// <summary>Newest date first, at most <see cref="MaterialRegisterService.ListLimit"/>.</summary>
        Task<List<MaterialRegisterListItemDto>> ListAsync(MaterialRegisterFilter filter);
        /// <summary>Every material received that fits the filter, date by date, with totals.</summary>
        Task<MaterialReceivedDto> ReceivedAsync(MaterialRegisterFilter filter);
        Task<MaterialRegisterDetailsDto?> GetAsync(int id);
        /// <summary>Null when it does not exist or can no longer be changed.</summary>
        Task<MaterialRegisterEditDto?> GetForEditAsync(int id);
        Task<IReadOnlyList<ProjectLookupDto>> ProjectsAsync(bool openOnly, int? keepProjectId = null);
        Task<MaterialRegisterFormOptions> FormOptionsAsync(int? keepProjectId = null);
        Task<int> SaveAsync(MaterialRegisterEditDto dto);
        Task CancelAsync(int id, string reason);
        Task MarkEnteredAsync(int id, string? reference);
        Task UndoEnteredAsync(int id);
    }

    public class MaterialRegisterService : IMaterialRegisterService
    {
        public const int ListLimit = 500;

        private readonly IConstructionUnitOfWork _uow;
        private readonly IConstructionUserContext _user;
        private readonly IProductCatalogQuery? _catalog;

        public MaterialRegisterService(IConstructionUnitOfWork uow, IConstructionUserContext user, IProductCatalogQuery? catalog = null)
        {
            _uow = uow;
            _user = user;
            _catalog = catalog;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new ConstructionDomainException("You do not have permission to do this.");
        }

        private async Task<MaterialRegister> LoadAsync(int id) =>
            await _uow.MaterialRegisters.Query().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted)
            ?? throw new ConstructionDomainException("The material register was not found.");

        private async Task<Dictionary<int, string>> ProjectLabelsAsync() =>
            await _uow.Projects.Query().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code + " - " + p.Name);

        private static string Label(Dictionary<int, string> projects, int id) => projects.GetValueOrDefault(id) ?? $"Project #{id}";

        private IQueryable<MaterialRegister> Filtered(MaterialRegisterFilter f)
        {
            var q = _uow.MaterialRegisters.Query().AsNoTracking().Include(r => r.Lines).Where(r => !r.IsDeleted);
            if (f.ProjectId is int pid) q = q.Where(r => r.ProjectId == pid);
            if (f.Status is MaterialRegisterStatus s) q = q.Where(r => r.Status == s);
            if (f.From is DateTime from) q = q.Where(r => r.ReceivedDate >= from.Date);
            if (f.To is DateTime to) q = q.Where(r => r.ReceivedDate <= to.Date);
            if (!string.IsNullOrWhiteSpace(f.Term))
            {
                var x = f.Term.Trim();
                q = q.Where(r => r.Number.Contains(x) || (r.SupplierName != null && r.SupplierName.Contains(x)) || (r.ChallanNo != null && r.ChallanNo.Contains(x))
                                 || (r.VehicleNo != null && r.VehicleNo.Contains(x)) || r.Lines.Any(l => l.MaterialName.Contains(x)));
            }
            return q;
        }

        public async Task<List<MaterialRegisterListItemDto>> ListAsync(MaterialRegisterFilter filter)
        {
            Require(ConstructionPermissions.RegisterView);
            var rows = await Filtered(filter).OrderByDescending(r => r.ReceivedDate).ThenByDescending(r => r.Id).Take(ListLimit).ToListAsync();
            var projects = await ProjectLabelsAsync();
            return rows.Select(r => new MaterialRegisterListItemDto
            {
                Id = r.Id, Number = r.Number, ReceivedDate = r.ReceivedDate, ProjectLabel = Label(projects, r.ProjectId), SupplierName = r.SupplierName,
                ChallanNo = r.ChallanNo, VehicleNo = r.VehicleNo, Status = r.Status, EntryReference = r.EntryReference, Lines = Lines(r)
            }).ToList();
        }

        public async Task<MaterialReceivedDto> ReceivedAsync(MaterialRegisterFilter filter)
        {
            Require(ConstructionPermissions.RegisterView);
            var q = Filtered(filter);
            if (filter.Status is null) q = q.Where(r => r.Status != MaterialRegisterStatus.Cancelled);
            var registers = await q.OrderByDescending(r => r.ReceivedDate).ThenByDescending(r => r.Id).ToListAsync();
            var projects = await ProjectLabelsAsync();

            // Searching for a material shows that material, not everything else that came on the same truck.
            var x = (filter.Term ?? "").Trim();
            bool Has(string? text) => text is not null && text.Contains(x, StringComparison.OrdinalIgnoreCase);
            var dto = new MaterialReceivedDto();
            foreach (var r in registers)
            {
                var wholeDelivery = x.Length == 0 || Has(r.Number) || Has(r.SupplierName) || Has(r.ChallanNo) || Has(r.VehicleNo);
                foreach (var l in r.Lines.OrderBy(l => l.LineNo).Where(l => wholeDelivery || Has(l.MaterialName)))
                    dto.Rows.Add(new MaterialReceivedRowDto
                    {
                        RegisterId = r.Id, Number = r.Number, ReceivedDate = r.ReceivedDate, ProjectLabel = Label(projects, r.ProjectId),
                        SupplierName = r.SupplierName, ChallanNo = r.ChallanNo, Status = r.Status, MaterialName = l.MaterialName,
                        Quantity = l.Quantity, Unit = l.Unit, Remarks = l.Remarks
                    });
            }
            dto.Totals = dto.Rows.GroupBy(r => (Name: r.MaterialName.ToUpperInvariant(), Unit: r.Unit.ToUpperInvariant()))
                .Select(g => new MaterialReceivedTotalDto(g.First().MaterialName, g.First().Unit, g.Sum(r => r.Quantity),
                    g.Where(r => r.Status == MaterialRegisterStatus.Received).Sum(r => r.Quantity), g.Select(r => r.RegisterId).Distinct().Count()))
                .OrderBy(t => t.MaterialName, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Unit, StringComparer.OrdinalIgnoreCase).ToList();
            return dto;
        }

        private static List<MaterialRegisterLineDto> Lines(MaterialRegister r) => r.Lines.OrderBy(l => l.LineNo).Select(l => new MaterialRegisterLineDto
        {
            MaterialName = l.MaterialName, Quantity = l.Quantity, Unit = l.Unit, Remarks = l.Remarks
        }).ToList();

        public async Task<MaterialRegisterDetailsDto?> GetAsync(int id)
        {
            Require(ConstructionPermissions.RegisterView);
            var r = await _uow.MaterialRegisters.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null) return null;
            return new MaterialRegisterDetailsDto
            {
                Id = r.Id, Number = r.Number, ReceivedDate = r.ReceivedDate, ProjectId = r.ProjectId, ProjectLabel = Label(await ProjectLabelsAsync(), r.ProjectId),
                SupplierName = r.SupplierName, ChallanNo = r.ChallanNo, VehicleNo = r.VehicleNo, Notes = r.Notes, Status = r.Status,
                CreatedBy = r.CreatedBy, CreatedAt = r.CreatedAt, EntryReference = r.EntryReference, EnteredBy = r.EnteredBy, EnteredAt = r.EnteredAt,
                CancelReason = r.CancelReason, Lines = Lines(r)
            };
        }

        public async Task<MaterialRegisterEditDto?> GetForEditAsync(int id) =>
            await GetAsync(id) is { Status: MaterialRegisterStatus.Received } dto ? dto : null;

        public async Task<IReadOnlyList<ProjectLookupDto>> ProjectsAsync(bool openOnly, int? keepProjectId = null) =>
            (await _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted).OrderBy(p => p.Code).ToListAsync())
            .Where(p => !openOnly || p.IsOpen || p.Id == keepProjectId)
            .Select(p => new ProjectLookupDto(p.Id, p.Code, p.Name, p.WarehouseId, p.Status.ToString(), p.IsActive)).ToList();

        private async Task<List<CatalogItemDto>> CatalogAsync() => _catalog is null
            ? new()
            : (await _catalog.ListChangedSinceAsync(null, int.MaxValue)).Where(c => c.IsActive && c.Kind != CatalogItemKind.Service).ToList();

        public async Task<MaterialRegisterFormOptions> FormOptionsAsync(int? keepProjectId = null) => new()
        {
            Projects = await ProjectsAsync(openOnly: true, keepProjectId),
            Materials = (await CatalogAsync()).OrderBy(c => c.Name).Select(c => new MaterialOption(c.Name, c.UnitCode)).ToList()
        };

        public async Task<int> SaveAsync(MaterialRegisterEditDto dto)
        {
            Require(ConstructionPermissions.RegisterManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var savedProject = dto.Id == 0 ? (int?)null
                : await _uow.MaterialRegisters.Query().AsNoTracking().Where(r => r.Id == dto.Id && !r.IsDeleted).Select(r => (int?)r.ProjectId).FirstOrDefaultAsync();

            if (dto.ProjectId > 0)
            {
                var project = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(p => p.Id == dto.ProjectId && !p.IsDeleted)
                              ?? throw new ConstructionDomainException("The project was not found.");
                if (!project.IsOpen && savedProject != project.Id)
                    throw new ConstructionDomainException($"Project {project.Code} is closed for new entries.");
            }

            // A name (or code) that is exactly one product is linked to it; anything else is kept as typed.
            var catalog = await CatalogAsync();
            var lines = (dto.Lines ?? new()).Where(l => !string.IsNullOrWhiteSpace(l.MaterialName) || l.Quantity != 0).Select(l =>
            {
                var typed = (l.MaterialName ?? "").Trim();
                var found = catalog.Where(c => string.Equals(c.Name, typed, StringComparison.OrdinalIgnoreCase)
                                               || string.Equals(c.Code, typed, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                var product = found.Count == 1 ? found[0] : null;
                return new MaterialRegisterLineInput(product?.Name ?? typed, l.Quantity,
                    string.IsNullOrWhiteSpace(l.Unit) ? product?.UnitCode : l.Unit, product?.Id, l.Remarks);
            }).ToList();

            return await ConstructionPosting.InTransactionAsync(_uow, async () =>
            {
                MaterialRegister register;
                if (dto.Id == 0)
                {
                    register = MaterialRegister.Create(await ConstructionPosting.NextNumberAsync(_uow, "MR", today, by), dto.ReceivedDate, dto.ProjectId,
                        dto.SupplierName, dto.ChallanNo, dto.VehicleNo, dto.Notes, today, by);
                    await _uow.MaterialRegisters.AddAsync(register);
                }
                else
                {
                    register = await LoadAsync(dto.Id);
                    register.SetHeader(dto.ReceivedDate, dto.ProjectId, dto.SupplierName, dto.ChallanNo, dto.VehicleNo, dto.Notes, today, by);
                }
                register.SetLines(lines, by);
                await _uow.SaveChangesAsync();
                return register.Id;
            });
        }

        private async Task ChangeAsync(int id, string permission, Action<MaterialRegister> change)
        {
            Require(permission);
            var register = await LoadAsync(id);
            change(register);
            await ConstructionPosting.InTransactionAsync(_uow, async () => { await _uow.SaveChangesAsync(); return id; });
        }

        public Task CancelAsync(int id, string reason) =>
            ChangeAsync(id, ConstructionPermissions.RegisterManage, r => r.Cancel(reason, _user.UserName));

        public Task MarkEnteredAsync(int id, string? reference) =>
            ChangeAsync(id, ConstructionPermissions.RegisterMarkEntered, r => r.MarkEntered(reference, _user.UserName, DateTime.UtcNow));

        public Task UndoEnteredAsync(int id) =>
            ChangeAsync(id, ConstructionPermissions.RegisterMarkEntered, r => r.UndoEntered(_user.UserName));
    }
}
