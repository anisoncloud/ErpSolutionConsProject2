using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    public interface IPurchasingService
    {
        bool SuppliersAvailable { get; }
        Task<List<SupplierOptionDto>> ListSuppliersAsync();

        // requisitions
        Task<List<RequisitionListItemDto>> ListRequisitionsAsync(RequisitionStatus? status, string? term);
        Task<RequisitionDetailsDto?> GetRequisitionAsync(int id);
        Task<RequisitionEditDto?> GetRequisitionForEditAsync(int id);
        Task<int> SaveRequisitionAsync(RequisitionEditDto dto);
        Task SubmitRequisitionAsync(int id);
        Task ApproveRequisitionAsync(int id);
        Task RejectRequisitionAsync(int id, string reason);
        Task CancelRequisitionAsync(int id, string reason);

        // orders
        Task<List<OrderListItemDto>> ListOrdersAsync(PurchaseOrderStatus? status, string? term, OrderFilter filter);
        Task<OrderDetailsDto?> GetOrderAsync(int id);
        Task<OrderEditDto?> GetOrderForEditAsync(int id);
        Task<int> SaveOrderAsync(OrderEditDto dto);
        Task<int> CreateOrderFromRequisitionAsync(int requisitionId, int supplierId);
        Task<int> CreateOrderFromRfqAsync(int rfqId);
        Task SubmitOrderAsync(int id);
        Task ApproveOrderAsync(int id);
        Task RejectOrderAsync(int id, string reason);
        Task MarkOrderSentAsync(int id);
        Task CancelOrderAsync(int id, string reason);
        Task CloseOrderAsync(int id, string reason);
        /// <summary>Links an order (draft to received) to a construction project, or to none.</summary>
        Task SetOrderProjectAsync(int id, int? projectId);
        /// <summary>Open projects for the order's project box (empty without Construction).</summary>
        Task<IReadOnlyList<Erp.Core.Contracts.Construction.ProjectLookupDto>> ListProjectsAsync();
    }

    public class PurchasingService : IPurchasingService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly SupplierLookup _suppliers;

        private readonly ISupplierPartyService? _supplierParties;
        private readonly Erp.Core.Contracts.Construction.IProjectLookup? _projects;

        /// <param name="supplierParties">Accounting's side: approving an order makes its supplier an Accounting supplier. Optional.</param>
        /// <param name="projects">Construction's projects, for the order's project. Without it orders have no project.</param>
        public PurchasingService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, ISupplierPartyService? supplierParties = null,
            Erp.Core.Contracts.Construction.IProjectLookup? projects = null)
        {
            _supplierParties = supplierParties;
            _projects = projects;
            _uow = uow;
            _user = user;
            _suppliers = new SupplierLookup(uow);
        }

        public bool SuppliersAvailable => true;

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private SupplierLookup RequireSuppliers() => _suppliers;

        private bool CanSelfApprove => _user.HasPermission(PurchaseInventoryPermissions.SelfApprove);

        private async Task<Dictionary<int, Product>> ProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        }

        private async Task<Dictionary<int, SupplierRef>> SupplierNamesAsync(IEnumerable<int> ids)
        {
            var map = new Dictionary<int, SupplierRef>();
            var list = ids.Distinct().ToList();
            if (list.Count > 0)
                foreach (var s in await _suppliers.GetByIdsAsync(list)) map[s.Id] = s;
            return map;
        }

        private static string SupplierLabel(Dictionary<int, SupplierRef> names, int id) =>
            names.TryGetValue(id, out var s) ? s.Name : $"Supplier #{id}";

        public async Task<List<SupplierOptionDto>> ListSuppliersAsync()
        {
            return await _suppliers.OptionsAsync();
        }

        private async Task CheckProductsAsync(IEnumerable<int> ids)
        {
            var products = await ProductsAsync(ids);
            foreach (var id in ids.Distinct())
            {
                var p = products.GetValueOrDefault(id);
                if (p is null || p.IsDeleted) throw new PiDomainException("A product on the document was not found.");
                if (!p.IsActive) throw new PiDomainException($"The product {p.Code} is inactive.");
            }
        }

        // ============================================================ requisitions

        private async Task<PurchaseRequisition> LoadRequisitionAsync(int id) =>
            await _uow.Requisitions.Query().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted)
            ?? throw new PiDomainException("The requisition was not found.");

        public async Task<List<RequisitionListItemDto>> ListRequisitionsAsync(RequisitionStatus? status, string? term)
        {
            var q = _uow.Requisitions.Query().AsNoTracking().Where(r => !r.IsDeleted);
            if (status is RequisitionStatus s) q = q.Where(r => r.Status == s);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(r => r.Number.Contains(t) || r.Title.Contains(t) || (r.Department != null && r.Department.Contains(t)));
            }
            return await q.OrderByDescending(r => r.Id).Take(500).Select(r => new RequisitionListItemDto
            {
                Id = r.Id, Number = r.Number, Title = r.Title, Department = r.Department, RequestedBy = r.CreatedBy,
                Status = r.Status, NeededBy = r.NeededBy, LineCount = r.Lines.Count
            }).ToListAsync();
        }

        public async Task<RequisitionDetailsDto?> GetRequisitionAsync(int id)
        {
            var pr = await _uow.Requisitions.Query().AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
            if (pr is null) return null;
            var products = await ProductsAsync(pr.Lines.Select(l => l.ProductId));
            var orders = await _uow.PurchaseOrders.Query().AsNoTracking().Where(o => o.RequisitionId == id && !o.IsDeleted).OrderBy(o => o.Id).ToListAsync();
            var names = await SupplierNamesAsync(orders.Select(o => o.SupplierId));
            return new RequisitionDetailsDto
            {
                Id = pr.Id, Number = pr.Number, Title = pr.Title, Department = pr.Department, Purpose = pr.Purpose, RequestedBy = pr.CreatedBy,
                NeededBy = pr.NeededBy, Status = pr.Status, ApprovedBy = pr.ApprovedBy, ApprovedAt = pr.ApprovedAt,
                RejectionReason = pr.RejectionReason, CancelReason = pr.CancelReason,
                Lines = pr.Lines.OrderBy(l => l.Id).Select(l => new RequisitionLineViewDto
                {
                    Id = l.Id, ProductId = l.ProductId, Quantity = l.Quantity, OrderedQuantity = l.OrderedQuantity, Note = l.Note,
                    ProductCode = products.GetValueOrDefault(l.ProductId)?.Code ?? "?", ProductName = products.GetValueOrDefault(l.ProductId)?.Name ?? "?",
                    UnitCode = products.GetValueOrDefault(l.ProductId)?.UnitOfMeasure?.Code
                }).ToList(),
                Orders = orders.Select(o => new OrderRefDto(o.Id, o.Number, o.Status, SupplierLabel(names, o.SupplierId))).ToList()
            };
        }

        public async Task<RequisitionEditDto?> GetRequisitionForEditAsync(int id)
        {
            var pr = await _uow.Requisitions.Query().AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
            if (pr is null) return null;
            return new RequisitionEditDto
            {
                Id = pr.Id, Number = pr.Number, Title = pr.Title, Department = pr.Department, Purpose = pr.Purpose, NeededBy = pr.NeededBy,
                RejectionReason = pr.RejectionReason,
                Lines = pr.Lines.OrderBy(l => l.Id).Select(l => new RequisitionLineEditDto { ProductId = l.ProductId, Quantity = l.Quantity, Note = l.Note }).ToList()
            };
        }

        public async Task<int> SaveRequisitionAsync(RequisitionEditDto dto)
        {
            Require(PurchaseInventoryPermissions.PrManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var lines = dto.Lines.Where(l => l.ProductId != 0).Select(l => new RequisitionLineInput(l.ProductId, l.Quantity, l.Note)).ToList();
            await CheckProductsAsync(lines.Select(l => l.ProductId));
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    PurchaseRequisition pr;
                    if (dto.Id == 0)
                    {
                        var number = await DocumentNumbers.NextAsync(_uow, "PR", "PR", today, by);
                        pr = PurchaseRequisition.Create(number, dto.Title, dto.Department, dto.Purpose, dto.NeededBy, today, by);
                        await _uow.Requisitions.AddAsync(pr);
                    }
                    else
                    {
                        pr = await LoadRequisitionAsync(dto.Id);
                        pr.SetHeader(dto.Title, dto.Department, dto.Purpose, dto.NeededBy, today, by);
                    }
                    pr.SetLines(lines, by);
                    await _uow.SaveChangesAsync();   // the new id exists only after the insert
                    return pr.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_Sequence", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new PiDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        public async Task SubmitRequisitionAsync(int id)
        {
            Require(PurchaseInventoryPermissions.PrManage);
            var pr = await LoadRequisitionAsync(id);
            pr.Submit(_user.UserName, DateTime.UtcNow);
            await _uow.SaveChangesAsync();
        }

        public async Task ApproveRequisitionAsync(int id)
        {
            Require(PurchaseInventoryPermissions.PrApprove);
            var pr = await LoadRequisitionAsync(id);
            pr.Approve(_user.UserName, CanSelfApprove, DateTime.UtcNow);
            await _uow.SaveChangesAsync();
        }

        public async Task RejectRequisitionAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.PrApprove);
            var pr = await LoadRequisitionAsync(id);
            pr.Reject(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelRequisitionAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.PrManage);
            var pr = await LoadRequisitionAsync(id);
            pr.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        // ================================================================== orders

        private async Task RequireNoPendingReceiptAsync(int orderId)
        {
            if (await _uow.GoodsReceipts.ExistsAsync(r => r.OrderId == orderId && !r.IsDeleted
                    && (r.Status == GoodsReceiptStatus.Draft || r.Status == GoodsReceiptStatus.Inspected)))
                throw new PiDomainException("A goods receipt for this order is still open. Post or cancel it first.");
        }

        private async Task<PurchaseOrder> LoadOrderAsync(int id) =>
            await _uow.PurchaseOrders.Query().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted)
            ?? throw new PiDomainException("The purchase order was not found.");

        public async Task<List<OrderListItemDto>> ListOrdersAsync(PurchaseOrderStatus? status, string? term, OrderFilter filter)
        {
            var today = DateTime.Today;
            var q = _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines).Where(o => !o.IsDeleted);
            if (status is PurchaseOrderStatus s) q = q.Where(o => o.Status == s);
            if (filter is OrderFilter.Open or OrderFilter.Overdue)
                q = q.Where(o => o.Status == PurchaseOrderStatus.Approved || o.Status == PurchaseOrderStatus.Sent || o.Status == PurchaseOrderStatus.PartiallyReceived);
            if (filter == OrderFilter.Overdue) q = q.Where(o => o.ExpectedDate < today);
            if (!string.IsNullOrWhiteSpace(term)) { var t = term.Trim(); q = q.Where(o => o.Number.Contains(t)); }

            var rows = await q.OrderByDescending(o => o.Id).Take(500).ToListAsync();
            var names = await SupplierNamesAsync(rows.Select(o => o.SupplierId));
            return rows.Select(o => new OrderListItemDto
            {
                Id = o.Id, Number = o.Number, SupplierId = o.SupplierId, SupplierName = SupplierLabel(names, o.SupplierId), Status = o.Status,
                OrderDate = o.OrderDate, ExpectedDate = o.ExpectedDate, Total = o.Total,
                OrderedQuantity = o.Lines.Sum(l => l.Quantity), ReceivedQuantity = o.Lines.Sum(l => l.ReceivedQuantity), IsOverdue = o.IsOverdue(today)
            }).ToList();
        }

        public async Task<OrderDetailsDto?> GetOrderAsync(int id)
        {
            var o = await _uow.PurchaseOrders.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (o is null) return null;
            var products = await ProductsAsync(o.Lines.Select(l => l.ProductId));
            var names = await SupplierNamesAsync(new[] { o.SupplierId });
            string? prNumber = o.RequisitionId is int prId ? await _uow.Requisitions.Query().AsNoTracking().Where(r => r.Id == prId).Select(r => r.Number).FirstOrDefaultAsync() : null;
            string? rfqNumber = o.RfqId is int rfqId ? await _uow.Rfqs.Query().AsNoTracking().Where(r => r.Id == rfqId).Select(r => r.Number).FirstOrDefaultAsync() : null;
            var sup = names.GetValueOrDefault(o.SupplierId);
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Where(r => r.OrderId == id && !r.IsDeleted).OrderBy(r => r.Id).ToListAsync();
            var project = o.ProjectId is int pid && _projects is not null ? await _projects.GetAsync(pid) : null;
            return new OrderDetailsDto
            {
                Id = o.Id, Number = o.Number, SupplierId = o.SupplierId, SupplierName = SupplierLabel(names, o.SupplierId),
                ProjectId = o.ProjectId, ProjectLabel = o.ProjectId is null ? null : project is null ? $"Project #{o.ProjectId}" : $"{project.Code} - {project.Name}",
                SupplierPhone = sup?.Phone, SupplierEmail = sup?.Email, Status = o.Status, OrderDate = o.OrderDate, ExpectedDate = o.ExpectedDate,
                PaymentTermsDays = o.PaymentTermsDays, DeliveryAddress = o.DeliveryAddress, Notes = o.Notes, Total = o.Total, IsOverdue = o.IsOverdue(DateTime.Today),
                AdvanceAmount = o.AdvanceAmount, AdvanceDueDate = o.AdvanceDueDate,
                CreatedBy = o.CreatedBy, ApprovedBy = o.ApprovedBy, ApprovedAt = o.ApprovedAt, SentAt = o.SentAt,
                RejectionReason = o.RejectionReason, CancelReason = o.CancelReason, CloseReason = o.CloseReason,
                RequisitionId = o.RequisitionId, RequisitionNumber = prNumber, RfqId = o.RfqId, RfqNumber = rfqNumber,
                Receipts = receipts.Select(r => new ReceiptRefDto(r.Id, r.Number, r.ReceiptDate, r.Status)).ToList(),
                Lines = o.Lines.OrderBy(l => l.Id).Select(l => new OrderLineViewDto
                {
                    Id = l.Id, ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Total = l.Total,
                    ReceivedQuantity = l.ReceivedQuantity, OpenQuantity = l.OpenQuantity,
                    ProductCode = products.GetValueOrDefault(l.ProductId)?.Code ?? "?", ProductName = products.GetValueOrDefault(l.ProductId)?.Name ?? "?",
                    UnitCode = products.GetValueOrDefault(l.ProductId)?.UnitOfMeasure?.Code
                }).ToList()
            };
        }

        public async Task<OrderEditDto?> GetOrderForEditAsync(int id)
        {
            var o = await _uow.PurchaseOrders.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (o is null) return null;
            return new OrderEditDto
            {
                Id = o.Id, Number = o.Number, SupplierId = o.SupplierId, OrderDate = o.OrderDate, ExpectedDate = o.ExpectedDate, PaymentTermsDays = o.PaymentTermsDays,
                DeliveryAddress = o.DeliveryAddress, Notes = o.Notes, RejectionReason = o.RejectionReason, RequisitionId = o.RequisitionId,
                ProjectId = o.ProjectId, AdvanceAmount = o.AdvanceAmount == 0 ? null : o.AdvanceAmount, AdvanceDueDate = o.AdvanceDueDate,
                Lines = o.Lines.OrderBy(l => l.Id).Select(l => new OrderLineEditDto
                    { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, RequisitionLineId = l.RequisitionLineId }).ToList()
            };
        }

        public async Task<int> SaveOrderAsync(OrderEditDto dto)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var lines = dto.Lines.Where(l => l.ProductId != 0).Select(l => new OrderLineInput(l.ProductId, l.Quantity, l.UnitPrice, l.RequisitionLineId)).ToList();
            await CheckProductsAsync(lines.Select(l => l.ProductId));
            var supplier = await RequireSuppliers().GetByIdAsync(dto.SupplierId);
            if (supplier is null || !supplier.IsActive) throw new PiDomainException("Choose an active supplier.");
            int? keptProject = dto.Id == 0 ? null
                : await _uow.PurchaseOrders.Query().AsNoTracking().Where(o => o.Id == dto.Id).Select(o => o.ProjectId).FirstOrDefaultAsync();
            var projectId = await CheckProjectAsync(dto.ProjectId, keptProject);

            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    PurchaseOrder po;
                    if (dto.Id == 0)
                    {
                        if (lines.Any(l => l.RequisitionLineId is not null))
                            throw new PiDomainException("Create orders from a requisition on the requisition screen.");
                        var number = await DocumentNumbers.NextAsync(_uow, "PO", "PO", today, by);
                        po = PurchaseOrder.Create(number, dto.SupplierId, dto.ExpectedDate, dto.PaymentTermsDays, dto.DeliveryAddress, dto.Notes, today, by,
                            orderDate: dto.OrderDate);
                        await _uow.PurchaseOrders.AddAsync(po);
                        po.SetLines(lines, by);
                    }
                    else
                    {
                        po = await LoadOrderAsync(dto.Id);
                        var before = po.Lines.Where(l => l.RequisitionLineId != null).ToDictionary(l => l.RequisitionLineId!.Value, l => l.Quantity);
                        po.SetHeader(dto.SupplierId, dto.ExpectedDate, dto.PaymentTermsDays, dto.DeliveryAddress, dto.Notes, today, by, orderDate: dto.OrderDate);
                        po.SetLines(lines, by);
                        var after = po.Lines.Where(l => l.RequisitionLineId != null).ToDictionary(l => l.RequisitionLineId!.Value, l => l.Quantity);
                        if (after.Keys.Any(k => !before.ContainsKey(k))) throw new PiDomainException("A line cannot be linked to a requisition after the order was created.");
                        await ApplyRequisitionDeltasAsync(po, before, after);
                    }
                    po.SetProject(projectId, by);
                    po.SetAdvance(dto.AdvanceAmount ?? 0, dto.AdvanceDueDate, by);
                    await _uow.SaveChangesAsync();   // the new id exists only after the insert
                    return po.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_Sequence", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new PiDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        /// <summary>The project, checked: it exists and is open, unless the order already had it.</summary>
        private async Task<int?> CheckProjectAsync(int? projectId, int? kept)
        {
            if (projectId is not > 0) return null;
            if (projectId == kept) return projectId;
            if (_projects is null) throw new PiDomainException("Projects are not available.");
            var p = await _projects.GetAsync(projectId.Value) ?? throw new PiDomainException("The project was not found.");
            if (!p.IsActive || p.Status == "Completed") throw new PiDomainException($"Project {p.Code} is closed for new orders.");
            return p.Id;
        }

        public async Task SetOrderProjectAsync(int id, int? projectId)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var po = await LoadOrderAsync(id);
            po.SetProject(await CheckProjectAsync(projectId, po.ProjectId), _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task<IReadOnlyList<Erp.Core.Contracts.Construction.ProjectLookupDto>> ListProjectsAsync() =>
            _projects is null ? Array.Empty<Erp.Core.Contracts.Construction.ProjectLookupDto>() : await _projects.ListAsync(openOnly: true);

        /// <summary>Keeps the requisition's "ordered" quantities equal to what its orders say, whenever order lines change.</summary>
        private async Task ApplyRequisitionDeltasAsync(PurchaseOrder po, Dictionary<int, decimal> before, Dictionary<int, decimal> after)
        {
            if (po.RequisitionId is not int prId) return;
            var pr = await LoadRequisitionAsync(prId);
            foreach (var lineId in before.Keys.Union(after.Keys))
            {
                var delta = after.GetValueOrDefault(lineId) - before.GetValueOrDefault(lineId);
                if (delta > 0) pr.RegisterOrdered(lineId, delta);
                else if (delta < 0) pr.ReleaseOrdered(lineId, -delta);
            }
        }

        public async Task<int> CreateOrderFromRequisitionAsync(int requisitionId, int supplierId)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var supplier = await RequireSuppliers().GetByIdAsync(supplierId);
            if (supplier is null || !supplier.IsActive) throw new PiDomainException("Choose an active supplier.");
            var today = DateTime.Today;
            var by = _user.UserName;

            return await _uow.ExecuteInTransactionAsync(async () =>
            {
                var pr = await LoadRequisitionAsync(requisitionId);
                if (pr.Status != RequisitionStatus.Approved) throw new PiDomainException("Only an approved requisition with open quantities can be ordered.");
                var open = pr.Lines.Where(l => l.RemainingQuantity > 0).ToList();
                if (open.Count == 0) throw new PiDomainException("Everything on this requisition is already ordered.");

                var products = await ProductsAsync(open.Select(l => l.ProductId));
                var ids = open.Select(l => l.ProductId).ToList();
                var links = await _uow.SupplierProducts.Query().AsNoTracking()
                    .Where(s => s.SupplierId == supplierId && ids.Contains(s.ProductId) && !s.IsDeleted).ToListAsync();

                var inputs = new List<OrderLineInput>();
                foreach (var l in open)
                {
                    var p = products[l.ProductId];
                    if (!p.IsActive) throw new PiDomainException($"The product {p.Code} is inactive.");
                    var link = links.FirstOrDefault(s => s.ProductId == l.ProductId);
                    var price = link is { LastPrice: > 0 } ? link.LastPrice : p.PurchasePrice;
                    if (price <= 0) throw new PiDomainException($"No price is known for {p.Code}. Set its purchase price or this supplier's price on the product first.");
                    inputs.Add(new OrderLineInput(l.ProductId, l.RemainingQuantity, price, l.Id));
                }

                var number = await DocumentNumbers.NextAsync(_uow, "PO", "PO", today, by);
                var expected = pr.NeededBy.Date < today ? today : pr.NeededBy.Date;
                var po = PurchaseOrder.Create(number, supplierId, expected, supplier.PaymentTermsDays, null, $"From requisition {pr.Number}", today, by, requisitionId: pr.Id);
                po.SetLines(inputs, by);
                await _uow.PurchaseOrders.AddAsync(po);
                foreach (var i in inputs) pr.RegisterOrdered(i.RequisitionLineId!.Value, i.Quantity);
                await _uow.SaveChangesAsync();   // the new id exists only after the insert
                return po.Id;
            });
        }

        public async Task<int> CreateOrderFromRfqAsync(int rfqId)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            return await _uow.ExecuteInTransactionAsync(async () =>
            {
                var rfq = await _uow.Rfqs.Query().Include(r => r.Lines).Include(r => r.Quotations).ThenInclude(q => q.Lines)
                    .FirstOrDefaultAsync(r => r.Id == rfqId && !r.IsDeleted) ?? throw new PiDomainException("The RFQ was not found.");
                if (rfq.Status != RfqStatus.Awarded || rfq.AwardedQuotationId is not int quotationId)
                    throw new PiDomainException("Select a supplier on the RFQ first.");
                if (await _uow.PurchaseOrders.ExistsAsync(o => o.QuotationId == quotationId && o.Status != PurchaseOrderStatus.Cancelled && !o.IsDeleted))
                    throw new PiDomainException("A purchase order was already created from this quotation.");
                var quote = rfq.Quotations.First(q => q.Id == quotationId);
                var productByLine = rfq.Lines.ToDictionary(l => l.Id, l => l.ProductId);

                var inputs = quote.Lines.Select(l => new OrderLineInput(productByLine[l.RfqLineId], l.Quantity, l.UnitPrice)).ToList();
                await CheckProductsAsync(inputs.Select(i => i.ProductId));
                var expected = today.AddDays(quote.LeadTimeDays);
                var number = await DocumentNumbers.NextAsync(_uow, "PO", "PO", today, by);
                var po = PurchaseOrder.Create(number, quote.SupplierId, expected, quote.PaymentTermsDays, null, $"From {rfq.Number}", today, by, rfqId: rfq.Id, quotationId: quote.Id);
                po.SetLines(inputs, by);
                await _uow.PurchaseOrders.AddAsync(po);
                await _uow.SaveChangesAsync();   // the new id exists only after the insert
                return po.Id;
            });
        }

        public async Task SubmitOrderAsync(int id)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var po = await LoadOrderAsync(id);
            po.Submit(_user.UserName, DateTime.UtcNow);
            await _uow.SaveChangesAsync();
        }

        public async Task ApproveOrderAsync(int id)
        {
            Require(PurchaseInventoryPermissions.PoApprove);
            try
            {
                // Approving is when we buy: a prospect becomes a supplier, and Accounting gets its supplier party, in the same transaction.
                await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var po = await LoadOrderAsync(id);
                    po.Approve(_user.UserName, CanSelfApprove, DateTime.UtcNow);
                    var supplier = await _suppliers.GetByIdAsync(po.SupplierId) ?? throw new PiDomainException("The supplier of this order was not found.");
                    if (!supplier.IsActive) throw new PiDomainException($"{supplier.Name} is inactive in the supplier directory.");
                    // Saved together with the supplier's promotion (or at the end of the transaction).
                    await SupplierPromotion.EnsureAsync(_uow, _supplierParties, po.SupplierId, _user.UserName);
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new PiDomainException("Someone else changed this order or its supplier at the same moment. Please try again.");
            }
        }

        public async Task RejectOrderAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.PoApprove);
            var po = await LoadOrderAsync(id);
            po.Reject(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task MarkOrderSentAsync(int id)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var po = await LoadOrderAsync(id);
            po.MarkSent(DateTime.Today, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelOrderAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                var po = await LoadOrderAsync(id);
                await RequireNoPendingReceiptAsync(id);
                if (po.IsBilledUpfront) throw new PiDomainException("This order is billed in full. Take the bill back first.");
                if (await _uow.SupplierPayments.ExistsAsync(p => p.OrderId == id && !p.IsDeleted && p.Status == SupplierPaymentStatus.Recorded))
                    throw new PiDomainException("Money was paid on this order. Cancel the payments first.");
                po.Cancel(reason, _user.UserName);
                // Give the quantities back to the requisition so it can be ordered again.
                var linked = po.Lines.Where(l => l.RequisitionLineId != null).ToDictionary(l => l.RequisitionLineId!.Value, l => l.Quantity);
                await ApplyRequisitionDeltasAsync(po, linked, new Dictionary<int, decimal>());
                return true;
            });
        }

        public async Task CloseOrderAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.PoManage);
            var po = await LoadOrderAsync(id);
            await RequireNoPendingReceiptAsync(id);
            po.Close(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }
    }
}
