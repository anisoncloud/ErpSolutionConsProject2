using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using A = Erp.Modules.Accounting;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>Supplier invoices and stock postings, against the real Accounting services behind the gateway.</summary>
    public class AccountingIntegrationTests : ServiceTestBase
    {
        private const string Grni = "GRNI", Variance = "PPV";
        private readonly string _inventory, _expense, _consumption, _adjustment, _prepaid;
        private readonly int _vatId;

        public AccountingIntegrationTests()
        {
            using var db = Db();
            var roots = Enum.GetValues<A.Enums.AccountType>()
                .ToDictionary(t => t, t => A.Entities.Account.CreateRoot(null, $"{(int)t}000", t.ToString(), t));
            var chart = A.Services.ChartTemplates.Build(roots);
            var grni = A.Entities.Account.CreateChild(chart.First(a => a.Name == "Current Liabilities"), Grni, "Goods received not invoiced", false);
            var variance = A.Entities.Account.CreateChild(roots[A.Enums.AccountType.Expense], Variance, "Price differences", false);
            db.AddRange(roots.Values);
            db.AddRange(chart);
            db.AddRange(grni, variance);
            db.SaveChanges();

            A.Entities.Account Named(string name) => chart.First(a => a.Name == name);
            // A supplier entered by hand in Accounting, not in the directory (used by the import test).
            var manual = A.Entities.Party.Create(null, A.Enums.PartyKind.Supplier, "S7", "Power Company", Named("Accounts Payable"), "test");
            manual.Id = 70;
            var vat = A.Entities.TaxCode.Create(null, "VAT15", "Input VAT", A.Enums.TaxKind.InputVat, 15, Today.AddYears(-1), null,
                Named("VAT Receivable (Input VAT)"), default, null, "test");
            db.AddRange(manual, vat);
            db.SaveChanges();

            _vatId = vat.Id;
            _inventory = Named("Inventory").Code;
            _expense = Named("Miscellaneous Expenses").Code;
            _consumption = Named("Cost of Goods Sold").Code;
            _adjustment = Named("Office Supplies").Code;
            _prepaid = Named("Advances and Prepayments").Code;
        }

        private IPurchaseAccountingGateway Gateway()
        {
            var uow = Uow();
            var user = new Accountant();
            var audit = new A.Services.AuditService(uow, user);
            return new A.Services.PurchaseAccountingGateway(uow, user, new A.Services.AccountingIntegrationService(uow, user, audit),
                new A.Services.VoucherService(uow, user, audit, new A.Services.BangladeshTaxPolicy(), new NoEvents()));
        }

        private A.Services.SupplierPartyService Parties(A.Services.AccountingOptions? options = null)
        {
            var uow = Uow();
            var user = new Accountant();
            return new A.Services.SupplierPartyService(uow, user, new A.Services.AuditService(uow, user), options);
        }

        private A.Services.SupplierQuery AccountingSuppliers() => new(Uow());

        // Each service gets its own context, like a web request; the supplier-party service shares the purchasing context
        // (as one request's scoped UnitOfWork would), so approving and promoting are one unit of work.
        protected override PurchasingService Purchasing(TestUser? user = null)
        {
            var uow = Uow();
            var accountant = new Accountant();
            return new(uow, user ?? As("buyer"), new A.Services.SupplierPartyService(uow, accountant, new A.Services.AuditService(uow, accountant)));
        }

        private SupplierDirectoryService Directory(bool accounting)
        {
            var uow = Uow();
            var accountant = new Accountant();
            return accounting
                ? new(uow, As("buyer"), new A.Services.SupplierPartyService(uow, accountant, new A.Services.AuditService(uow, accountant)), new A.Services.SupplierQuery(uow))
                : new(uow, As("buyer"));
        }

        private List<A.Entities.Party> SupplierParties()
        {
            using var db = Db();
            return db.Set<A.Entities.Party>().Include(p => p.ControlAccount).Where(p => p.Kind == A.Enums.PartyKind.Supplier).ToList();
        }

        private SupplierInvoiceService Invoices(string who = "clerk")
        {
            var uow = Uow();
            var accountant = new Accountant();
            return new(uow, As(who), Gateway(), new A.Services.SupplierPartyService(uow, accountant, new A.Services.AuditService(uow, accountant)));
        }
        private AccountingPostingService Posting() => new(Uow(), As("clerk"), Gateway());

        private PostingSettingsDto Settings() => new()
        {
            InventoryAccount = _inventory, GrniAccount = Grni, NonStockAccount = _expense, ConsumptionAccount = _consumption,
            AdjustmentAccount = _adjustment, PriceVarianceAccount = Variance, PriceTolerancePercent = 2
        };

        private List<A.Entities.Voucher> Vouchers()
        {
            using var db = Db();
            return db.Set<A.Entities.Voucher>().Include(v => v.Lines).Where(v => !v.IsDeleted).ToList();
        }

        /// <summary>Debit minus credit of one account over every voucher.</summary>
        private decimal Net(string code)
        {
            using var db = Db();
            var id = db.Set<A.Entities.Account>().Single(a => a.Code == code).Id;
            return Vouchers().SelectMany(v => v.Lines).Where(l => l.AccountId == id).Sum(l => l.Debit - l.Credit);
        }

        private async Task<(int Order, int Receipt)> ReceivedAsync(decimal quantity = 6)
        {
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            return (order, await PostedReceiptAsync(order, quantity));
        }

        private async Task<int> InvoiceAsync(int order, string number, decimal quantity, decimal price, int? vat = null)
        {
            var form = await Invoices().NewForOrderAsync(order);
            form.SupplierInvoiceNo = number;
            form.VatCodeId = vat;
            form.Lines[0].Quantity = quantity;
            form.Lines[0].UnitPrice = price;
            return await Invoices().SaveAsync(form);
        }

        [Fact]
        public async Task Stock_entries_are_sent_once_and_the_ledger_agrees_with_stock()
        {
            await Refused(() => Posting().SendAllAsync(), "posting accounts");
            var (order, first) = await ReceivedAsync(4);
            await PostedReceiptAsync(order, 6);
            await Receiving().ReverseAsync(first, "wrong goods");
            var issue = await Documents().SaveIssueAsync(new IssueEditDto
            {
                WarehouseId = WarehouseId, IssueDate = Today, IssuedTo = "Workshop", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 2 } }
            });
            await Documents().PostIssueAsync(issue);

            var pending = await Posting().ListAsync(onlyNotSent: true);
            Assert.Equal(4, pending.Count);   // two receipts, one reversal, one issue
            Assert.Equal(4, await Posting().SendAllAsync());
            Assert.Equal(0, await Posting().SendAllAsync());
            await Posting().SendAsync(pending[0].Key);

            Assert.Equal(4, Vouchers().Count);
            Assert.All(Vouchers(), v => Assert.Equal(v.Lines.Sum(l => l.Debit), v.Lines.Sum(l => l.Credit)));
            Assert.Equal((await HeldAsync()).Value, Net(_inventory));
            Assert.Equal(-30m, Net(Grni));   // only the second receipt is still to be billed
        }

        [Fact]
        public async Task Settings_must_name_accounts_that_can_be_posted_to()
        {
            var settings = Settings();
            settings.InventoryAccount = "nope";
            await Refused(() => Posting().SaveSettingsAsync(settings), "cannot be posted to");
        }

        [Fact]
        public async Task Billing_is_limited_to_what_was_accepted()
        {
            var (order, _) = await ReceivedAsync();
            await Refused(() => InvoiceAsync(order, "B-1", 7, 5), "left to invoice");
        }

        [Fact]
        public async Task Remaining_quantity_and_supplier_number_are_enforced_across_invoices()
        {
            var (order, _) = await ReceivedAsync();
            await InvoiceAsync(order, "B-1", 4, 5);
            Assert.Equal(2m, Assert.Single((await Invoices().NewForOrderAsync(order)).Lines).Quantity);
            await Refused(() => InvoiceAsync(order, "B-1", 2, 5), "already entered");
        }

        [Fact]
        public async Task A_price_difference_needs_a_second_person_and_goes_to_the_variance_account()
        {
            var (order, receipt) = await ReceivedAsync();
            await Posting().SendAllAsync();
            var invoice = await InvoiceAsync(order, "B-1", 6, 6, _vatId);
            await Refused(() => Invoices().ApproveAsync(invoice, "agreed"), "someone else");
            await Refused(() => Invoices().SendAsync(invoice), "Approve");
            await Invoices("boss").ApproveAsync(invoice, "supplier raised the price");

            await Invoices().SendAsync(invoice);
            await Invoices().SendAsync(invoice);

            var details = (await Invoices().GetAsync(invoice))!;
            var voucher = Vouchers().Single(v => v.Id == details.VoucherId);
            Assert.Equal(A.Enums.VoucherType.Purchase, voucher.VoucherType);
            Assert.Equal(41.4m, voucher.Lines.Sum(l => l.Credit));   // 36 + 15% VAT owed to the supplier
            Assert.Equal(2, Vouchers().Count);                       // the receipt and one purchase voucher
            Assert.Equal(0m, Net(Grni));
            Assert.Equal(6m, Net(Variance));

            await Refused(() => Invoices().CancelAsync(invoice, "mistake"), "Accounting holds");
            await Refused(() => Receiving().ReverseAsync(receipt, "wrong delivery"), "supplier invoice");
        }

        [Fact]
        public async Task A_bill_below_the_order_price_adds_a_difference_journal()
        {
            var (order, _) = await ReceivedAsync();
            await Posting().SendAllAsync();
            var invoice = await InvoiceAsync(order, "B-2", 6, 4.95m);
            await Invoices().ApproveAsync(invoice, null);   // within the 2% tolerance
            await Invoices().SendAsync(invoice);

            var details = (await Invoices().GetAsync(invoice))!;
            Assert.True(details.NeedsDifferenceJournal);
            Assert.NotNull(details.VoucherId);
            Assert.NotNull(details.DifferenceVoucherId);
            Assert.Equal(0m, Net(Grni));
            Assert.Equal(-0.30m, Net(Variance));
        }

        [Fact]
        public async Task A_cancelled_invoice_frees_the_quantity_and_the_receipt()
        {
            var (order, receipt) = await ReceivedAsync();
            var invoice = await InvoiceAsync(order, "B-1", 6, 5);
            await Invoices().CancelAsync(invoice, "entered twice");
            Assert.Equal(6m, Assert.Single((await Invoices().NewForOrderAsync(order)).Lines).Quantity);
            await Receiving().ReverseAsync(receipt, "wrong delivery");
            Assert.Equal(SupplierInvoiceStatus.Cancelled, Assert.Single(await Invoices().ListAsync(null, "B-1")).Status);
        }

        [Fact]
        public async Task Only_the_preparer_edits_a_draft_invoice()
        {
            var (order, _) = await ReceivedAsync();
            var invoice = await InvoiceAsync(order, "B-1", 6, 5);
            var form = (await Invoices().GetForEditAsync(invoice))!;
            await Refused(() => Invoices("boss").SaveAsync(form), "prepared");
        }

        [Fact]
        public async Task A_prospect_becomes_an_accounting_supplier_when_its_first_order_is_approved()
        {
            Assert.Single(SupplierParties());   // only the manual one
            var draft = await Purchasing().SaveOrderAsync(new OrderEditDto
            {
                SupplierId = SupplierId, ExpectedDate = Today, Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = 1, UnitPrice = 5 } }
            });
            await Purchasing().SubmitOrderAsync(draft);
            Assert.Single(SupplierParties());   // ordering is not buying until the order is approved
            Assert.Equal(SupplierStage.Prospect, (await Directory().GetAsync(SupplierId))!.Stage);

            await Purchasing(As("boss")).ApproveOrderAsync(draft);
            var party = Assert.Single(SupplierParties(), p => p.PurchaseSupplierId == SupplierId);
            Assert.Equal("S7-2", party.Code);   // S7 is taken by the manual supplier
            Assert.Equal("Seven Traders", party.Name);
            Assert.Equal(30, party.PaymentTermsDays);
            Assert.Equal("Accounts Payable", party.ControlAccount!.Name);
            var supplier = (await Directory().GetAsync(SupplierId))!;
            Assert.Equal(SupplierStage.Supplier, supplier.Stage);
            Assert.Equal(party.Id, supplier.AccountingPartyId);

            await ApprovedOrderAsync();   // a second order does not make a second party
            Assert.Equal(2, SupplierParties().Count);
        }

        [Fact]
        public async Task Approval_is_refused_when_accounting_cannot_choose_the_payable_account()
        {
            using (var db = Db())
            {
                var payable = db.Set<A.Entities.Account>().Single(a => a.Name == "Accounts Payable");
                var parent = db.Set<A.Entities.Account>().Single(a => a.Id == payable.ParentId);
                var second = A.Entities.Account.CreateChild(parent, "AP2", "Other payables", false);
                second.SetFlags(false, false, true, null);
                db.Add(second);
                db.SaveChanges();
            }
            var id = await Purchasing().SaveOrderAsync(new OrderEditDto
            {
                SupplierId = SupplierId, ExpectedDate = Today, Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = 1, UnitPrice = 5 } }
            });
            await Purchasing().SubmitOrderAsync(id);
            await Refused(() => Purchasing(As("boss")).ApproveOrderAsync(id), "DefaultPayableControlAccountCode");
            Assert.Equal(PurchaseOrderStatus.Submitted, (await Purchasing().GetOrderAsync(id))!.Status);
            Assert.Single(SupplierParties());

            // With the account configured, it works.
            var uow = Uow();
            var accountant = new Accountant();
            var parties = new A.Services.SupplierPartyService(uow, accountant, new A.Services.AuditService(uow, accountant),
                new A.Services.AccountingOptions { DefaultPayableControlAccountCode = "AP2" });
            await new PurchasingService(uow, As("boss"), parties).ApproveOrderAsync(id);
            Assert.Equal("AP2", Assert.Single(SupplierParties(), p => p.PurchaseSupplierId == SupplierId).ControlAccount!.Code);
        }

        [Fact]
        public async Task Invoices_go_to_the_supplier_party_and_promote_a_supplier_approved_without_accounting()
        {
            await Posting().SaveSettingsAsync(Settings());
            var order = await base.Purchasing().SaveOrderAsync(new OrderEditDto
            {
                SupplierId = SupplierId, ExpectedDate = Today, Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = 6, UnitPrice = 5 } }
            });
            await base.Purchasing().SubmitOrderAsync(order);
            await base.Purchasing(As("boss")).ApproveOrderAsync(order);   // no Accounting: stays a prospect
            await PostedReceiptAsync(order, 6);
            var invoice = await InvoiceAsync(order, "B-9", 6, 5);
            await Invoices("boss").ApproveAsync(invoice, null);
            await Invoices().SendAsync(invoice);

            var party = Assert.Single(SupplierParties(), p => p.PurchaseSupplierId == SupplierId);
            Assert.Equal(party.Id, Assert.Single(Assert.Single(Vouchers(), v => v.VoucherType == A.Enums.VoucherType.Purchase).Lines, l => l.PartyId != null).PartyId);
        }

        [Fact]
        public async Task Accounting_suppliers_can_be_imported_and_contact_changes_flow_back()
        {
            var result = await Directory(accounting: true).ImportFromAccountingAsync();
            Assert.Equal(1, result.Imported);
            var imported = Assert.Single(await Directory().ListAsync("Power", null, includeInactive: true));
            Assert.Equal(SupplierStage.Supplier, imported.Stage);
            Assert.Equal("S7-2", imported.Code);   // S7 is already a directory code
            Assert.Equal(imported.Id, Assert.Single(SupplierParties()).PurchaseSupplierId);
            Assert.Equal(0, (await Directory(accounting: true).ImportFromAccountingAsync()).Imported);

            var form = (await Directory().GetForEditAsync(imported.Id))!;
            form.Name = "Power Company Ltd";
            form.Contacts.Add(new SupplierContactDto { Name = "Billing desk", Phone = "0123" });
            await Directory(accounting: true).SaveAsync(form);
            var party = Assert.Single(SupplierParties());
            Assert.Equal("Power Company Ltd", party.Name);
            Assert.Equal("Billing desk", party.ContactPerson);
        }

        // ---------------------------------------------------------------- direct purchases

        private string CashCode()
        {
            using var db = Db();
            return db.Set<A.Entities.Account>().Single(a => a.Name == "Cash in Hand").Code;
        }

        private DirectPurchaseService DirectPurchases() => new(Uow(), As("site"), Gateway());

        /// <summary>Like <see cref="Posting"/>, but able to make a prospect a supplier when a purchase on credit is sent.</summary>
        private AccountingPostingService PostingWithParties()
        {
            var uow = Uow();
            var accountant = new Accountant();
            return new(uow, As("clerk"), Gateway(), new A.Services.SupplierPartyService(uow, accountant, new A.Services.AuditService(uow, accountant)));
        }

        private async Task<int> PostedDirectPurchaseAsync(DirectPurchasePayment payment, int? supplierId, string? cash)
        {
            var id = await DirectPurchases().SaveAsync(new DirectPurchaseEditDto
            {
                PurchaseDate = Today, WarehouseId = WarehouseId, SupplierId = supplierId, VendorName = supplierId is null ? "Shop" : null,
                Payment = payment, CashAccountCode = cash, BillNo = "B-9",
                Lines =
                {
                    new DirectPurchaseLineEditDto { ProductId = ProductId, Quantity = 10, UnitPrice = 5 },
                    new DirectPurchaseLineEditDto { ProductId = ServiceId, Quantity = 1, UnitPrice = 30 }
                }
            });
            await DirectPurchases().PostAsync(id);
            return id;
        }

        [Fact]
        public async Task A_cash_purchase_is_a_journal_from_the_cash_account()
        {
            await Posting().SaveSettingsAsync(Settings());
            var cash = CashCode();
            Assert.Contains((await DirectPurchases().GetFormOptionsAsync()).CashAccounts, a => a.Code == cash);
            await Refused(() => DirectPurchases().SaveAsync(new DirectPurchaseEditDto
            {
                PurchaseDate = Today, WarehouseId = WarehouseId, VendorName = "Shop", CashAccountCode = _inventory,
                Lines = { new DirectPurchaseLineEditDto { ProductId = ProductId, Quantity = 1, UnitPrice = 1 } }
            }), "not an active cash or bank account");

            var id = await PostedDirectPurchaseAsync(DirectPurchasePayment.Cash, null, cash);
            var row = Assert.Single(await Posting().ListAsync(onlyNotSent: true));
            Assert.Equal($"DP:{id}", row.Key);
            Assert.Equal(80m, row.Amount);

            Assert.Equal(1, await Posting().SendAllAsync());
            var voucher = Assert.Single(Vouchers());
            Assert.Equal(A.Enums.VoucherType.Journal, voucher.VoucherType);
            Assert.Equal(50m, Net(_inventory));
            Assert.Equal(30m, Net(_expense));
            Assert.Equal(-80m, Net(cash));
            Assert.Equal(voucher.Id, (await DirectPurchases().GetAsync(id))!.VoucherId);

            // While Accounting holds the voucher, the purchase cannot be reversed here.
            await Refused(() => DirectPurchases().ReverseAsync(id, "wrong bill"), "Delete it in Accounting first");
        }

        [Fact]
        public async Task A_credit_purchase_is_owed_to_the_supplier_who_becomes_an_Accounting_supplier()
        {
            await Posting().SaveSettingsAsync(Settings());
            Assert.DoesNotContain(SupplierParties(), p => p.PurchaseSupplierId == SupplierId);
            var id = await PostedDirectPurchaseAsync(DirectPurchasePayment.Credit, SupplierId, null);

            Assert.Equal(1, await PostingWithParties().SendAllAsync());
            var party = Assert.Single(SupplierParties(), p => p.PurchaseSupplierId == SupplierId);
            var voucher = Assert.Single(Vouchers());
            Assert.Equal(A.Enums.VoucherType.Purchase, voucher.VoucherType);
            var owed = Assert.Single(voucher.Lines, l => l.PartyId == party.Id);
            Assert.Equal(80m, owed.Credit);
            Assert.Equal(Today.AddDays(30), owed.DueDate);
            Assert.Equal("B-9", voucher.Reference);
            Assert.Equal(50m, Net(_inventory));
            Assert.Equal(30m, Net(_expense));
            Assert.Equal(-80m, Net(party.ControlAccount!.Code));
            Assert.Equal(0, await PostingWithParties().SendAllAsync());
            Assert.Equal(id, (await Posting().ListAsync(onlyNotSent: false)).Single().DocumentId);
        }

        [Fact]
        public async Task A_purchase_reversed_before_it_was_sent_needs_no_voucher()
        {
            await Posting().SaveSettingsAsync(Settings());
            var id = await PostedDirectPurchaseAsync(DirectPurchasePayment.Cash, null, CashCode());
            await DirectPurchases().ReverseAsync(id, "wrong shop");
            Assert.Empty(await Posting().ListAsync(onlyNotSent: false));
            Assert.Equal(0, await Posting().SendAllAsync());
            await Refused(() => Posting().SendAsync($"DP:{id}"), "not found");
        }

        [Fact]
        public async Task Project_costs_carry_the_project_code_as_cost_center()
        {
            await Posting().SaveSettingsAsync(Settings());
            int store;
            using (var db = Db())
            {
                var w = new Erp.Modules.PurchaseInventory.Entities.Warehouse { Code = "SITE-P1", Name = "Site store - P1" };
                db.Add(w);
                db.SaveChanges();
                store = w.Id;
            }
            var projects = new FakeProjects();
            projects.Add(new Erp.Core.Contracts.Construction.ProjectLookupDto(5, "P1", "Mirpur", store, "Running", true));

            var purchases = new DirectPurchaseService(Uow(), As("site"), Gateway(), projects);
            var dp = await purchases.SaveAsync(new DirectPurchaseEditDto
            {
                PurchaseDate = Today, ProjectId = 5, VendorName = "Shop", CashAccountCode = CashCode(),
                Lines =
                {
                    new DirectPurchaseLineEditDto { ProductId = ProductId, Quantity = 10, UnitPrice = 5 },
                    new DirectPurchaseLineEditDto { ProductId = ServiceId, Quantity = 1, UnitPrice = 30 }
                }
            });
            await purchases.PostAsync(dp);
            var issues = new StockDocumentService(Uow(), As("site"), projects);
            var issue = await issues.SaveIssueAsync(new IssueEditDto
            {
                ProjectId = 5, IssueDate = Today, WorkArea = "Roof", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 4 } }
            });
            await issues.PostIssueAsync(issue);

            var posting = new AccountingPostingService(Uow(), As("clerk"), Gateway(), null, projects);
            Assert.Equal(2, await posting.SendAllAsync());

            using var check = Db();
            var accounts = check.Set<A.Entities.Account>().ToDictionary(a => a.Id, a => a.Code);
            var lines = Vouchers().SelectMany(v => v.Lines).Select(l => (Code: accounts[l.AccountId], l.CostCenter, l.Debit, l.Credit)).ToList();
            Assert.Contains(lines, l => l.Code == _consumption && l.CostCenter == "P1" && l.Debit == 20m);   // 4 x 5 used on the project
            Assert.Contains(lines, l => l.Code == _expense && l.CostCenter == "P1" && l.Debit == 30m);       // not stocked: a project cost at once
            Assert.All(lines.Where(l => l.Code == _inventory), l => Assert.Null(l.CostCenter));
            Assert.All(lines.Where(l => l.Code == CashCode()), l => Assert.Null(l.CostCenter));
        }

        // ================================================================ paid in full, delivered in installments

        private OrderPaymentService Payments(string who = "clerk", params string[] denied)
        {
            var uow = Uow();
            var accountant = new Accountant();
            return new(uow, As(who, denied), Gateway(), new A.Services.SupplierPartyService(uow, accountant, new A.Services.AuditService(uow, accountant)));
        }

        /// <summary>A fiscal year around today, so Accounting can post.</summary>
        private void OpenFiscalYear()
        {
            using var db = Db();
            db.Add(A.Entities.FiscalYear.Create(null, "FY", new DateTime(Today.Year, Today.Month, 1).AddMonths(-3)));
            db.SaveChanges();
        }

        /// <summary>Submits, approves and posts every draft voucher in Accounting.</summary>
        private async Task PostDraftsInAccountingAsync()
        {
            var uow = Uow();
            var user = new Accountant();
            var vouchers = new A.Services.VoucherService(uow, user, new A.Services.AuditService(uow, user), new A.Services.BangladeshTaxPolicy(), new NoEvents());
            foreach (var id in Vouchers().Where(v => v.Status == A.Enums.VoucherStatus.Draft).Select(v => v.Id).OrderBy(id => id).ToList())
            {
                await vouchers.SubmitAsync(id);
                await vouchers.ApproveAsync(id, null);
                await vouchers.PostAsync(id);
            }
        }

        private async Task<int> PaidAsync(int order, decimal amount)
        {
            var id = await Payments().RecordPaymentAsync(new OrderPaymentEditDto { OrderId = order, PaymentDate = Today, Amount = amount, CashAccountCode = CashCode(), Reference = "CHQ-1" });
            await Payments().SendPaymentAsync(id);
            return id;
        }

        private async Task<int> BilledAsync(int order, string number)
        {
            var form = await Invoices().NewForOrderAsync(order);
            form.SupplierInvoiceNo = number;
            var id = await Invoices().SaveAsync(form);
            await Invoices("boss").ApproveAsync(id, null);
            await Invoices().SendAsync(id);
            return id;
        }

        [Fact]
        public async Task Paid_in_full_and_billed_per_delivery_the_advance_is_matched_to_each_bill()
        {
            OpenFiscalYear();
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();   // 10 x 5 + 1 service x 100 = 150
            var payment = await PaidAsync(order, 150);
            await Refused(() => Purchasing().CancelOrderAsync(order, "changed our mind"), "Money was paid");

            var money = (await Payments().GetAsync(order))!;
            Assert.Equal((150m, 0m, 150m, 150m), (money.Paid, money.Billed, money.AdvanceLeft, money.StillToReceive));
            Assert.Equal("Draft", Assert.Single(money.Payments).VoucherStatus);
            Assert.Equal(A.Enums.VoucherType.Payment, Vouchers().Single(v => v.Id == money.Payments[0].VoucherId).VoucherType);

            // First delivery: 4 of the goods, billed at once.
            await PostedReceiptAsync(order, 4);
            await BilledAsync(order, "B-1");
            await Refused(() => Payments().BillUpfrontAsync(new UpfrontBillEditDto { OrderId = order, BillNo = "ALL-1" }), "bill each receipt");
            Assert.Equal(0m, await Payments().SettleAsync(order));   // nothing posted in Accounting yet
            await PostDraftsInAccountingAsync();
            Assert.Equal(20m, await Payments().SettleAsync(order));
            Assert.Equal(0m, await Payments().SettleAsync(order));   // already matched

            money = (await Payments().GetAsync(order))!;
            Assert.Equal((130m, 0m), (money.Payments[0].Unmatched, money.Bills[0].Outstanding));
            Assert.Equal((20m, 130m, 130m), (money.ReceivedValue, money.StillToReceive, money.AdvanceLeft));
            Assert.False(money.CanSettle);

            // The rest comes later, as needed.
            await PostedReceiptAsync(order, 6, withService: true);
            await BilledAsync(order, "B-2");
            await PostDraftsInAccountingAsync();
            Assert.True((await Payments().GetAsync(order))!.CanSettle);
            Assert.Equal(130m, await Payments().SettleAsync(order));

            money = (await Payments().GetAsync(order))!;
            Assert.Equal((0m, 0m, 0m), (money.Payments[0].Unmatched, money.StillToReceive, money.AdvanceLeft));
            Assert.All(money.Bills, b => Assert.Equal(0m, b.Outstanding));
            await Refused(() => Payments().CancelPaymentAsync(payment, "wrong"), "Accounting holds a voucher");
        }

        private A.Services.VoucherService AccountingVouchers()
        {
            var uow = Uow();
            var user = new Accountant();
            return new(uow, user, new A.Services.AuditService(uow, user), new A.Services.BangladeshTaxPolicy(), new NoEvents());
        }

        [Fact]
        public async Task An_unmatched_supplier_payment_can_be_reversed_in_Accounting()
        {
            OpenFiscalYear();
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            await PaidAsync(order, 150);
            await PostDraftsInAccountingAsync();
            var voucherId = (await Payments().GetAsync(order))!.Payments[0].VoucherId!.Value;

            var mirror = await AccountingVouchers().ReverseAsync(voucherId, Today, "test entry");

            Assert.Equal(A.Enums.VoucherStatus.Reversed, Vouchers().Single(v => v.Id == voucherId).Status);
            Assert.Equal(voucherId, Vouchers().Single(v => v.Id == mirror).ReversesVoucherId);
            using var db = Db();
            Assert.All(db.Set<A.Entities.OpenItem>().ToList(), i => Assert.Equal(0m, i.OutstandingAmount));
        }

        [Fact]
        public async Task A_reversal_never_takes_a_voucher_number_that_is_already_used()
        {
            OpenFiscalYear();
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            await PaidAsync(order, 50);
            await PaidAsync(order, 60);
            await PostDraftsInAccountingAsync();
            var payments = Vouchers().Where(v => v.VoucherType == A.Enums.VoucherType.Payment).OrderBy(v => v.VoucherNo).ToList();
            Assert.Equal(new[] { "PY-FY-00001", "PY-FY-00002" }, payments.Select(v => v.VoucherNo));

            // The counter no longer knows about them, as when a second fiscal year has the same name.
            using (var db = Db())
            {
                db.RemoveRange(db.Set<A.Entities.VoucherSequence>());
                db.SaveChanges();
            }

            var first = await AccountingVouchers().ReverseAsync(payments[0].Id, Today, "order cancelled");
            var second = await AccountingVouchers().ReverseAsync(payments[1].Id, Today, "order cancelled");
            Assert.Equal("PY-FY-00003", Vouchers().Single(v => v.Id == first).VoucherNo);
            Assert.Equal("PY-FY-00004", Vouchers().Single(v => v.Id == second).VoucherNo);
        }

        [Fact]
        public async Task Two_fiscal_years_cannot_have_the_same_name()
        {
            OpenFiscalYear();
            var uow = Uow();
            var user = new Accountant();
            var audit = new A.Services.AuditService(uow, user);
            var years = new A.Services.FiscalYearService(uow, user, audit, AccountingVouchers(), new NoEvents());
            var ex = await Assert.ThrowsAsync<A.Entities.AccountingDomainException>(() => years.CreateAsync(" fy ", Today.AddYears(2)));
            Assert.Contains("already", ex.Message);
        }

        [Fact]
        public async Task A_partly_matched_supplier_payment_is_reversed_after_its_match_is_removed()
        {
            OpenFiscalYear();
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            await PaidAsync(order, 150);
            await PostedReceiptAsync(order, 4);
            await BilledAsync(order, "B-1");
            await PostDraftsInAccountingAsync();
            await Payments().SettleAsync(order);
            var voucherId = (await Payments().GetAsync(order))!.Payments[0].VoucherId!.Value;
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => AccountingVouchers().ReverseAsync(voucherId, Today, "test entry"));
            Assert.Contains("Remove the matches first", ex.Message);

            A.Services.PartyService AccountingParties()
            {
                var uow = Uow();
                var user = new Accountant();
                return new(uow, user, new A.Services.AuditService(uow, user));
            }
            var match = Assert.Single((await AccountingVouchers().GetAsync(voucherId))!.Item!.Matches);
            await AccountingParties().RemoveMatchAsync(match.RemovableMatchId!.Value);
            await Assert.ThrowsAsync<A.Entities.AccountingDomainException>(() => AccountingParties().RemoveMatchAsync(match.RemovableMatchId!.Value));
            var money = (await Payments().GetAsync(order))!;
            Assert.Equal((150m, 20m), (money.Payments[0].Unmatched, money.Bills[0].Outstanding));

            await AccountingVouchers().ReverseAsync(voucherId, Today, "test entry");
            var reversed = (await AccountingVouchers().GetAsync(voucherId))!;
            Assert.Equal(A.Enums.VoucherStatus.Reversed, reversed.Status);
            var own = Assert.Single(reversed.Item!.Matches);
            Assert.Null(own.RemovableMatchId);   // the match with its own reversal stays
            using var db = Db();
            var ownId = db.Set<A.Entities.Allocation>().Single(a => a.IsApplied && !a.IsDeleted).Id;
            await Assert.ThrowsAsync<A.Entities.AccountingDomainException>(() => AccountingParties().RemoveMatchAsync(ownId));
        }

        [Fact]
        public async Task Billed_upfront_deliveries_clear_goods_paid_for_and_need_no_invoice()
        {
            OpenFiscalYear();
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            await Payments().BillUpfrontAsync(new UpfrontBillEditDto { OrderId = order, BillNo = "ALL-1", BillDate = Today });
            await Refused(() => Payments().SendUpfrontBillAsync(order), "goods-paid-for-not-received");
            var settings = Settings();
            settings.PrepaidGoodsAccount = _prepaid;
            await Posting().SaveSettingsAsync(settings);
            await Payments().SendUpfrontBillAsync(order);
            await Payments().SendUpfrontBillAsync(order);   // once only
            await PaidAsync(order, 150);
            await PostDraftsInAccountingAsync();
            Assert.Equal(150m, Net(_prepaid));
            Assert.Equal(150m, await Payments().SettleAsync(order));

            var money = (await Payments().GetAsync(order))!;
            Assert.True(money.IsBilledUpfront);
            Assert.Equal((150m, 150m, 0m, 0m), (money.Billed, money.Paid, money.AdvanceLeft, money.Payments[0].Unmatched));
            Assert.Equal(0m, Assert.Single(money.Bills).Outstanding);

            // Deliveries in installments: no invoice per delivery, each clears goods paid for, not received.
            await PostedReceiptAsync(order, 4);
            await Refused(() => Invoices().NewForOrderAsync(order), "billed in full");
            await Refused(() => Payments().CancelUpfrontBillAsync(order), "already received");
            await PostedReceiptAsync(order, 6, withService: true);
            Assert.Equal(2, await Posting().SendAllAsync());
            Assert.Contains((await Posting().ListAsync(false)), r => r.Description == "Goods received (paid in advance)");
            await PostDraftsInAccountingAsync();

            Assert.Equal(0m, Net(_prepaid));      // 150 billed, 20 + 130 received
            Assert.Equal(0m, Net(Grni));
            Assert.Equal(50m, Net(_inventory));
            Assert.Equal(PurchaseOrderStatus.Received, (await Purchasing().GetOrderAsync(order))!.Status);
        }

        [Fact]
        public async Task Payments_and_upfront_bills_can_be_taken_back_until_Accounting_has_them()
        {
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            var payment = await Payments().RecordPaymentAsync(new OrderPaymentEditDto { OrderId = order, PaymentDate = Today, Amount = 50, CashAccountCode = CashCode() });
            await Refused(() => Payments().RecordPaymentAsync(new OrderPaymentEditDto { OrderId = order, PaymentDate = Today, Amount = 50, CashAccountCode = _inventory }),
                "not an active cash or bank account");
            await Refused(() => Payments("clerk2", Security.PurchaseInventoryPermissions.InvoiceManage).CancelPaymentAsync(payment, "typo"), "permission");
            await Payments().CancelPaymentAsync(payment, "typo in the amount");
            Assert.Equal(0m, (await Payments().GetAsync(order))!.Paid);
            await Purchasing().CancelOrderAsync(order, "not needed");   // nothing paid any more

            var next = await ApprovedOrderAsync();
            await Payments().BillUpfrontAsync(new UpfrontBillEditDto { OrderId = next, BillNo = "ALL-2", BillDate = Today });
            await Refused(() => Payments().BillUpfrontAsync(new UpfrontBillEditDto { OrderId = next, BillNo = "ALL-3", BillDate = Today }), "already billed");
            await Refused(() => Purchasing().CancelOrderAsync(next, "not needed"), "billed in full");
            await Payments().CancelUpfrontBillAsync(next);
            Assert.True((await Payments().GetAsync(next))!.CanBillUpfront);

            await PostedReceiptAsync(next, 2);
            Assert.False((await Payments().GetAsync(next))!.CanBillUpfront);
            await Refused(() => Payments().BillUpfrontAsync(new UpfrontBillEditDto { OrderId = next, BillNo = "ALL-4", BillDate = Today }), "already received");
        }

        [Fact]
        public async Task A_payment_still_a_draft_in_Accounting_is_cancelled_after_its_draft_is_deleted()
        {
            await Posting().SaveSettingsAsync(Settings());
            var order = await ApprovedOrderAsync();
            var payment = await PaidAsync(order, 50);
            await Refused(() => Payments().CancelPaymentAsync(payment, "order cancelled"), "Delete the draft");

            var uow = Uow();
            var user = new Accountant();
            var vouchers = new A.Services.VoucherService(uow, user, new A.Services.AuditService(uow, user), new A.Services.BangladeshTaxPolicy(), new NoEvents());
            var draft = await vouchers.GetAsync(Vouchers().Single(v => v.Status == A.Enums.VoucherStatus.Draft).Id);
            Assert.False(draft!.IsEditable);   // kept equal to the payment
            Assert.True(draft.IsDeletable);    // but the page offers Delete draft
            Assert.NotNull(draft.SourceModule);
            await vouchers.DeleteDraftAsync(draft.Id);

            await Payments().CancelPaymentAsync(payment, "order cancelled");
            await Purchasing().CancelOrderAsync(order, "not needed");
        }

        [Fact]
        public async Task An_agreed_advance_is_tracked_until_paid_and_payments_are_listed_by_date()
        {
            await Posting().SaveSettingsAsync(Settings());
            OrderEditDto Order(decimal? advance, DateTime? due) => new()
            {
                SupplierId = SupplierId, OrderDate = Today.AddDays(-10), ExpectedDate = Today, AdvanceAmount = advance, AdvanceDueDate = due,
                Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = 10, UnitPrice = 5 }, new OrderLineEditDto { ProductId = ServiceId, Quantity = 1, UnitPrice = 100 } }
            };
            await Refused(() => Purchasing().SaveOrderAsync(Order(-1, null)), "negative");
            await Refused(() => Purchasing().SaveOrderAsync(Order(40, Today.AddDays(-11))), "before the order date");
            var order = await Purchasing().SaveOrderAsync(Order(40, Today.AddDays(-5)));
            Assert.Equal((40m, Today.AddDays(-5)), ((await Purchasing().GetOrderForEditAsync(order))!.AdvanceAmount, (await Purchasing().GetOrderAsync(order))!.AdvanceDueDate));
            Assert.Empty((await Payments().ListPaymentsAsync(new PaymentFilter())).AdvancesDue);   // not approved yet
            await Purchasing().SubmitOrderAsync(order);
            await Purchasing(As("boss")).ApproveOrderAsync(order);

            async Task Pay(decimal amount, DateTime date) => await Payments().RecordPaymentAsync(
                new OrderPaymentEditDto { OrderId = order, PaymentDate = date, Amount = amount, CashAccountCode = CashCode() });
            await Pay(30, Today.AddDays(-6));
            var due = Assert.Single((await Payments().ListPaymentsAsync(new PaymentFilter())).AdvancesDue);
            Assert.Equal((40m, 30m, 10m, Today.AddDays(-5)), (due.Agreed, due.Paid, due.ToPay, due.DueDate));
            Assert.Equal(10m, (await Payments().GetAsync(order))!.AdvanceToPay);

            await Pay(10, Today.AddDays(-4));
            await PostedReceiptAsync(order, 4);   // today
            await Pay(60, Today);
            var money = (await Payments().GetAsync(order))!;
            Assert.Equal(new[] { (true, 120m), (true, 110m), (false, 50m) }, money.Payments.Select(p => (p.IsAdvance, p.BalanceAfter)));
            Assert.Equal(0m, money.AdvanceToPay);

            var all = await Payments().ListPaymentsAsync(new PaymentFilter { ProductId = ProductId, SupplierId = SupplierId });
            Assert.Empty(all.AdvancesDue);
            Assert.Equal(new[] { 60m, 10m, 30m }, all.Payments.Select(p => p.Amount));   // newest first
            var second = Assert.Single((await Payments().ListPaymentsAsync(new PaymentFilter { From = Today.AddDays(-4), Advance = true })).Payments);
            Assert.Equal((10m, 110m), (second.Amount, second.BalanceAfter));   // the earlier payment still counts in the balance
            Assert.Empty((await Payments().ListPaymentsAsync(new PaymentFilter { ProductId = 9999 })).Payments);
            await Refused(() => Payments("guest", Security.PurchaseInventoryPermissions.InvoiceView).ListPaymentsAsync(new PaymentFilter()), "permission");
        }

        private class Accountant : A.Services.IAccountingUserContext
        {
            public Guid? UserId => Guid.Empty;
            public string? UserName => "accountant";
            public int? CompanyId => null;
            public string? IpAddress => null;
            public string CorrelationId => "tests";
            public bool HasPermission(string permission) => true;
        }

        private class NoEvents : A.Services.IAccountingEventPublisher
        {
            public Task PublishAsync<TEvent>(TEvent accountingEvent) where TEvent : IAccountingEvent => Task.CompletedTask;
        }
    }
}
