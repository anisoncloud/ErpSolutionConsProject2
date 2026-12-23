using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    public class ProjectMaterialReport : IProjectMaterialReport
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        public ProjectMaterialReport(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        private async Task<Dictionary<int, Product>> ProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        }

        public Task<IReadOnlyList<MaterialPurchaseLine>> PurchaseLinesAsync(ProjectMaterialFilter f) => LinesAsync(f, ordered: false);

        public Task<IReadOnlyList<MaterialPurchaseLine>> BoughtLinesAsync(ProjectMaterialFilter f) => LinesAsync(f, ordered: true);

        /// <summary>Statuses in which an order counts as bought.</summary>
        private static readonly PurchaseOrderStatus[] Placed =
        {
            PurchaseOrderStatus.Approved, PurchaseOrderStatus.Sent, PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.Received, PurchaseOrderStatus.Closed
        };

        /// <summary>Direct purchases and receipts; with <paramref name="ordered"/>, the projects' orders stand in for their receipts.</summary>
        private async Task<IReadOnlyList<MaterialPurchaseLine>> LinesAsync(ProjectMaterialFilter f, bool ordered)
        {
            var projects = f.ProjectIds.ToList();
            var stores = f.WarehouseIds.ToList();
            var from = f.From?.Date ?? DateTime.MinValue;
            var to = f.To?.Date ?? DateTime.MaxValue.Date;

            var direct = await _uow.DirectPurchases.Query().AsNoTracking().Include(p => p.Lines)
                .Where(p => !p.IsDeleted && p.Status == DirectPurchaseStatus.Posted && p.PurchaseDate >= from && p.PurchaseDate <= to
                            && ((p.ProjectId != null && projects.Contains(p.ProjectId.Value)) || stores.Contains(p.WarehouseId)))
                .ToListAsync();
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Include(r => r.Lines)
                .Where(r => !r.IsDeleted && r.Status == GoodsReceiptStatus.Posted && r.ReceiptDate >= from && r.ReceiptDate <= to && stores.Contains(r.WarehouseId))
                .ToListAsync();

            var orders = new List<PurchaseOrder>();
            if (ordered)
            {
                orders = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines)
                    .Where(o => !o.IsDeleted && o.ProjectId != null && projects.Contains(o.ProjectId.Value) && Placed.Contains(o.Status)
                                && o.OrderDate >= from && o.OrderDate <= to)
                    .ToListAsync();
                // An order with a project counts as a whole, in its own period: its receipts must not count again.
                var receivedOrders = receipts.Select(r => r.OrderId).Distinct().ToList();
                var withProject = await _uow.PurchaseOrders.Query().AsNoTracking()
                    .Where(o => receivedOrders.Contains(o.Id) && o.ProjectId != null).Select(o => o.Id).ToListAsync();
                receipts = receipts.Where(r => !withProject.Contains(r.OrderId)).ToList();
            }

            var supplierIds = direct.Where(p => p.SupplierId != null).Select(p => p.SupplierId!.Value).Concat(receipts.Select(r => r.SupplierId))
                .Concat(orders.Select(o => o.SupplierId)).Distinct().ToList();
            var suppliers = await _uow.Suppliers.Query().AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
            var products = await ProductsAsync(direct.SelectMany(p => p.Lines.Select(l => l.ProductId)).Concat(receipts.SelectMany(r => r.Lines.Select(l => l.ProductId)))
                .Concat(orders.SelectMany(o => o.Lines.Select(l => l.ProductId))));

            MaterialPurchaseLine Line(DateTime date, string source, int id, string number, int? projectId, int warehouseId, string seller, bool hasSupplier,
                int productId, decimal quantity, decimal rate, decimal amount, decimal? trucks, string? vehicle, string? challan, decimal? received = null)
            {
                var p = products.GetValueOrDefault(productId);
                return new MaterialPurchaseLine(date, source, id, number, projectId, warehouseId, seller, hasSupplier, productId, p?.Code ?? "?", p?.Name ?? "?",
                    p?.UnitOfMeasure?.Code, p?.IsStocked ?? true, quantity, rate, amount, trucks, vehicle, challan, received);
            }

            var lines = new List<MaterialPurchaseLine>();
            foreach (var p in direct)
            {
                var seller = p.SupplierId is int s ? suppliers.GetValueOrDefault(s) ?? $"Supplier #{s}" : p.VendorName ?? "Cash purchase";
                lines.AddRange(p.Lines.OrderBy(l => l.LineNo).Select(l => Line(p.PurchaseDate, "Direct purchase", p.Id, p.Number, p.ProjectId, p.WarehouseId,
                    seller, p.SupplierId != null, l.ProductId, l.Quantity, l.UnitPrice, l.Amount, l.TruckCount, l.VehicleNo, l.ChallanNo)));
            }
            foreach (var r in receipts)
            {
                var seller = suppliers.GetValueOrDefault(r.SupplierId) ?? $"Supplier #{r.SupplierId}";
                lines.AddRange(r.Lines.Where(l => l.AcceptedQuantity > 0).OrderBy(l => l.Id).Select(l => Line(r.ReceiptDate, "Goods receipt", r.Id, r.Number, null,
                    r.WarehouseId, seller, true, l.ProductId, l.AcceptedQuantity, l.UnitCost, Math.Round(l.AcceptedQuantity * l.UnitCost, 2, MidpointRounding.AwayFromZero),
                    null, null, r.DeliveryNote)));
            }
            foreach (var o in orders)
            {
                var seller = suppliers.GetValueOrDefault(o.SupplierId) ?? $"Supplier #{o.SupplierId}";
                var closed = o.Status == PurchaseOrderStatus.Closed;   // closed short: the rest will not come
                lines.AddRange(o.Lines.Where(l => !closed || l.ReceivedQuantity > 0).OrderBy(l => l.Id).Select(l => Line(o.OrderDate, "Purchase order", o.Id, o.Number,
                    o.ProjectId, 0, seller, true, l.ProductId, closed ? l.ReceivedQuantity : l.Quantity, l.UnitPrice, closed ? l.ReceivedValue : l.Total,
                    null, null, null, l.ReceivedQuantity)));
            }
            return lines.OrderBy(l => l.Date).ThenBy(l => l.Number).ToList();
        }

        public async Task<IReadOnlyList<MaterialIssueLine>> IssueLinesAsync(ProjectMaterialFilter f)
        {
            var projects = f.ProjectIds.ToList();
            var from = f.From?.Date ?? DateTime.MinValue;
            var to = f.To?.Date ?? DateTime.MaxValue.Date;
            var issues = await _uow.StockIssues.Query().AsNoTracking().Include(i => i.Lines)
                .Where(i => !i.IsDeleted && i.Status == StockIssueStatus.Posted && i.ProjectId != null && projects.Contains(i.ProjectId.Value)
                            && i.IssueDate >= from && i.IssueDate <= to)
                .ToListAsync();
            var products = await ProductsAsync(issues.SelectMany(i => i.Lines.Select(l => l.ProductId)));
            return issues.SelectMany(i => i.Lines.OrderBy(l => l.Id).Select(l =>
            {
                var p = products.GetValueOrDefault(l.ProductId);
                return new MaterialIssueLine(i.IssueDate, i.Id, i.Number, i.ProjectId, i.WorkArea, i.IssuedTo, l.ProductId, p?.Code ?? "?", p?.Name ?? "?",
                    p?.UnitOfMeasure?.Code, l.Quantity, l.Value);
            })).OrderBy(l => l.Date).ThenBy(l => l.Number).ToList();
        }

        public async Task<IReadOnlyList<OrderPaidAheadRow>> OrdersPaidAheadAsync(ProjectMaterialFilter f)
        {
            var projects = f.ProjectIds.ToList();
            var to = f.To?.Date ?? DateTime.MaxValue.Date;
            var before = f.From?.Date.AddDays(-1);   // paid ahead at the start = as of the day before
            var orders = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines)
                .Where(o => !o.IsDeleted && o.ProjectId != null && projects.Contains(o.ProjectId.Value)).ToListAsync();
            var ids = orders.Select(o => o.Id).ToList();
            var payments = await _uow.SupplierPayments.Query().AsNoTracking()
                .Where(p => !p.IsDeleted && p.Status == SupplierPaymentStatus.Recorded && ids.Contains(p.OrderId) && p.PaymentDate <= to)
                .OrderBy(p => p.PaymentDate).ThenBy(p => p.Id).ToListAsync();
            if (payments.Count == 0) return Array.Empty<OrderPaidAheadRow>();
            var paidIds = payments.Select(p => p.OrderId).Distinct().ToList();
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Include(r => r.Lines)
                .Where(r => !r.IsDeleted && r.Status == GoodsReceiptStatus.Posted && paidIds.Contains(r.OrderId) && r.ReceiptDate <= to)
                .ToListAsync();
            var received = receipts.SelectMany(r => r.Lines.Select(l => new
            {
                r.OrderId, r.ReceiptDate, Value = Math.Round(l.AcceptedQuantity * l.UnitCost, 2, MidpointRounding.AwayFromZero)
            })).ToList();
            var supplierIds = orders.Where(o => paidIds.Contains(o.Id)).Select(o => o.SupplierId).Distinct().ToList();
            var suppliers = await _uow.Suppliers.Query().AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);

            static decimal Ahead(decimal paid, decimal got) => Math.Max(0, paid - got);
            return orders.Where(o => paidIds.Contains(o.Id)).OrderBy(o => o.OrderDate).ThenBy(o => o.Number).Select(o =>
            {
                var mine = payments.Where(p => p.OrderId == o.Id).ToList();
                var got = received.Where(r => r.OrderId == o.Id).ToList();
                var atStart = before is DateTime b
                    ? Ahead(mine.Where(p => p.PaymentDate <= b).Sum(p => p.Amount), got.Where(r => r.ReceiptDate <= b).Sum(r => r.Value))
                    : 0m;
                var inPeriod = mine.Where(p => f.From is null || p.PaymentDate >= f.From.Value.Date)
                    .Select(p => new OrderPaymentLine(p.PaymentDate, p.Id, p.Number, p.Amount, p.Reference)).ToList();
                return new OrderPaidAheadRow(o.Id, o.Number, o.ProjectId!.Value, suppliers.GetValueOrDefault(o.SupplierId) ?? $"Supplier #{o.SupplierId}",
                    o.OrderDate, o.Status.ToString(), o.Total, mine.Sum(p => p.Amount), got.Sum(r => r.Value), atStart, inPeriod);
            }).ToList();
        }

        public async Task<IReadOnlyList<MaterialBalanceRow>> BalanceAsync(int warehouseId, DateTime from, DateTime to)
        {
            var start = from.Date;
            var end = to.Date;
            var rows = await _uow.StockMovements.Query().AsNoTracking().Where(m => m.WarehouseId == warehouseId && m.Date <= end)
                .GroupBy(m => new { m.ProductId, m.Type, Before = m.Date < start })
                .Select(g => new { g.Key.ProductId, g.Key.Type, g.Key.Before, Quantity = g.Sum(m => m.Quantity), Value = g.Sum(m => m.Value) })
                .ToListAsync();
            var products = await ProductsAsync(rows.Select(r => r.ProductId));
            var received = new[] { StockMovementType.Receipt, StockMovementType.ReceiptReversal, StockMovementType.DirectPurchase, StockMovementType.DirectPurchaseReversal };
            var issued = new[] { StockMovementType.Issue, StockMovementType.IssueReversal };
            return rows.GroupBy(r => r.ProductId).Select(g =>
            {
                var p = products.GetValueOrDefault(g.Key);
                var opening = g.Where(r => r.Before).Sum(r => r.Quantity);
                var inPeriod = g.Where(r => !r.Before).ToList();
                var rec = inPeriod.Where(r => received.Contains(r.Type)).Sum(r => r.Quantity);
                var iss = -inPeriod.Where(r => issued.Contains(r.Type)).Sum(r => r.Quantity);
                var other = inPeriod.Where(r => !received.Contains(r.Type) && !issued.Contains(r.Type)).Sum(r => r.Quantity);
                return new MaterialBalanceRow(g.Key, p?.Code ?? "?", p?.Name ?? "?", p?.UnitOfMeasure?.Code, opening, rec, iss, other,
                    opening + rec - iss + other, g.Sum(r => r.Value));
            })
            .Where(r => r.Opening != 0 || r.Received != 0 || r.Issued != 0 || r.Other != 0 || r.ClosingValue != 0)
            .OrderBy(r => r.ProductCode).ToList();
        }
    }
}
