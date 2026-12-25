# Erp.Modules.PurchaseInventory - Progress Log

Same working rules as Accounting: update this file after every step (what was done, files/migration names, commit hash once committed), and keep the status table and known gaps current.

## Decisions (defaults agreed 2026-12-02)
- Modular monolith, same conventions as the other modules: per-module Entities/DTOs/Repositories/Services, one `AppDbContext` and `UnitOfWork` in Erp.Infrastructure, MVC Area `PurchaseInventory`, manual DI in `Program.cs`, schema `pi`.
- ~~One supplier master, in Accounting~~ (changed 2026-12-03): suppliers live in this module's **supplier directory**. A new entry is a prospect; approving its first purchase order makes it a supplier and creates its Accounting party through `Erp.Core/Contracts/Accounting/ISupplierPartyService` (soft link both ways). Accounting can still create suppliers by hand; they can be imported into the directory.
- Quotations are entered by hand (no supplier portal or email). Stock valuation: weighted average cost. Stock is posted to Accounting at GRN (perpetual). Several warehouses from day one.
- The old empty `Erp.Modules.Inventory` stub is left alone.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, product categories, units, products, price history, product-supplier links | Done (migration applied 2026-12-02) |
| 2 | RFQ, quotation, comparison, negotiation, award | Done (migration applied 2026-12-02) |
| 3 | Requisition + approval, purchase order, order tracking | Done (migration applied 2026-12-02) |
| 4 | Warehouses, goods receipt, inspection, GRN, stock movements and balances | Done (migration applied 2026-12-03) |
| 5 | Stock issue, adjustments, stock reports | Done (migration applied 2026-12-03) |
| 6 | Accounting integration: supplier invoice from receipt, 3-way match, stock entries | Done (migration applied, confirmed 2026-12-06) |
| 7 | Tests, README | Done |
| 8 | Supplier directory: prospects with contacts, supplier on first approved PO | Done (migration applied, confirmed 2026-12-06; directory data not checked; screens not tried in a browser) |
| 9 | Orders paid in full, delivered as needed: payments on orders, upfront bill or bill per delivery, matching the advance | Done (migration `AddOrderPayments` applied 2026-12-23; screens not tried in a browser) |

## Known gaps
- Order date: only a draft can change it; there is no limit on how far back it can go.
- Orders paid in advance: matching is by a button on the order (Accounting must have posted both the payment and the bill);
  the payment is not split between orders (one order per payment). No refund of an unused advance or of the prepaid balance
  of an order closed short: a debit note / refund is entered in Accounting. The upfront bill is the order total before tax with
  one VAT code, at the order prices; a price change on delivery is not handled (receipts are at the order price). No delivery
  schedule (installments are called off as needed). A payment above the order total is allowed (tax). Payments and upfront
  bills use `PI.Invoice.Manage` (no separate permission). An upfront bill reversed in Accounting can be taken back and entered
  again only under a new bill number (the key holds it).
- Orders for a project: goods of such an order received into a general store count in the project's spending (the order does) but
  not in its material reports or site store; receive into the site store. Payments above the order total
  (e.g. VAT) stay as paid ahead after full delivery.
- Direct purchases: a supplier paid at the moment of a credit purchase is paid with a payment voucher in Accounting (no payment
  on the purchase). A posted purchase is reversed here only while Accounting holds no live voucher for it (none, deleted, or
  reversed there). No price history or supplier last-price update from direct purchases.
- Cost centers: only from construction projects (the project code). Vouchers already sent keep what they had; an adjustment
  on a site store carries no cost center. Goods receipts have no project of their own (it comes from the site store).
  The "save and post" button is two steps: if posting is refused the draft stays.
- Supplier directory: no name matching against hand-made Accounting suppliers (import them first, or a second party is created); no duplicate-name warning; contacts are replaced as a whole on save (2 spare rows on the form); no supplier documents/attachments, rating or approval of new suppliers; a supplier is never turned back into a prospect.
- Service tests run on the EF in-memory database, so transactions (rollback), row-version concurrency, unique indexes and SQL translation are not tested; that needs a SQL Server fixture. Controllers, views and the seeder have no tests.
- No audit trail on catalog changes (only CreatedBy/UpdatedBy); Accounting's audit service is not shared.
- No search box on the category tree; no import/export.
- Roles: only `Admin` receives the `PI.*` permissions. Other roles must be granted `PI.Product.View` / `PI.Product.Manage` by hand.

- RFQ: lines and suppliers are fixed once sent; the form shows 3 spare rows (save and edit again for more). The award takes a whole quotation: no split of lines between suppliers. No PO is created from the award yet (slice 3). No email or print of the RFQ. Quotation attachments (PDF) are not stored.
- Award is one permission (`PI.Rfq.Award`); nothing stops the person who ran the RFQ from also awarding it if they hold both.
- Document numbers (`RFQ-2026-0001`) come from `pi.Sequence`, taken inside the saving transaction; two users saving the first document of a year at the same instant get a "try again" message.

- Purchasing: prices on orders are before tax (VAT is handled on the supplier invoice in Accounting). No approval limits by amount: any holder of `PI.Order.Approve` can approve any order. No amendment of an approved order (cancel and recreate). No over-receipt tolerance: receiving more than ordered is refused. A requisition is ordered with one supplier per click (the open quantities); split a requisition by editing the draft order and ordering the rest again.
- Receiving: Weighted average is per product **per warehouse**. No transfer between warehouses. No separate return-to-supplier document: rejected goods are only recorded on the receipt, and a posted receipt can only be reversed whole. Inspection can be done by the person who recorded the delivery (separate permission, no maker-checker). Stock movements are append-only by convention only (no database trigger).
- Issues and adjustments: an issue needs no approval (anyone with `PI.Issue.Post` can post one). Adjustments need a second person, so a single Admin cannot post opening stock. Adjustments are entered as differences, not counted totals (no stock-count sheet), and are corrected by another adjustment, not reversed. Stock cannot leave on a date before the product's latest movement in that warehouse; a backdated receipt is still allowed, and values in "as of" reports for dates around it can differ slightly from what the averages were at the time. No transfers, no export to Excel (CSV only), reports are not paged.
- Accounting: entries are sent by hand ("Send to Accounting"), as drafts, so stock value and the ledger agree only once everything is sent, approved and posted. Anything posted before slice 6 shows as not sent. The sender needs Accounting's voucher-create permission as well as `PI.Posting.Manage`. The list looks at the newest 500 documents of each kind.
- Accounting: a voucher that is reversed in Accounting cannot be sent again (it keeps its source key). For an invoice, cancel it and enter it again; for a stock entry, enter a journal by hand. Nothing stops editing a draft voucher in Accounting so that it no longer matches its source.
- Accounting: events are not used; voucher status is read live. Cancelling an invoice at the same instant someone sends it could leave a draft voucher behind.
- Invoices: one purchase order per invoice; no bill without a receipt (freight, services not received through a GRN: enter those in Accounting); one VAT code for the whole invoice; no return or debit note from this module. Within the price tolerance no second person is needed. A price difference goes to the variance account, not into stock cost. An invoice above the order price is posted in one voucher, below it in a voucher plus a journal.
- Requisition lines have no concurrency guard: two orders raised from one requisition at the same instant could both take the same open quantity (the order side of receiving is guarded; this is not).
- Self-approval: the person who prepared a requisition or order cannot approve it unless their role holds `PI.Approval.Self`, which no role gets by default (so a single Admin cannot approve their own documents; add a second user, or grant it on purpose).

## Change log (newest first)

### 2026-12-26 (order form totals, agreed advance, payments by date)
- At the user's request. Order form: "Total price" on each row and the order total, worked out while typing; "Advance to pay" and "Pay by"
  with the balance after it. `PurchaseOrder.AdvanceAmount` / `AdvanceDueDate` (`SetAdvance`, draft only) are the agreement, not money:
  payments are still recorded on the order's page after approval. The advance also shows on the order and its print.
- Order page: advance still to pay; the pay form starts at it; each payment shows its kind (an advance is paid before the day of the
  first posted receipt) and the order balance after it.
- New page `Order/Payments` (`IOrderPaymentService.ListPaymentsAsync`, needs `PI.Invoice.View`): advances still to pay by due date, and
  every payment by date, filtered by product, supplier, kind and dates. Linked from the order list and the module's start page.
- Known gaps: a payment belongs to the whole order, not to one product; only one agreed advance per order (no payment schedule).
- Migration `AddOrderAdvance` (two columns on `pi.PurchaseOrder`): applied on one computer 2026-12-26, still to apply on the other. Tests: 1 new in `AccountingIntegrationTests`.
  Not tried in a browser. Commit `0fc4bcd`.

### 2026-12-23 (for Construction: what was bought, counted when ordered)
- `IProjectMaterialReport.BoughtLinesAsync`: the projects' purchase orders (approved, sent, partly received, received; closed
  short at the received quantity) by order date at the ordered quantity, posted direct purchases, and posted receipts into the
  site stores on orders without a project (receipts of an order with a project are left out, so nothing counts twice).
  `MaterialPurchaseLine.Received` (order lines). `PurchaseLinesAsync` is unchanged; both share `ProjectMaterialReport.LinesAsync`.
- Tests: 2 new in `ProjectMaterialReportTests` (148 PI tests); all suites pass. No migration. Commit `4765437`.

### 2026-12-23 (order date can be chosen, also in the past)
- Why: an order made earlier but entered later always got today's date; the user asked to select previous dates.
- The order form (new and edit, while the order is a draft) has "Order date": today by default, any earlier date, never the future.
  Expected delivery can no longer be before the order date (it was: before today), so an old order can keep its real delivery date.
  `PurchaseOrder.Create/SetHeader` take an optional `orderDate`; `OrderEditDto.OrderDate`; `PurchasingService.SaveOrderAsync`.
- Goods receipts can be dated from the order date on (existing rule). The order number still uses the year it is entered in, and
  orders made from a requisition or RFQ start with today's date (change it by editing the draft).
- Tests: 2 new (146 PI tests); all suites pass. No migration (the column existed). Screen not tried in a browser. Commit `023c2bf`.

### 2026-12-23 (purchase orders for a construction project)
- `PurchaseOrder.ProjectId` (soft link, optional; `SetProject`), on the order form ("For project") and changeable on the order
  page until it is closed or cancelled (`PurchasingService.SetOrderProjectAsync`, `ListProjectsAsync`; `OrderController.SetProject`).
  A new project must be open. `PurchasingService` and `ReceivingService` take an optional `IProjectLookup`.
- Receiving: the form defaults to the project's site store; another project's site store is refused (a general store is allowed).
- `ProjectMaterialReport.OrdersPaidAheadAsync` (new on `IProjectMaterialReport`): the project's orders with recorded payments,
  paid and received (posted receipts, any store) as of the period's end, paid ahead at its start, payments in it. Construction
  counts the part paid ahead in project spending (see its log).
- Migration `AddOrderProject` (column and index on `pi.PurchaseOrder`), applied to the local database 2026-12-23.
- Tests: 2 new in `ProjectMaterialReportTests` (paid ahead over time and periods, cancelled payment left out, default site
  store; refusals). 144 PI tests; all suites pass. Screens not tried in a browser.
- Commit `d5e93f6` (branch `purchase-order-payments`).

### 2026-12-23 (orders paid in full, goods delivered as needed)
- Why: some orders are paid in full before delivery, and the goods come on requirement, in installments (e.g. cement paid to
  a dealer and called to a site store as needed). Receiving in installments already worked (several receipts per order,
  "Partially received"); what was missing was the payment and the billing.
- **Payments on an order** (`pi.SupplierPayment`, `SP-2026-0001`; `Entities/Invoicing.cs`): date, amount, cash or bank account,
  reference, notes; Recorded or Cancelled (only while Accounting holds no live voucher). Sent to Accounting as a draft payment
  voucher (key `SP:{id}`), unmatched, so it is the supplier's advance. Allowed on approved, sent, partly or fully received orders.
  An order with a recorded payment cannot be cancelled.
- **Two ways to bill, per order:**
  - per delivery (as before): a supplier invoice per receipt; "Match the advance to the bills" matches the posted payments to
    the posted bills in Accounting, oldest first;
  - **upfront**: "The supplier billed the whole order now" (only while nothing is received and no invoice exists): bill no.,
    date, VAT code on `PurchaseOrder` (`UpfrontBillNo`, `UpfrontBillDate`, `UpfrontVatCodeId`, `UpfrontBilledBy`). Sent as a
    purchase voucher (key `POB:{order id}:{bill no}`): Dr **goods paid for, not received** (new optional posting account
    `PostingSettings.PrepaidGoodsAccount`, e.g. "Advances and Prepayments") for the order total, Cr the supplier. That order's
    receipts (and reversals) then credit goods paid for, not received instead of received-not-invoiced, and no invoice is
    accepted per receipt. The bill can be taken back while no receipt was posted and Accounting holds no live voucher.
- New `Services/OrderPaymentService.cs` (`IOrderPaymentService`): money summary of an order (total, received, still to receive,
  billed, paid, advance left, each payment and bill with its voucher and what is unmatched / still owed in Accounting),
  record / send / cancel payment, bill upfront / send / take back, settle. Recording needs `PI.Invoice.Manage`; sending and
  matching `PI.Posting.Manage` (plus Accounting's permissions). Registered in Program.cs.
- `PostingBuilder.Receipt/ReceiptReversal` take the account to clear; `PostingBuilder.UpfrontBill`; `PostingSettings.ReceiptCreditAccount`.
  `AccountingPostingService` uses the prepaid account for receipts of orders billed upfront ("Goods received (paid in advance)").
  `SupplierInvoiceService` refuses invoices for such orders. `PurchasingService.CancelOrderAsync` refuses orders with payments or an upfront bill.
- Screens: order page gets a **Payments and bills** section (summary, payments, bills, "Pay the supplier" with the unpaid amount
  filled in, "The supplier billed the whole order now", "Match the advance to the bills"); recording sends at once for users
  who may send. "Enter supplier invoice" is hidden for orders billed upfront. Posting accounts screen: the new optional account.
- Accounting gateway additions: see `Erp.Modules.Accounting-Progress.md`.
- Migration `AddOrderPayments` (columns on `pi.PurchaseOrder` and `pi.PostingSettings`, table `pi.SupplierPayment`), applied
  to the local database 2026-12-23.
- Tests: 3 new in `AccountingIntegrationTests` on the real Accounting services (paid in full and billed per delivery with
  matching; billed upfront, deliveries clear the prepaid account to zero; cancelling and refusals). 142 PI tests; all suites
  pass. Screens not tried in a browser.
- Commit `de61526` (branch `purchase-order-payments`).

### 2026-12-20 (fix: "The value '' is invalid" on line forms)
- New shared `Erp.Web/Models/LineFormModelState.cs`: `ModelState.IgnoreEmptyLineBoxes()` clears binding errors for
  empty `Lines[...]` boxes, so an empty number box means 0 and the service's own checks report what is missing
  (quantities must be greater than zero, PO prices greater than zero). Non-numeric text still fails.
- Used by the Adjustment and Issue controllers (saving was blocked by any empty row) and the Requisition, RFQ and
  Purchase Order controllers (not blocked, but the extra errors showed beside a real one). `DirectPurchaseController`
  now uses it instead of its own `IgnoreBlankLineErrors`; non-numeric text on an unused row now fails too. No
  migration.
- Commit `70cbc34` (branch `construction-module`).

### 2026-12-20 (direct purchase form: add/remove product rows)
- `Views/DirectPurchase/Form.cshtml`: "What was bought" starts with one row instead of 4 fixed blank rows; each row ends
  with + (add a row below) and − (remove it; on the last row it clears it). Row names are renumbered after each change.
- `DirectPurchaseController`: `FillForm` adds a blank row only when there are no lines (`BlankRows` removed). New
  `IgnoreBlankLineErrors` fixes "The value '' is invalid": rows left on "none" are ignored, an empty Rate means 0, an
  empty Quantity is reported by the service; non-numeric text still fails. No migration.
- Commit `29b455b` (branch `construction-module`).

### 2026-12-19 (for Construction slice 7: reports)
- New read-only `Services/ProjectMaterialReport.cs` implementing `IProjectMaterialReport` (Erp.Core): purchase lines of
  construction projects (posted direct purchases tagged with them or into their stores, posted goods receipts into their
  stores), their posted issue lines, and a store's opening / received / issued / other / closing from the movement ledger.
  Registered in Program.cs. Tests: `ProjectMaterialReportTests` (2). No migration.
- Commit `7027f7d` (branch `construction-module`).

### 2026-12-19 (for Construction slice 3: project issues and cost centers)
- `StockIssue` gets `ProjectId` (soft link) and `WorkArea` (100); `Create`/`SetHeader` take them as optional arguments.
  `StockDocumentService` takes an optional `IProjectLookup`: save resolves the project and store together (new shared helper
  `Services/ProjectStores.cs`, also used by direct purchases), defaults "issued to" to `Project <code>`, lists by project
  (`ListIssuesAsync(status, term, projectId)`), shows project and work area, and offers `ListProjectsAsync` for the form.
- Posting: `PostingBuilder` keeps lines apart per cost center and puts the project code on consumption and non-stock lines
  only; `AccountingPostingService` takes an optional `IProjectLookup` and finds the code by the document's project, else by its
  site store (issues, direct purchases, goods receipts). `PurchaseVoucherLine` (Erp.Core) gets an optional `CostCenter`, passed
  through by Accounting's `PurchaseAccountingGateway`.
- Issue screens: project dropdown (choosing it selects its store), work area, "issued to" optional on a project; list column
  and filter. Migration `AddProjectToStockIssues` (with a data step filling the project of earlier site-store issues),
  applied to the local database 2026-12-19.
- Tests: `ProjectIssueTests` (4) and a cost center test in `AccountingIntegrationTests`; shared `FakeProjects`. 137 PI tests
  pass; all suites pass.
- Commit `cbf8448` (branch `construction-module`).

### 2026-12-19 (for Construction slice 2: direct purchases)
- New document **direct purchase** (`Entities/DirectPurchase.cs`, `Data/DirectPurchaseConfiguration.cs`, tables
  `pi.DirectPurchase` / `pi.DirectPurchaseLine`, numbers `DP-yyyy-nnnn`): goods bought and received in one step, no requisition,
  RFQ or order. Supplier from the directory (credit or cash) or a free-text seller (cash only); cash purchases name the cash or
  bank account paid from. Lines: product, quantity (stock unit), rate, truck count, vehicle no., challan no.; a product may
  repeat. Optional project (Construction, through `IProjectLookup`); the store defaults to the project's site store and a site
  store's purchases always carry its project.
- `Services/DirectPurchaseService.cs` (`IDirectPurchaseService`): list (status, text, project, dates), details (with the
  Accounting voucher), form options, save, post (one stock movement per line, type `DirectPurchase`, shortfall correction like
  a receipt), cancel, reverse (type `DirectPurchaseReversal`; refused while goods have been issued or while Accounting holds a
  live voucher). New movement types 10 and 11 in `Enums/PiEnums.cs`; the stock card names and links them; Sales' fallback cost
  also uses the latest direct purchase.
- Accounting (`AccountingPostingService`, `PostingBuilder`): key `DP:{id}`. Cash: journal Dr Inventory (stocked) and the
  non-stock account, Cr the cash/bank account. Credit: purchase voucher to the supplier's party (promoted from prospect when
  sent; due date from the supplier's payment terms; reference = bill no.). A purchase reversed before it was sent is not
  listed; after a reversal, any difference between the stock value received and removed is sent as `DP-DIFF:{id}`
  (Inventory against the price-variance account). New gateway method `IPurchaseAccountingGateway.ListCashAccountsAsync`.
- Permissions `PI.DirectPurchase.View`, `.Manage`, `.Post` (Admin; Storekeeper gets view/manage and InventoryManager post when
  those roles are first created).
- Web: `DirectPurchaseController`, views Index (filters, total), Form (project to store, seller or shop, cash account, live
  amounts, save or save-and-post), Details (voucher link, cancel, reverse); sidebar "Direct purchases" under Buying.
- Migration `AddDirectPurchase`, applied to the local database 2026-12-19.
- Tests: `DirectPurchaseTests` (8: stock per line and rate, edit/cancel, seller and payment rules, line checks, permissions,
  reversal blocked by issued goods, project/site store rules, list filters) and 3 in `AccountingIntegrationTests` (cash
  journal, credit purchase voucher with supplier promotion, reversed-before-sent). 132 PI tests pass; all suites pass.
- Commit `d8a59a5` (branch `construction-module`).

### 2026-12-19 (for Construction slice 1: site stores)
- New `Services/SiteStoreService.cs`, implementing `Erp.Core/Contracts/Inventory/ISiteStoreService`: the Construction module creates each project's warehouse (`SITE-<project code>`, sales may not go below zero) or reuses an existing one with that code, and keeps its name and address in step with the project. It runs inside the caller's transaction and does not check `PI.Warehouse.Manage` (Construction checks `CON.Project.Manage`). No migration in this module. See `Erp.Modules.Construction-Progress.md`.
- The Construction seeder adds units (BAG, CFT, SFT, RFT, TRUCK, TON, COIL), a "Construction materials" category tree and 20 materials to this module's catalog, once.
- Commit `168a745` (branch `construction-module`).

### 2026-12-07 (UI refresh: Purchase & Inventory pages, branch `ui-refresh`)
- The look changed, nothing else: no behaviour, routes or form field names changed, and there is no migration.
- List and report pages:
  - a page header with an icon, a help line and the actions on the right;
  - a search and filter bar;
  - bold document numbers and `dd MMM yyyy` dates;
  - active/inactive and status values shown as badges;
  - empty states with an icon;
  - Edit as an icon button instead of a yellow one.
- The supplier directory's New and Import buttons moved into the header. Send to Accounting matches the Sales page: badges and a "Send all (n)" count.
- Details pages:
  - a larger title row with the status;
  - the facts in a soft panel;
  - section titles with icons;
  - related orders and receipts as a list;
  - icons on Approve, Post, Print, Receive goods and similar buttons.
- Forms: a page header, section titles, and an action bar with Save/Cancel.
- `Shared/_Alerts` shows icons, as in Sales.
- Commit `e31018f`.

### 2026-12-07 (for Sales slice 7: stock card links)
- Stock card (`Views/Stock/Card.cshtml`): a sale movement links to its Sales document by number: `POS-` to the POS sale, `SR-` to the sales return, others to the delivery. Before, POS sales and returns (slice 6) linked to the delivery with the same id. No other Purchase & Inventory change; POS sales use `IStockService.IssueForSaleAsync` as deliveries do. Commit `94f31da` (branch `sales-pos-spec`).

### 2026-12-07 (for the Sales module: selling fields, catalog query, stock contract, negative stock)
Catch-up entry: these Purchase & Inventory changes were made with Sales slices 3 and 5a (branch `sales-pos-spec`) and are described in full in `Erp.Modules.Sales-Progress.md`.
- Slice 3 (commit `c47bfd8`): `Product.IsService`, `PriceIncludesVat`, `SalesVatCodeId` (form, details, list; VAT code checked through Accounting's sales gateway; price history row when the VAT-inclusive flag changes; migration `AddSalesPricing` marks existing non-stocked products as services). `ProductCatalogQuery` implements `Erp.Core/Contracts/Inventory/IProductCatalogQuery`.
- Slice 5a (commit `9d65e2a`): `SalesStockService` implements `IStockService` (sales issues and returns, idempotent by `StockMovement.SourceKey`, on the server's date, inside the caller's transaction). Sales may take a balance below zero where `Warehouse.AllowNegativeSales` (default on); PI's own issues and adjustments still cannot. `StockBalance.IssueForSale`, `ShortfallCorrection`/`ApplyCorrection`: goods arriving into negative stock (receipts, adjustments in, issue reversals, sales returns) write a `NegativeStockCorrection` movement that Sales posts to cost of goods sold. New movement types `SaleIssue`, `SaleReturn`, `NegativeStockCorrection` (stock card shows them). Migration `AddSalesDeliveries`. Tests: `Services/SalesStockTests.cs` (11).

### 2026-12-06 (migrations confirmed applied)
- `dotnet ef migrations list` against the local database shows no pending migrations: `AddSupplierInvoiceAndPosting` and `AddSupplierDirectory` are applied (by the user, outside a Claude session; `database update` was not run). The directory rows copied from Accounting supplier parties have not been checked; open the supplier directory to confirm. Signed-in browser walkthrough still not done.

### 2026-12-03 (fix: saving a quotation gave "page not found")
- `RfqController.Quotation` (POST) bound its `id` (the RFQ) from the form's hidden quotation `Id` (0 for a new quotation), because form values win over route values. Saving then failed with "RFQ not found" and the error path answered 404, so no quotation could be recorded. Fixed with `[FromRoute] int id`; the error path now goes back to the RFQ with the message instead of a 404. Bug dated from slice 2. Web project builds; not tried in a browser. Commit `544d5dc` (branch `purchase-inventory-stock`).

### 2026-12-03 (slice 8: supplier directory; prospect becomes supplier on the first approved order)
- Requirement: suppliers are entered with their contacts as a directory first; one becomes a real supplier, and an Accounting supplier, only when we buy from it. Agreed trigger: **the purchase order is approved**. Accounting keeps its own hand-made suppliers too.
- `Supplier` and `SupplierContact` (`Entities/Suppliers.cs`, `Data/SupplierConfiguration.cs`, tables `pi.Supplier`, `pi.SupplierContact`). Code given automatically (`SUP-00001`, `DocumentNumbers.NextMasterAsync`) when left blank. RFQ invitations, quotations, orders, invoices and product links now have a foreign key to the directory.
- `SupplierLookup` replaces `ISupplierQuery` inside every service; dropdowns mark prospects "(prospect)". `SupplierPromotion` creates and links the Accounting party; `PurchasingService.ApproveOrderAsync` calls it in the approval transaction (refused approval if Accounting refuses; an inactive directory supplier cannot be approved). `SupplierInvoiceService.SendAsync` sends the party id, promoting first if needed.
- `SupplierDirectoryService`: list (prospects/suppliers/inactive), details (contacts, products, recent orders), save (contact changes copied to Accounting for suppliers), activate, import of Accounting suppliers not in the directory.
- Permissions `PI.Supplier.View`, `PI.Supplier.Manage` (Admin via seeder). `SupplierController` and views (Index, Form, Details); dashboard link "Supplier directory" replaces "Suppliers (Accounting)"; RFQ and product screens point to the directory.
- Migration `AddSupplierDirectory`: copies every Accounting supplier party into the directory **with the same id**, already linked both ways (contact person as primary contact; duplicate codes get `-<id>`), adds an inactive placeholder for any id documents use that is not a supplier party, then adds the foreign keys. **Not yet applied; the data step has not been run against SQL Server.**
- Tests: test base seeds directory suppliers 7 and 8 (`FakeSuppliers` removed); new tests for directory save/codes/contacts, inactive supplier, promotion on approval (code clash, terms, control account, no second party), refusal with two payable accounts, invoice to the party after a promotion at send time, import and contact flow-back. 106 PI tests and 238 Accounting tests pass. Web project builds (Release); screens not tried in a browser. Commit `a16502a` (branch `purchase-inventory-stock`).

### 2026-12-03 (slice 7: tests, README; self-approval fix)
- Service tests in `Erp.Modules.PurchaseInventory.Tests/Services` (catalog, RFQ to order, requisitions, receiving, issues, adjustments, reports, invoices and posting against the real Accounting services). The test project now references Erp.Infrastructure and `Microsoft.EntityFrameworkCore.InMemory`.
- `Erp.Modules.PurchaseInventory/README.md`.
- **Fix:** the seeder granted Admin every permission including `PI.Approval.Self`, so an Admin could approve their own documents, contrary to what this log said. It now grants `AdminDefaults`. **A database already seeded keeps the claim**; remove it once if maker-checker should apply to Admin: `DELETE FROM [identity].[RoleClaims] WHERE ClaimType = 'permission' AND ClaimValue = 'PI.Approval.Self';` then sign in again.
- Build clean; 100 PI tests (26 new) and 238 Accounting tests pass. Commit `ead97a4` (branch `purchase-inventory-stock`).

### 2026-12-03 (slice 6: supplier invoices and Accounting)
- `SupplierInvoice` (SI-; Draft, Approved, Cancelled) billing posted receipt lines of one order, never more than accepted and not yet billed. Three-way match screen (ordered, received, billed). A price beyond the tolerance needs `PI.Invoice.ApproveMismatch`, another person and a reason. Only the preparer edits a draft. A billed receipt cannot be reversed.
- `PostingSettings` (six accounts, price tolerance), chosen on screen; `PostingBuilder` (pure) decides the debits and credits; `AccountingPostingService` lists receipts, issues, adjustments and reversals and sends them as draft journals (idempotent by source key).
- Invoice goes to Accounting as a draft Purchase voucher (VAT and withholding computed by Accounting), plus a difference journal when billed below the received value.
- New contract `Erp.Core/Contracts/Accounting/PurchaseAccountingContracts.cs` (`IPurchaseAccountingGateway`), implemented by `Erp.Modules.Accounting/Services/PurchaseAccountingGateway.cs`.
- Design choice: no event handlers. Events are not durable and deleting a draft raises none, so the status is read from Accounting each time.
- Permissions `PI.Invoice.View/Manage/ApproveMismatch`, `PI.Posting.Manage` (Admin via seeder). Controllers `Invoice`, `Posting` and views, dashboard links, "Enter supplier invoice" on the order.
- Migration `AddSupplierInvoiceAndPosting` (3 tables in `pi`), **not yet applied**.
- Build clean; 74 PI tests (11 new) and 238 Accounting tests pass. A throwaway in-memory run through the real Accounting services passed (stock entries balance and the inventory account equals stock value; received-not-invoiced clears; sending twice makes no duplicate). New read queries translate to SQL Server SQL. Not run against SQL Server; web UI not exercised in a browser. Commit `20f218a` (branch `purchase-inventory-stock`).
- Setup before use: apply the migration; in Accounting create a liability account for goods received not invoiced (the Bangladesh template has none), a price-difference account if wanted, the supplier parties, fiscal year and tax codes with ledger accounts; then choose the posting accounts.

### 2026-12-03 (checks after the migrations were applied)
- Migrations applied to the local database (reported by the user); the "not yet applied" notes below are out of date.
- The app started against it with no errors; the new pages answer and redirect anonymous visitors to the login page. The new read queries translate to SQL Server SQL (checked with a throwaway harness that intercepts the connection; later queries on the detail screens and stock card were not reached).
- **Signed-in browser walkthrough still not done** (no browser available to Claude in that session).

### 2026-12-03 (slice 5: stock issue, adjustments, stock reports)
- `StockIssue` (ISS-; Draft, Posted, Cancelled, Reversed), valued at the average cost when posted; reversal puts back exactly that value. `StockAdjustment` (ADJ-; Draft, Submitted, Posted, Cancelled), maker-checker: approving posts it. Only the preparer can edit a draft adjustment. Negative stock is refused.
- `StockBalance.Issue` / `PutBack`; new movement types; shared `StockLedger` steps now also used by `ReceivingService`.
- `StockReportService`: movement summary (opening, in, out, closing), valuation as of a date, reorder list (on hand and on order against the reorder level); CSV export with formula defusing.
- Permissions `PI.Issue.View/Manage/Post`, `PI.Adjustment.View/Manage/Approve` (Admin via seeder). Reports use `PI.Stock.View`.
- UI: issue and adjustment list/form/details, three report screens, dashboard links, stock card links to the right document.
- Migration `AddStockIssueAndAdjustment` (4 tables in `pi`, one index), **not yet applied**.
- Build clean; 63 tests pass (9 new). The in-memory flow check was extended (31 checks pass). Not run against SQL Server; web UI not exercised in a browser. Commit `1e4337c` (branch `purchase-inventory-stock`).

### 2026-12-03 (slice 4: warehouses, goods receiving, stock)
- `Warehouse`, `GoodsReceipt` (GRN-numbered; Draft, Inspected, Posted, Cancelled, Reversed) with accepted/rejected quantities, `StockBalance` (weighted average, row version) and `StockMovement` (ledger).
- `ReceivingService`: posting updates the order (accepted quantities only), the balances and the movements in one transaction; reversal undoes exactly what was posted. Services (non-stocked) count on the order but make no stock. `InventoryService`: warehouses, stock on hand, stock card.
- Guards: no order cancel / close short while a receipt is open; unit and "stocked" flag frozen once a product has stock history; a warehouse holding stock cannot be deactivated. `RegisterReceipt`/`ReverseReceipt` now always change the order row, so its row version catches two receipts at once.
- Permissions `PI.Warehouse.Manage`, `PI.Receipt.View/Manage/Inspect/Post`, `PI.Stock.View` (Admin via seeder; the seeder also adds a `MAIN` warehouse).
- UI: receipt list/form/details with inspection/GRN print, "Receive goods" and receipt list on the order, warehouses, stock on hand, stock card, dashboard links.
- Migration `AddReceivingAndStock` (5 tables in `pi`), **not yet applied**; apply it before starting the app, because the seeder reads the new warehouse table.
- Build clean; 54 tests pass (10 new). The receive, inspect, post and reverse flow was also run once through the services on an EF in-memory database (throwaway, not in the repository): 16 checks passed. Not run against SQL Server; web UI not exercised in a browser. Commit `3088f44` (branch `purchase-inventory-stock`).
- Slices 1 to 3 below say "Not committed"; they were committed in `0c05fe9`.

### 2026-12-02 (slice 3: requisitions, purchase orders, tracking)
- `PurchaseRequisition` (Draft, Submitted, Approved, Ordered, Cancelled) with lines that track how much is on orders; `PurchaseOrder` (Draft, Submitted, Approved, Sent, PartiallyReceived, Received, Closed, Cancelled) with `RegisterReceipt`/`ReverseReceipt` ready for goods receiving, overdue rule, close-short, cancel. Maker-checker on both (`Rules.CheckApprover`); "send back" returns the document to draft with the reason.
- `PurchasingService`: create orders from an approved requisition (price from the supplier link, else the product price; reserves the quantities on the requisition), from an awarded RFQ (winning quotation, once only), or by hand. Editing draft order lines keeps the requisition's ordered quantities in step; cancelling an order gives them back.
- `DocumentNumbers` helper for gap-free numbers (PR-, PO-, RFQ-); `ProcurementService` now uses it.
- **Fix (slice 2):** saving a new RFQ returned the id before the insert, so it redirected to id 0 ("not found"). All three create paths now save first. (Found while writing slice 3.)
- Permissions: `PI.Requisition.View/Manage/Approve`, `PI.Order.View/Manage/Approve`, `PI.Approval.Self`.
- UI: requisition list/form/details, order list with "Open" and "Overdue" filters and received-% bar, order form/details/print view, "Create purchase order" on an awarded RFQ and on an approved requisition, dashboard links.
- Migration `AddPurchasing` (4 tables in `pi`), applied to the local database on 2026-12-02. 44 tests pass in `Erp.Modules.PurchaseInventory.Tests` (21 new). Web UI not exercised in a browser. Not committed.

### 2026-12-02 (slice 2: RFQ, quotations, comparison, negotiation, award)
- Aggregate `Rfq` (Draft, Sent, Closed, Awarded, Cancelled) with `RfqLine`, `RfqSupplier`, `SupplierQuotation`, `QuotationLine`, `NegotiationNote`, and `PiSequence` for gap-free numbers. All rules live on the aggregate: draft-only edits, one quotation per invited supplier, prices and quantities positive, quotation lines must belong to the RFQ, price changes written to the negotiation log, award needs a reason, a quotation covering every line and not expired, the others are rejected.
- `ComparisonBuilder` (pure): per-line lowest price and lowest total (only among complete, unexpired, non-rejected quotations); `ProcurementService` ties it to products and Accounting supplier names via `ISupplierQuery`. Awarding also updates (or creates) the supplier link on each product with the winning price, date and lead time, in the same transaction.
- Permissions `PI.Rfq.View`, `PI.Rfq.Manage`, `PI.Rfq.Award` (Admin gets them on next start via the seeder).
- UI: RFQ list, form, details, record/edit quotation with negotiation log, comparison grid with award. Dashboard link added.
- Migration `AddProcurementRfq` (7 tables in `pi`), applied to the local database on 2026-12-02. New project `Erp.Modules.PurchaseInventory.Tests`: 23 tests pass (rules, comparison); Accounting 238 still pass. Web UI not exercised in a browser. Not committed.

### 2026-12-02 (slice 1: skeleton and product catalog)
- New project `Erp.Modules.PurchaseInventory` (added to the solution, Infrastructure and Web references). Entities: `UnitOfMeasure`, `ProductCategory` (tree, max 5 levels, no cycles), `Product`, `ProductPrice` (append-only history, written on create and on every price change), `SupplierProduct` (supplier link with SKU, last price, lead time, minimum quantity, one preferred supplier per product).
- `ProductCatalogService` (units, categories, products, price history, supplier links); every write checks `PI.Product.Manage`. `ISupplierQuery` is optional: without Accounting the catalog works and only supplier links are unavailable.
- Contract `Erp.Core/Contracts/Accounting/SupplierContracts.cs` (`ISupplierQuery`, `SupplierLookupDto`) implemented by `Erp.Modules.Accounting/Services/SupplierQuery.cs`.
- Wiring: `IPurchaseInventoryUnitOfWork` implemented by the shared `UnitOfWork` (generic repositories), `ApplyPurchaseInventoryModule` in `AppDbContext`, `AddPurchaseInventoryModule` (one policy per permission), `PurchaseInventorySeeder` (grants Admin, seeds 8 units and a General category on an empty catalog), `WebPurchaseInventoryUserContext`.
- UI (Area `PurchaseInventory`): Dashboard, Categories (tree, add sub-category, activate/deactivate), Units, Products (search, category filter, details with suppliers and price history), nav link "Purchase & Inventory".
- Migration `AddPurchaseInventoryCatalog` (5 tables in schema `pi`), applied to the local database on 2026-12-02. Build clean. Web UI not yet exercised in a browser. Not committed.
