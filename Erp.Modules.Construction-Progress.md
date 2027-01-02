# Erp.Modules.Construction - Progress Log

Construction site accounting: projects (building sites), materials bought and used per site, site expenses, contractors and the
monthly salary sheet. There is no separate spec file; the agreed plan is summarised below. Update this file after every step
(what was done, files/migration names, commit hash once committed), and keep the status table and known gaps current.

## Decisions (agreed 2026-12-19)
- **Several projects at once.** Every purchase, issue, expense, contractor bill and salary sheet carries a project. The project
  code is the **cost center** on voucher lines (`VoucherLine.CostCenter`), so Accounting's reports can already be read per project.
- **Materials go into a site store, then are issued.** Each project gets its own warehouse in Purchase & Inventory
  (`SITE-<project code>`), so bought, used and left over are all known. Stock stays in Purchase & Inventory's one ledger
  (weighted average cost); this module never moves stock itself.
- **Labour:** payment entries only (no attendance or muster roll).
- **Salary:** a simple monthly salary sheet for guards, engineers and staff (HRM employees).
- Modular monolith conventions: module `Erp.Modules.Construction`, schema `con`, MVC Area `Construction`, manual DI in
  `Program.cs`, other modules reached only through `Erp.Core/Contracts` with soft ids.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, project master with site store, seed (units, materials, project cost accounts) | Done (migration `AddConstructionProjects` applied 2026-12-19; seeder run on start-up 2026-12-19; screens not tried in a browser) |
| 2 | Direct purchase (with or without a supplier, truck count/CFT), in Purchase & Inventory | Done (migration `AddDirectPurchase` applied 2026-12-19; screens not tried in a browser) |
| 3 | Material issue to a project (project and work area on stock issues), project cost center on vouchers | Done (migration `AddProjectToStockIssues` applied 2026-12-19; screens not tried in a browser) |
| 4 | Site expenses: labour payment, tips, snacks, water, misc; posting settings (as expense heads) | Done (migration `AddSiteExpenses` applied 2026-12-19; screens not tried in a browser) |
| 5 | Contractors: work orders, running bills, payments (bill and pay together added 2026-12-21) | Done (migration `AddContractors` applied 2026-12-19; screens not tried in a browser) |
| 6 | Monthly salary sheet, staff advances | Done (migration `AddSalarySheets` applied 2026-12-19; screens not tried in a browser) |
| 7 | Reports and project dashboard (purchase summary with rates, consumption, balance, supplier dues, cost vs budget; project spending added 2026-12-21; staff advances and every staff payment in it 2026-12-22) | Done (no migration; screens not tried in a browser) |
| 8 | Tests and documentation | Done: 49 Construction tests incl. an end-to-end test on real Accounting; standard roles; user guide `Erp.Modules.Construction-UserGuide.md` |
| 9 | Material register: what each site received, written by the site incharge | Done (migration `AddMaterialRegister` applied on one computer 2026-12-26) |

## Known gaps
- Material register: a record only. The office enters the goods receipt or direct purchase by hand from it and types the reference;
  nothing is created from a register, and quantities are not compared with orders or receipts. A user with the role sees and enters
  for every project. No photo of the challan. Material names not matching a product are kept as typed, so two spellings total apart.
- HRM (most pages), CRM and Projects (TPM) check no permission: any signed-in user can open them, except a register-only user
  (`SectionOnlyFilter`, called `RegisterOnlyFilter` until 2026-12-28). Since 2026-12-26 every page except login needs a signed-in user (`Program.cs`).
- Project spending counts an order's price before VAT, and an order not linked to the project ("For project" on the order) counts
  only for what is received into the site store. Its total therefore differs from the material purchases report (received goods).
- Reports (slice 7): supplier dues are not per project (suppliers are Accounting parties; the reports link to Accounting's
  supplier aging). Goods receipts count for a project only when received into its site store. Cost is by document date;
  salaries by the month they are for. A product bought in two units would show mixed quantities (one stock unit per product
  is assumed). The material purchase report reads lines in memory: fine for a site's volume, not tuned for very large data.
  Project spending covers Construction and P&I documents only, not bills entered directly in Accounting with the project's
  cost center. In project spending, staff are cash-basis (advances when given, salaries net) while contractors are counted by
  bill; an advance given on one project and cut on another project's sheet stays spent on the first.
  No export to Excel or PDF (the pages print).
- Direct purchases (slice 2): paying a supplier at the moment of a credit purchase is not on the purchase itself; record the
  payment as a payment voucher in Accounting. No product price
  history or supplier last-price is updated from direct purchases; the rates are read from the purchase lines (slice 7 reports).
- Site expenses and contractor bills and payments: posting needs the Accounting permission `Accounting.Voucher.Create` as
  well (the journal is created as the user who posts). Only paid-at-once expenses: there is no "payable to the labour sardar" or advance to labour yet. An expense's
  journal is not changed if its heads' accounts change after it was sent. No attachment (photo of the memo) on an expense.
- Salary: the whole net is paid on the payment date from one account (no part payment, no bank-wise split, no unpaid salary
  carried as a liability). No attendance, overtime or per-day calculation: the salary and cuts are typed. People not in HRM
  are matched by name (case-insensitive) for their advances, so a renamed person loses the link. A new sheet cuts the whole
  advance owed by default (up to the salary); someone added for an advance must be given a salary or removed before saving. `EmployeeLookup` (HRM) has no
  test project of its own, and the Construction tests use fake employees (its SQL broke the salary pages until 2026-12-22). The seeder fills the salary accounts in settings again on start-up if both are cleared.
- Contractors are not Accounting parties: "Contractor Payable" is one ordinary liability account (a second payable control
  account would stop Purchase from creating suppliers), so Accounting shows the total owed to all contractors and the balance
  per contractor and per work order is only in Construction (statement and work order pages). No retention / security money
  deduction or tax (AIT) deduction on contractor bills; no measurement book (quantity × rate) on a bill, only the amount.
  Payments are against one work order each (an advance to a contractor in general is entered on one of their work orders).
  A payment entered alone is an advance and is not project cost until a bill is posted; "Bill and pay together" makes both
  at once. Bill and pay together posts at once (no draft) and is not offered on a completed work order.
- The project form does not send its row version, so two people editing the same project at once: the last save wins.
- A project cannot be deleted (only deactivated or completed). Its site store is not deactivated with it.
- Standard roles "Site Engineer" and "Project Manager" are seeded only when missing (or empty); an existing role of the same
  name keeps its permissions. Roles are not limited to particular projects: a user with the role sees and enters for every project.
- Browser check so far (2026-12-23): every list, details, create/edit form and report page opens (HTTP 200, no server or
  console error); saving and posting a site expense (draft then post), contractor bill and pay together, and a salary sheet
  (save and post, with an advance cut) work from the browser. Not yet tried in a browser: editing, cancelling and reversing,
  a separate bill or payment, staff advance entry, project create/edit save, settings save, material issue and purchases
  from the project page, and approving the resulting vouchers in Accounting. Seeded rows are visible on the screens but have
  not been checked in the database.
- Seeded materials keep one stock unit each (cement in bags, sand and stone in CFT, rod in ton). There is no unit conversion
  (e.g. trucks to CFT, kg to ton); slice 2 records the truck count beside the CFT instead.
- Tests run on the EF in-memory database: no transactions, unique indexes or row versions, and searches are case-sensitive there.

## Change log (newest first)

### 2027-01-02: construction reports and expenses for a viewer
- New permission `CON.Report.View` opens the reports without the projects (`CON.Project.View` still opens them too), and a new standard role **Construction Viewer** holds it with `CON.Expense.View`.
- "Staff: every payment" names each person and their pay, so it needs `CON.Project.View` or `CON.Salary.View`. Expense heads need expense entry, setup or `CON.Project.View`.
- Links in the reports and on a site expense are plain text for someone who cannot open the page behind them.
- No migration. Not committed yet.

### 2026-12-26 (material register)
- At the user's request, **Construction > Material register**: what a site received, one register per delivery (date, project, supplier,
  challan, vehicle, notes, any number of materials with quantity, unit and remarks), as many a day as needed. Materials are chosen
  from the product list (name and unit only, no prices) or typed. Number `MR-<year>-0001`.
- Two lists with the same filter (dates with quick ranges, project, status, search): registers by date, and **Materials received**
  (every material date by date, total per material and how much is not entered yet; prints).
- It moves no stock and sends nothing to Accounting. The office enters the goods in Purchase & Inventory, then **marks the register as
  entered** (optional reference); it is then locked until the mark is taken off. Before that the site can edit or cancel it.
- Permissions `CON.MaterialRegister.View` / `.Manage` / `.MarkEntered`. New standard role **Site Incharge** (View, Manage), created on
  start-up. Someone whose only permissions are the register's (and who is not Admin, HR or Manager) is kept to the register and their
  own account pages by `RegisterOnlyFilter`, and the menu shows nothing else. Site Engineer and Project Manager get the permissions
  only where the role is newly created. The Construction menu now hides links the user has no permission for.
- Files: `MaterialRegister` entity, DTOs, service, `MaterialRegisterController`, five views; `RegisterOnlyFilter`; `_Sidebar.cshtml`.
- Migration `AddMaterialRegister` (tables `con.MaterialRegister`, `con.MaterialRegisterLine`): applied on one computer 2026-12-26, still to apply on the other.
  Tests: 6 new in `MaterialRegisterServiceTests`. Commit `379ebaf`.

### 2026-12-24 (site expense: copy to new expense)
- At the user's request, to correct a posted expense without typing it all again: **Copy to new expense** on posted, reversed and
  cancelled expenses (needs `ExpenseManage`) opens the new expense form with the same date, project, account, notes and lines.
  Nothing is saved until the user saves. If the copied expense is still posted, the form warns that both would count.
- `ISiteExpenseService.GetCopyAsync`, `SiteExpenseController.Copy`; user guide updated. The old expense is not changed.
- Tests: 1 new in `SiteExpenseServiceTests`. No migration. Not tried in a browser. Commit `bb284e9`.

### 2026-12-24 (contractor bills: details on a page of their own)
- At the user's request, a new page `Report/SpendingContractors`: agreed, billed, paid and owed now per contractor and work order, then
  every bill and every payment with links to the documents. Opened by "details" beside Contractor bills in Project spending, and by the
  Contractors amount in the Project cost table, for the same project and dates. The total per contractor stays on Project spending.
- `ProjectSpendingReport.ContractorWork` / `ContractorEntries`, filled by `SpendingAsync`; user guide updated.
- Tests: 1 new in `ProjectReportServiceTests`. No migration. Not tried in a browser. Commit `5dc305b`.

### 2026-12-24 (project spending: one line for staff)
- At the user's request the staff section of Project spending is now one line, "Staff: Paid", with the total paid (net salaries plus
  advances, `StaffPaid`, so "Total spent" is unchanged). The salary-by-month and advances rows are gone from the report; "details"
  opens `Report/SpendingStaff` (total per person and every payment) for the same project and dates.
- View only (`Views/Report/Spending.cshtml`): no service change, no migration. Not tried in a browser. Commit `5dc305b`.

### 2026-12-23 (project spending: purchases and staff on pages of their own)
- At the user's request, "every purchase" no longer opens inside Project spending, and "Staff: total per person" and "Staff: every
  payment" are no longer at the bottom of it. New pages `Report/SpendingPurchases` (by product, each purchase with received so
  far, rate and amount; stocked and not stocked) and `Report/SpendingStaff` (both staff tables), opened from the report with the
  same project and dates, with a link back. They use the same `SpendingAsync` figures, so their totals match the report.
- `ReportController.SpendingView`; `_Nav` keeps "Project spending" active on them. User guide updated.
- No service change, no migration. Screens not tried in a browser. Commit `6e181c4`.

### 2026-12-23 (project spending: materials bought = what was ordered)
- Why: the user wants "Materials bought" to show each product's total quantity and amount ordered on purchase orders, not what
  has been received, with the breakdown under "every purchase", and no "Paid to suppliers, goods still to come" section.
- `ProjectCostDto.MaterialsOrdered` / `NotStockedOrdered` (from the new `IProjectMaterialReport.BoughtLinesAsync`, see the P&I log)
  replace the received amounts and `MaterialsPaidAhead` (removed) in `TotalSpent`. An order for the project counts in full on its
  order date once approved, paid or not. `MaterialsBought` is still what was received; project cost, cost by month, material
  purchases and the consumption report are unchanged.
- `ProjectSpendingReport.Purchases` replaces `PaidOrders`. Spending view: "every purchase" opens each product's purchases in place
  (date, order link, supplier, received so far, quantity x rate, amount); the paid-ahead section, the table of paid orders and the
  "Goods paid for, still to come" line are gone from this report. Project details: "Stocked materials bought (ordered)"; it
  keeps "Goods paid for, still to come".
- Supersedes the paid-ahead part of the "project spending counts purchase orders paid ahead" entry below.
- Tests: the paid-ahead spending test rewritten for the new rule (52 Construction tests); all suites pass. User guide updated.
  No migration. Screen not tried in a browser. Commit `4765437`.

### 2026-12-23 (browser walkthrough: forms submitted on P001)
- With the user's go-ahead, submitted three forms in Chrome on P001, each marked "BROWSER TEST" in its notes and paid from
  1101 Cash in Hand: site expense `EXP-2026-0014` (Drinking water, 10 jar, 500; saved as draft, then posted from details),
  contractor bill and pay together on WO-2026-0001 (5,000; payment `CP-2026-0003` with its bill), and salary sheet
  `SAL-2026-0001` for December 2026 (Md Shahin Hossain, salary 15,000, advance cut 1,020 prefilled, net 13,980; save and
  post). Each showed its success message and a draft voucher waiting for approval in Accounting.
- Project spending for P001 went from 1,142,655 to 1,162,135 (+500 + 5,000 + 13,980 net salary), as expected: the advance
  was already counted when given, so it is not counted again.
- No server error logged; only the EF `FirstOrDefault` without `OrderBy` warning again. These test entries and their draft
  vouchers stay in the local database (reverse them, or delete the draft vouchers in Accounting, to remove them).
- No code changed, no migration. Commit `85837af` (both walkthrough entries).

### 2026-12-23 (browser walkthrough, read-only)
- Started `Erp.Web` locally (http profile, :5042), signed in as the seeded admin and opened 37 Construction pages in Chrome
  (Playwright script, not in the repo): all 10 list pages, the 5 reports with and without project P001, details pages of a
  project, site expense, contractor, work order, contractor entry and staff advance, and the create/edit forms. All returned
  200 with no server exception or browser console error. Project spending for P001 adds up: materials 1,006,044 + site
  expenses 85,591 + contractor bills 50,000 + staff advances 1,020 = 1,142,655.
- Not covered: no form submitted (nothing saved or posted). Server log shows only an EF warning about `FirstOrDefault`
  without `OrderBy` (not traced to a page yet).
- Noticed: the seeded admin `admin@erp.com` still signs in with the seeded first password on the local database.
- No code changed, no migration, no commit.

### 2026-12-23 (project spending counts purchase orders paid ahead)
- Why: an order paid in full whose goods come in installments must show as spent when the money is paid, not only as the
  goods arrive.
- A purchase order can now be **for a project** (P&I, see its log). `IProjectMaterialReport.OrdersPaidAheadAsync` (Erp.Core
  contract `OrderPaidAheadRow`, `OrderPaymentLine`) gives each project order with a payment: total, paid, received, paid ahead
  (paid − received) at the period's end and start, and the payments in the period.
- `ProjectCostDto.MaterialsPaidAhead` (paid ahead at the end − at the start, so the received part is not counted twice: it is
  in materials bought) is part of `TotalSpent`; `PaidAheadNow` is what is paid for and still to come.
  `ProjectSpendingReport.PaidOrders`. `ProjectReportService.CostsAsync/SpendingAsync`.
- Screens: Project spending gets "Paid to suppliers, goods still to come" (per order) in the total, "Goods paid for, still to
  come" in the side table, and a "Purchase orders paid for the project" table with every payment, linked to the order.
  Project details shows "Goods paid for, still to come". Project cost (materials when used) and cost by month unchanged.
- Tests: `Spending_counts_an_order_paid_ahead_and_the_goods_still_to_come` (52 Construction tests); P&I tests for the report
  side. All suites pass. Migration `AddOrderProject` (P&I), applied to the local database. Screens not tried in a browser.
- Commit `d5e93f6` (branch `purchase-order-payments`).

### 2026-12-23 (materials paid in full, delivered to the site as needed; in Purchase & Inventory)
- A purchase order can now be paid in full before delivery and its goods received in installments into the project's site
  store (`SITE-<code>`), billed per delivery or once for the whole order. Each receipt into the site store counts for the project
  as before (material reports, project spending when received). Details in `Erp.Modules.PurchaseInventory-Progress.md`.
- No Construction code changed except `FakeAccounting` (the gateway's new methods). Migration `AddOrderPayments` (P&I).
  Money paid in advance for goods not yet delivered is not project spending until they are received (orders have no project).
- Commit `de61526` (branch `purchase-order-payments`).

### 2026-12-22 (new salary sheet fills in advances)
- `SalaryService.NewSheetAsync`: each person's advance cut starts at the advance they still owe (any project), up to their
  salary; people who owe an advance taken on this project and are not on the previous sheet are added (no salary yet,
  `SalaryLineDto.AddedForAdvance`); lines also get the advance taken in the month. Works without a previous sheet too.
  `FillSheetAdvancesAsync` now takes the sheet's id, month and payment date (0 for a new sheet).
- Form: "N taken this month" under the advance cut, a note on people added for their advance, a line saying the cuts were filled in.
- Test `A_new_sheet_fills_in_advances_and_adds_people_who_owe_one`; 51 Construction tests pass. No migration. Not tried in a browser.
- Commit `ae7490f` (branch `construction-staff-advances`).

### 2026-12-22 (staff advances in project spending; advances and due on the salary sheet)
- **Project spending** now counts staff as paid: `ProjectCostDto.SalariesPaid` (net of posted sheets, by the month they are
  for) + `AdvancesPaid` (posted advances of the project dated in the period) = `StaffPaid`, and `TotalSpent` uses `StaffPaid`
  instead of the salary cost, so an advance cut from a later salary is counted once (when given). `Salaries` (cost: gross −
  other cuts) and `Total` are unchanged.
- `ProjectSpendingReport`: `Salaries` by month are now net paid; new `StaffPayments` (every posted salary line and advance, by
  date, with links) and `Staff` (per person: salary, advances paid, cuts, net salary paid, total paid, advance still owed now
  on every project). View `Views/Report/Spending.cshtml`: "Staff: salaries and advances paid" section, a per-person table and
  an every-payment table; side panel shows the salary cost too.
- **Salary sheet details**: new columns advance taken this month, advance owed (posted advances up to the payment date less
  earlier posted sheets' cuts, any project), advance still due after the cut (`SalaryLineDto.AdvanceTakenInMonth`,
  `AdvanceOwedBefore`, `AdvanceDueAfter`; `SalaryService.FillSheetAdvancesAsync`). Form shows "still due" live beside "owes".
- `SalaryService.PersonKey` and the advance balances are `internal static` (shared with the report service).
- Test `Spending_counts_staff_advances_once_and_lists_every_payment`; 50 Construction tests pass. User guide updated.
  No migration. Not tried in a browser.
- Commit `4c5ee42` (branch `construction-staff-advances`).

### 2026-12-22 (fix: salary sheets and staff advances pages failed)
- Both pages (and the salary sheet / advance forms) failed on SQL Server: `EmployeeLookup` (HRM) built
  `EmployeeLookupDto` with its constructor and then sorted (`ListAsync`) or filtered (`GetAsync`) on its members, which EF
  Core cannot translate ("The LINQ expression ... could not be translated"). The tests use fake employees, so it was not caught.
- `Erp.Modules.HRM/Services/EmployeeLookup.cs`: filter and sort on the `Employee` entity, project to the DTO last. Checked
  with a throw-away SQL Server translation test (old query fails, new one translates; not kept). All suites pass
  (Construction 49). No migration. Not tried in a browser.
- Commit `9eabdfd` (branch `master`).

### 2026-12-21 (contractor: bill and pay together)
- Why: contractors are paid a little every few days, and a payment alone is only an advance; project cost counts posted bills.
- `IContractorService.BillAndPayAsync`: one new bill and one new payment of the same amount, date, reference and notes on an
  open work order (open project), both saved and posted in one transaction (both journals sent; a refusal undoes both).
  Needs `CON.Contractor.Manage` and `CON.Contractor.Post`; the payment needs an active cash or bank account.
- New payment form: checkbox **Bill and pay together** (new payments only, for users who can post; hides "Save draft").
  `ContractorEntryController.Create/Save` take `billToo`; the work order page has a **Bill and pay** button (open work orders).
- Tests: 2 new in `ContractorServiceTests`; 49 Construction tests pass. No migration. Not tried in a browser.
- Commit `912f4a5` (branch `construction-module`).

### 2026-12-21 (site expense form: add/remove payment rows)
- `Views/SiteExpense/Form.cshtml`: Payments starts with one row instead of 5 fixed blank rows; each row ends with +
  (add a row below) and − (remove it; on the last row it clears it). Row names are renumbered after each change.
- `SiteExpenseController.FillForm` adds a blank row only when there are no lines (`BlankRows` removed). No migration.
  Not tried in a browser. Commit `57aec9f` (branch `construction-module`).

### 2026-12-21 (Project spending report)
- New report **Construction > Reports > Project spending** (`ReportController.Spending`, `Views/Report/Spending.cshtml`,
  tab added in `_Nav`): everything spent on one project with materials counted when bought: each material bought
  (stocked), items not stocked, site expenses by head, contractor bills by contractor, salaries by month, total spent
  against the budget, plus materials still in the store, owed to contractors and the cost (materials when used) for comparison.
- `IProjectReportService.SpendingAsync` returns the new `ProjectSpendingReport`; its totals come from `ProjectCostAsync`, so
  both reports agree. `ProjectCostDto.TotalSpent` = materials bought + not stocked + site expenses + contractor bills + salaries.
- Project page: "Total spent" line and a "total spent" link. User guide updated.
- Test `Spending_counts_materials_when_bought_and_adds_every_section` (47 Construction tests pass). No migration. Not
  tried in a browser. Commit `40d8187` (branch `construction-module`).
- Bills entered directly in Accounting under the project's cost center are not included (Construction documents only).

### 2026-12-20 (fix: site expense "The value '' is invalid")
- `SiteExpenseController`: saving failed whenever a Payments row was left empty, because its empty Amount box could not
  be read as a number. Fixed with the shared `Erp.Web/Models/LineFormModelState.cs` (`ModelState.IgnoreEmptyLineBoxes()`),
  which clears binding errors for empty `Lines[...]` boxes so empty means 0: rows with no head and no amount are skipped
  by the service, and a head with no amount gets "Every amount must be greater than zero". Non-numeric text still fails.
- `SalarySheetController` uses the same helper (an empty gross on a named row gets "<name>: enter the salary").
- The same helper is used by the P&I and Sales line forms (see their progress logs). No migration.
- Commit `70cbc34` (branch `construction-module`).

### 2026-12-19 (seeded the local database)
- Started `Erp.Web` (http://localhost:5042) on the migrated local database; the start-up seeders ran, Construction's
  included (units, materials, Project Costs accounts, expense heads, settings, and the Site Engineer and Project Manager
  roles). No error in the start-up log; the home page answers 200. The seeded rows were not checked with a database query.

### 2026-12-19 (slice 8: tests and documentation)
- `Erp.Modules.Construction.Tests/EndToEndTests.cs`: the whole flow on the real seeder, Purchase & Inventory and Accounting
  services (cash purchase of cement and bulbs, issue of 40 bags, tea expense, contractor bill and payment, staff advance and
  a two-person salary sheet with an advance cut). Checks the project cost (173,300), the purchase summary, the store balance
  (60 bags left), that all 7 draft journals balance, and that the lines under cost center `P1` add up to the project cost.
- Standard roles (`Erp.Infrastructure/Security/StandardRoles.cs`): "Site Engineer" (enters Construction drafts, material
  issues and site purchases; cannot post) and "Project Manager" (also projects, setup, posting, and Accounting's
  `Voucher.Create`, which posting needs). Assertions added to `UserAdministrationTests`.
- User guide `Erp.Modules.Construction-UserGuide.md`: setup, a new site, daily entries, the monthly salary sheet,
  mistakes, reports, roles, what is not covered.
- 46 Construction tests; all suites pass. No migration.
- Commit `6cf121d` (branch `construction-module`).

### 2026-12-19 (slice 7: reports and project dashboard)
- New contract `Erp.Core/Contracts/Inventory/ProjectMaterialContracts.cs`: `IProjectMaterialReport` with purchase lines
  (posted direct purchases for the projects or into their stores, posted goods receipts into their stores: date, seller,
  supplier or shop, quantity, rate, amount, trucks, vehicle, challan), issue lines (posted issues of the projects, with work
  area) and a store's balance (opening, received, issued, other, closing, value). Implemented in Purchase & Inventory
  (`Services/ProjectMaterialReport.cs`).
- `Services/ProjectReportService.cs` (Construction): project cost (materials used + bought not stocked + site expenses by head
  + contractor bills + salaries, against the budget; also stocked materials bought, materials in the site store now, owed to
  contractors), material purchase summary (quantity, trucks, amount, average / lowest / highest rate, from suppliers vs shops),
  material used (with what was bought in the same period), site store balance, and cost by month (up to 36 months, site
  expenses split by head).
- Screens: Construction > Reports with tabs Project cost, Cost by month, Material purchases (with every line on request),
  Material used, Site store balance; project / date / material filters; printable. The project page shows its cost so far,
  budget used and left (with a bar), store value and contractor balance, with links to the reports.
- Tests: `ProjectReportServiceTests` (4, with a fake material report and real posted expenses, contractor entries and a
  salary sheet) and `ProjectMaterialReportTests` in Purchase & Inventory (2). 45 Construction and 139 PI tests pass; all
  suites pass. No migration.
- Commit `7027f7d` (branch `construction-module`).

### 2026-12-19 (slice 6: salary sheets and staff advances)
- `Erp.Core/Contracts/Hrm/EmployeeContracts.cs`: `IEmployeeLookup` / `EmployeeLookupDto`; implemented by
  `Erp.Modules.HRM/Services/EmployeeLookup.cs` (code, name, designation, department, phone, active).
- **Salary sheet** (`con.SalarySheet` + lines, `SAL-2026-0001`): project, month and year (one draft or posted sheet per project
  and month, also a filtered unique index), paid-on date (in that month or later), paid-from cash or bank account, notes.
  Lines: HRM employee or a name only (e.g. a night guard not in HRM), designation, salary, advance cut, other cut, net,
  remarks; nobody twice; cuts not more than the salary. A new sheet copies the people, salaries and account of the
  project's latest earlier sheet (cuts start at zero) and shows each person's advance still owed. Posting checks the advance
  cut against what is owed and sends: Dr site staff salary (salary − other cuts, project code as cost center), Cr staff
  advances (cuts), Cr cash or bank (net). Cancel, reverse (once Accounting lets go), send again. Printable with a signature column.
- **Staff advance** (`con.StaffAdvance`, `ADV-2026-0001`): project, HRM employee or name, date, amount, paid from, reason.
  Posting: Dr staff advances / Cr cash or bank. An advance already cut from salary cannot be reversed. "Still owed" table per
  person on the advances screen.
- Settings get `SalaryAccount` and `StaffAdvanceAccount` (screen and validation); the seeder fills them with "Site Staff
  Salary" and "Staff Advances" (new settings, or existing ones where both are empty).
- Permissions `CON.Salary.View/Manage/Post`. Screens: Salary sheets (choose project and month, then the sheet), Staff
  advances (sidebar "Staff"); the project page links to its salary sheets and "New salary sheet". Program.cs registers
  `IEmployeeLookup` and `ISalaryService`.
- Migration `AddSalarySheets` (columns on `con.Setting`; tables `con.SalarySheet`, `con.SalarySheetLine`, `con.StaffAdvance`),
  applied to the local database 2026-12-19.
- Tests: `SalaryServiceTests` (9, with fake HRM employees and Accounting) and salary settings in the seeder test. 41
  Construction tests pass; all suites pass.
- Commit `9547553` (branch `construction-module`).

### 2026-12-19 (slice 5: contractors)
- **Contractor** (`con.Contractor`, code `CTR-00001`): name, trade, phone, national ID, address, notes, active. Screen with
  billed / paid / balance per contractor; the details page is the contractor's statement (work orders and a ledger of posted
  bills and payments with running balance).
- **Work order** (`con.ContractorWorkOrder`, `WO-2026-0001`): project, contractor, work, work area, agreed amount (zero when
  paid as billed; editable for extra work), dates, notes. Open → Completed (payments still allowed, no new bills) → reopen;
  Cancelled only while it has no draft or posted entry. Shows agreed, billed, paid, owed (or advance) and left to bill, and
  flags bills over the agreed amount. New work orders need an open project and an active contractor.
- **Bills and payments** (`con.ContractorTransaction`, kind Bill `CB-…` / Payment `CP-…`): date, amount, reference (bill or
  cheque no.), payments' cash or bank account. Draft → Posted / Cancelled / Reversed, as site expenses. Posting sends a draft
  journal (key `CTR:{id}`): bill Dr contractor charges with the project code as cost center / Cr contractor payable; payment
  Dr contractor payable / Cr cash or bank. Paying more than billed is an advance (negative balance).
- **Construction settings** (`con.Setting`, one row): the contractor charges and contractor payable accounts. The seeder adds
  an ordinary "Contractor Payable" liability account under Current Liabilities and points the settings at it and at
  "Contractor Charges", only while there are no settings.
- Shared `Services/ConstructionPosting.cs` (numbers, transactions, sending journals, the reversal check), now also used by
  site expenses. Permissions `CON.Contractor.View/Manage/Post`.
- Screens: Contractors, Work orders, Bills and payments, Settings (sidebar); the project page links to its work orders and
  "New work order".
- Migration `AddContractors` (tables `con.Contractor`, `con.ContractorWorkOrder`, `con.ContractorTransaction`, `con.Setting`),
  applied to the local database 2026-12-19.
- Tests: `ContractorServiceTests` (9) and contractor accounts and settings in the seeder test; `FakeAccounting` shared.
  32 Construction tests pass; all suites pass. No Accounting or Purchase & Inventory code changed.
- Commit `eaedb5d` (branch `construction-module`).

### 2026-12-19 (slice 4: site expenses)
- **Expense heads** (`con.ExpenseHead`): name, Accounting expense account, description, in use. This is the "posting
  settings" of the plan: each kind of site cost says which account it goes to; several heads may share one. The seeder adds
  eight heads (labour payment, labour tips / bakshish, tea and snacks, drinking water, transport and carrying, electricity and
  utilities, small items and tools, miscellaneous) mapped to the "Project Costs" accounts, only while there are no heads.
  Screen: Construction > Setup > Expense heads (permission `CON.Setup.Manage` to change).
- **Site expense** (`con.SiteExpense` + lines, numbered `EXP-2026-0001` from `con.Sequence`): date, project (required; closed
  projects refused for new ones), paid-from cash or bank account, notes; lines with head, paid to (e.g. the labour sardar),
  description, optional quantity and unit (12 labour, 3 trips), amount. Draft → Posted, Cancelled (draft, with reason) or
  Reversed (with reason, only once Accounting holds no live voucher for it).
- Posting sends a draft journal to Accounting at once through `IPurchaseAccountingGateway.CreateDraftJournalAsync`
  (source `Construction`, key `EXP:{id}`): one debit per expense account with the project code as cost center, credit the
  cash or bank account. A refusal by Accounting undoes the posting. Without Accounting the expense posts and "Send again"
  sends it later (idempotent by key). Details show the voucher and its status.
- Permissions `CON.Expense.View/Manage/Post`, `CON.Setup.Manage`. Screens: Site expenses (filters: project, status, dates,
  text; posted total), form with five blank rows and a live total, details with post / cancel / reverse / send again. The
  project page links to its expenses and "New expense".
- Files: `Entities/SiteExpense.cs` (ExpenseHead, SiteExpense, SiteExpenseLine, ConstructionSequence), `DTOs/SiteExpenseDtos.cs`,
  `Services/SiteExpenseService.cs`, configuration, UoW, `ConstructionSeeder.SeedExpenseHeadsAsync`, Program.cs,
  `Areas/Construction/Controllers/{SiteExpense,ExpenseHead}Controller.cs` and views, sidebar.
- Migration `AddSiteExpenses` (tables `con.ExpenseHead`, `con.SiteExpense`, `con.SiteExpenseLine`, `con.Sequence`), applied to the local database 2026-12-19.
- Tests: `SiteExpenseServiceTests` (9, with a fake Accounting gateway) and expense heads in the seeder test. 23 Construction
  tests pass; all suites pass. No Purchase & Inventory or Accounting code changed.
- Commit `0f200e4` (branch `construction-module`).

### 2026-12-19 (slice 3: material issues to projects, cost centers)
- Stock issues carry a project and a work area ("3rd floor slab"). A project's issue comes from its site store, an issue from a
  site store belongs to its project, and with no person named it is issued to "Project <code>". Completed projects take no new
  issues. Issue list filters by project and shows the work area; the project page links to its issues and "Issue material".
- Cost center = project code on the cost lines sent to Accounting: the consumption line of an issue (and its reversal), the
  non-stock line of a direct purchase (cash journal or credit purchase voucher) and of a goods receipt into a site store.
  Inventory, received-not-invoiced and cash lines carry none. So Accounting's reports filtered by cost center show what each
  project used, not what was bought into its store.
- Decision: goods receipts get no project column; their project is the one whose site store they went into.
- Migration `AddProjectToStockIssues` (columns `ProjectId`, `WorkArea` on `pi.StockIssue`; fills `ProjectId` of earlier issues
  taken from a site store), applied to the local database 2026-12-19. Details in `Erp.Modules.PurchaseInventory-Progress.md`.
- Commit `cbf8448` (branch `construction-module`).

### 2026-12-19 (slice 2: direct purchases, in Purchase & Inventory)
- Direct purchase (`DP-2026-0001`): goods bought and received in one step, for a project or not. From a supplier in the
  directory (on credit or paid now) or from a shop with no supplier record (paid now, seller's name written). Lines keep
  quantity in the stock unit, rate, truck count, vehicle and challan numbers; the same product may be on several lines.
  Draft, post (into the store at each line's rate), cancel, reverse. A project's purchase goes into its site store; goods put
  into a site store belong to that store's project; completed projects take no new purchases.
- Accounting: a cash purchase is a journal (Dr Inventory / non-stock, Cr the cash or bank account); a credit purchase is a
  purchase voucher owed to the supplier (a prospect becomes an Accounting supplier when it is sent). Both are sent from
  Purchase & Inventory's "Send to Accounting" page. Details in `Erp.Modules.PurchaseInventory-Progress.md`.
- Project details page links to the project's purchases and "New purchase".
- Migration `AddDirectPurchase` (tables `pi.DirectPurchase`, `pi.DirectPurchaseLine`), applied to the local database 2026-12-19.
- Commit `d8a59a5` (branch `construction-module`).

### 2026-12-19 (slice 1: skeleton, projects with site stores, seed)
- New project `Erp.Modules.Construction` (in `Erp.Solution.slnx`, referenced by Erp.Infrastructure and Erp.Web):
  - `Entities/Project.cs` (code up to 15 characters, fixed after creation; name, address, client, dates, budget, status
    Planning/Running/OnHold/Completed, `WarehouseId` soft link), `Entities/ConstructionDomainException.cs`, `Enums/ConstructionEnums.cs`.
  - `Data/ConstructionConfiguration.cs` (table `con.Project`, unique code and unique store among non-deleted projects),
    `Data/ConstructionModuleExtensions.cs` (`ApplyConstructionModule`, `AddConstructionModule`).
  - `Security/ConstructionPermissions.cs`: `CON.Project.View`, `CON.Project.Manage`.
  - `Repositories/IConstructionUnitOfWork.cs`; `Services/ProjectService.cs` (`IProjectService`: list/search, get, save;
    creating a project creates its store in the same transaction) and `ProjectLookup` (the `IProjectLookup` contract);
    `Services/IConstructionUserContext.cs`.
- Contracts in Erp.Core: `Contracts/Construction/ProjectContracts.cs` (`IProjectLookup`, `ProjectLookupDto`) and
  `Contracts/Inventory/SiteStoreContracts.cs` (`ISiteStoreService`), implemented in Purchase & Inventory by
  `Services/SiteStoreService.cs` (creates or reuses the warehouse `SITE-<code>`, sales may not take it below zero).
- Infrastructure: `UnitOfWork` implements `IConstructionUnitOfWork`; `AppDbContext` applies the module; `PermissionCatalog`
  lists the Construction permissions (so Admin gets them); new `Seed/ConstructionSeeder.cs`, run after the Sales seeder:
  - units BAG, CFT, SFT, RFT, TRUCK, TON, COIL and the usual ones (only the missing ones);
  - once: a "Construction materials" category tree (cement, sand, stone and chips, bricks, rod and steel, electrical,
    plumbing, sanitary, hardware, other) and 20 materials (OPC/PCC cement, sand, stone chips, brick chips, bricks, MS rod
    10/12/16/20 mm, binding wire, wire, switch, socket, bulb, shade, pump, PVC pipe);
  - once the chart has its roots: "Project Costs" expense group (Material Consumed, Labour Wages, Labour Tips and Bakshish,
    Contractor Charges, Site Staff Salary, Site Food and Water, Transport and Carrying, Site Utilities, Miscellaneous Site
    Expenses) and "Staff Advances" under Current Assets.
- Web: `Areas/Construction` with `ProjectController` and views Index (search, status filter), Form, Details (store link,
  cost center); `WebConstructionUserContext`; Program.cs registrations; sidebar group "Construction"; layout module name.
- Migration `AddConstructionProjects` (schema `con`, table `Project`), applied to the local database on 2026-12-19 with
  `dotnet ef database update --project Erp.Infrastructure --startup-project Erp.Web`.
- Tests: new `Erp.Modules.Construction.Tests` (14: project creation with store, code rules, edit keeps code and renames
  store, reuse of an existing store warehouse, permission, lookup, search; seeder idempotence, accounts, materials).
  `Erp.Infrastructure.Tests` permission catalog test now includes Construction. All suites pass (Accounting 242,
  Construction 14, Purchase & Inventory 121, Sales 118, Infrastructure 13).
- Commit `168a745` (branch `construction-module`).
