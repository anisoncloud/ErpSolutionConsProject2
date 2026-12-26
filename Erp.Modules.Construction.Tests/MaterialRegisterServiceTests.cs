using Erp.Core.Contracts.Inventory;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Security;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    public class MaterialRegisterServiceTests : ServiceTestBase
    {
        private static readonly DateTime Today = DateTime.Today;
        private readonly int _p1, _p2, _closed, _cement;

        public MaterialRegisterServiceTests()
        {
            using var db = Db();
            Project P(string code, ProjectStatus status) { var p = Project.Create(code, "Site " + code, null, null, null, null, 0, null, "t"); p.SetStatus(status, "t"); db.Add(p); return p; }
            var (p1, p2, closed) = (P("P1", ProjectStatus.Running), P("P2", ProjectStatus.Running), P("P9", ProjectStatus.Completed));
            var bag = new UnitOfMeasure { Code = "BAG", Name = "Bag" };
            var category = new ProductCategory { Code = "CON", Name = "Materials" };
            db.AddRange(bag, category);
            db.SaveChanges();
            var cement = new Product { Code = "CEM-OPC", Name = "Cement (OPC)", CategoryId = category.Id, UnitOfMeasureId = bag.Id, IsStocked = true };
            db.Add(cement);
            db.SaveChanges();
            (_p1, _p2, _closed, _cement) = (p1.Id, p2.Id, closed.Id, cement.Id);
        }

        private MaterialRegisterService Registers(TestUser? user = null)
        {
            var uow = new UnitOfWork(Db());
            return new MaterialRegisterService(uow, user ?? As("incharge"), new ProductCatalogQuery(uow));
        }

        private MaterialRegisterEditDto Delivery(int? project = null, DateTime? date = null, string? supplier = null, params (string Name, decimal Qty, string? Unit)[] lines) => new()
        {
            ProjectId = project ?? _p1, ReceivedDate = date ?? Today, SupplierName = supplier, ChallanNo = "C-7",
            Lines = lines.Select(l => new MaterialRegisterLineDto { MaterialName = l.Name, Quantity = l.Qty, Unit = l.Unit }).ToList()
        };

        [Fact]
        public async Task A_day_can_have_several_registers_and_known_materials_are_linked_to_the_product()
        {
            var first = await Registers().SaveAsync(Delivery(lines: new (string, decimal, string?)[] { ("cement (opc)", 100m, null), ("Wheelbarrow", 2m, "PCS"), ("", 0m, null) }));
            var second = await Registers().SaveAsync(Delivery(lines: ("Sand", 400m, "CFT")));

            var saved = (await Registers().GetAsync(first))!;
            Assert.Equal($"MR-{Today.Year}-0001", saved.Number);
            Assert.Equal($"MR-{Today.Year}-0002", (await Registers().GetAsync(second))!.Number);
            Assert.Equal("P1 - Site P1", saved.ProjectLabel);
            Assert.Equal(new[] { ("Cement (OPC)", 100m, "BAG"), ("Wheelbarrow", 2m, "PCS") }, saved.Lines.Select(l => (l.MaterialName!, l.Quantity, l.Unit!)));
            using var db = Db();
            Assert.Equal(new int?[] { _cement, null }, db.Set<MaterialRegisterLine>().Where(l => l.RegisterId == first).OrderBy(l => l.LineNo).Select(l => l.ProductId));
            Assert.Equal(2, (await Registers().ListAsync(new() { From = Today, To = Today })).Count);
        }

        [Fact]
        public async Task Registers_and_received_materials_are_filtered_by_date_project_and_material()
        {
            await Registers().SaveAsync(Delivery(date: Today.AddDays(-3), supplier: "Karim Traders", lines: new[] { ("Sand", 300m, "CFT"), ("Bricks", 1000m, "PCS") }));
            var entered = await Registers().SaveAsync(Delivery(supplier: "Rahim", lines: ("Sand", 200m, "cft")));
            await Registers().SaveAsync(Delivery(_p2, lines: ("Sand", 50m, "CFT")));
            var cancelled = await Registers().SaveAsync(Delivery(lines: ("Sand", 999m, "CFT")));
            await Registers().CancelAsync(cancelled, "written twice");
            await Registers().MarkEnteredAsync(entered, "GRN-1");

            Assert.Single(await Registers().ListAsync(new() { To = Today.AddDays(-1) }));
            Assert.Single(await Registers().ListAsync(new() { ProjectId = _p2 }));
            Assert.Equal(entered, Assert.Single(await Registers().ListAsync(new() { Status = MaterialRegisterStatus.Entered })).Id);

            var all = await Registers().ReceivedAsync(new());
            Assert.Equal(4, all.Rows.Count);
            Assert.Equal(Today, all.Rows[0].ReceivedDate);
            var sand = all.Totals.Single(t => t.MaterialName == "Sand");
            Assert.Equal((550m, 350m, 3), (sand.Quantity, sand.NotEntered, sand.Deliveries));

            // A material search leaves out what else came on the truck; a supplier search keeps the whole delivery.
            Assert.All((await Registers().ReceivedAsync(new() { Term = "Sand" })).Rows, r => Assert.Equal("Sand", r.MaterialName));
            Assert.Equal(2, (await Registers().ReceivedAsync(new() { Term = "Karim" })).Rows.Count);
            Assert.Single((await Registers().ReceivedAsync(new() { ProjectId = _p1, From = Today, To = Today })).Rows);
        }

        [Fact]
        public async Task A_register_can_be_corrected_until_it_is_entered()
        {
            var id = await Registers().SaveAsync(Delivery(lines: ("Sand", 300m, "CFT")));
            var edit = (await Registers().GetForEditAsync(id))!;
            edit.Lines[0].Quantity = 320;
            await Registers().SaveAsync(edit);
            Assert.Equal(320m, (await Registers().GetAsync(id))!.Lines.Single().Quantity);

            await Registers().MarkEnteredAsync(id, "GRN-2026-0004");
            Assert.Null(await Registers().GetForEditAsync(id));
            await Refused(() => Registers().SaveAsync(edit), "already entered");
            await Refused(() => Registers().CancelAsync(id, "mistake"), "already entered");
            await Refused(() => Registers().MarkEnteredAsync(id, null), "already entered");

            await Registers().UndoEnteredAsync(id);
            var open = (await Registers().GetAsync(id))!;
            Assert.Equal(MaterialRegisterStatus.Received, open.Status);
            Assert.Null(open.EntryReference);
            await Registers().CancelAsync(id, "wrong site");
            await Refused(() => Registers().SaveAsync(edit), "cancelled");
        }

        [Fact]
        public async Task Wrong_entries_are_refused()
        {
            await Refused(() => Registers().SaveAsync(Delivery()), "at least one material");
            await Refused(() => Registers().SaveAsync(Delivery(lines: ("Sand", 0m, "CFT"))), "quantity of Sand");
            await Refused(() => Registers().SaveAsync(Delivery(lines: ("Sand", 5m, null))), "unit of Sand");
            await Refused(() => Registers().SaveAsync(Delivery(lines: ("", 5m, "CFT"))), "material on every row");
            await Refused(() => Registers().SaveAsync(Delivery(date: Today.AddDays(1), lines: ("Sand", 5m, "CFT"))), "future");
            await Refused(() => Registers().SaveAsync(Delivery(_closed, lines: ("Sand", 5m, "CFT"))), "closed");
            await Refused(() => Registers().SaveAsync(Delivery(0, lines: ("Sand", 5m, "CFT"))), "Choose the project");
        }

        [Fact]
        public async Task The_site_writes_and_the_office_marks()
        {
            var site = As("incharge", ConstructionPermissions.RegisterMarkEntered);
            var office = As("office", ConstructionPermissions.RegisterManage);
            var id = await Registers(site).SaveAsync(Delivery(lines: ("Sand", 5m, "CFT")));
            await Refused(() => Registers(site).MarkEnteredAsync(id, null), "permission");
            await Refused(() => Registers(office).SaveAsync(Delivery(lines: ("Sand", 5m, "CFT"))), "permission");
            await Registers(office).MarkEnteredAsync(id, null);
            await Refused(() => Registers(site).UndoEnteredAsync(id), "permission");
            await Refused(() => Registers(As("x", ConstructionPermissions.RegisterView)).ListAsync(new()), "permission");
        }

        [Fact]
        public void The_site_incharge_role_holds_the_register_and_nothing_else()
        {
            Assert.True(ConstructionPermissions.IsRegisterOnly(StandardRoles.Find("Site Incharge")!.Permissions));
            Assert.False(ConstructionPermissions.IsRegisterOnly(StandardRoles.Find("Site Engineer")!.Permissions));
            Assert.False(ConstructionPermissions.IsRegisterOnly(Array.Empty<string>()));
        }
    }
}
