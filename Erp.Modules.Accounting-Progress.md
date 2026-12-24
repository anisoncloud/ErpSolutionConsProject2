# Erp.Modules.Accounting - Progress Log

Spec: [Erp.Modules.Accounting-Development-Prompt.md](Erp.Modules.Accounting-Development-Prompt.md) (read-only; do not edit it).
This file is the running record of what has been built. **Update it after every step** (see CLAUDE.md).

## Convention decisions (prompt vs. existing solution)
The prompt assumes Clean Architecture layers per module and CQRS/MediatR. The solution actually uses a modular monolith (see CLAUDE.md): per-module Entities/DTOs/Repositories/Services, one `AppDbContext` and `UnitOfWork` in Erp.Infrastructure, MVC Areas in Erp.Web, manual DI in `Program.cs`. **The existing convention is followed.** No MediatR; services are used instead.

## Status by spec section

| # | Spec section | Status |
|---|---|---|
| 1 | Chart of Accounts | Mostly done (see gaps) |
| 7 | Fiscal years and periods (open / soft-close / hard-lock / reopen) | Done, except year-end closing |
| 7 | Audit trail | Partly done: append-only table + service, no viewer, no DB protection, no hash chain |
| - | Security / permissions | Partly done: policies and role claims seeded; segregation of duties not yet used |
| 2 | Voucher / journal engine, posting engine, preview, approval | Slices 1 to 3 done for **Journal, Receipt, Payment, Contra**: draft, submit, approve/reject (maker-checker), preview, post, reverse, gap-free numbering per type and fiscal year, ledger entries. Sales/Purchase/notes added in slice 5. `AccountBalance` snapshots: not started |
| 3 | AR / AP, open items, allocations, aging | Done (customers, suppliers, sales/purchase, credit/debit notes, receipt/payment allocation, statement, aging). Missing: credit-limit enforcement on posting, aging export, bad-debt/write-off, service-level (DB) tests |
| 4 | Tax and compliance (BD) | First cut done: tax codes, VAT/withholding on sales/purchase documents and notes, VAT summary, register + CSV. Missing: tax on payments/receipts and journals, zero-rated lines in register, dedicated challan voucher, Mushak-specific layouts, AIT/TDS/VDS rate tables by category, `Account.TaxCodeId` defaults |
| 5 | Bank reconciliation | Done for CSV: bank accounts, import, auto/manual/split/merge matching, adjustment drafts, cheque tracking, reconciliation statement with lock. Missing: Excel import, bounce reversal voucher, ledger entries before the first statement are assumed cleared, no report export |
| 6 | Financial reports | Core set done: trial balance, general ledger, cash/bank book, day book, income statement, balance sheet (see log). Not done: export (Excel/PDF), comparative periods, cash flow, voucher register as a report, tax and aging reports |
| 7 | Year-end closing, audit viewer | Done. Missing: un-closing a year, audit hash chain |
| - | Integration contracts / events, seed templates, README | Done (events are in-process and not durable; one CoA template; no fiscal-year seed) |

### Known gaps in what is already built
- CoA: Excel import/export (CSV only), configurable depth setting (constant 6), search box in the tree, seed is the 5 roots only (no BD template tree).
- Multi-company: `CompanyId` is carried everywhere but always null (single company).
- Audit: no hash chain (viewer, CSV export, DB append-only trigger and correlation id are done).
- Opening balances are stored on the account only; no opening-balance voucher yet.
- Services and repositories have no tests (only domain entity tests).
- The Bangladesh chart template has no goods-received-not-invoiced account (needed by Purchase & Inventory).
- Suppliers made from purchase orders: a supplier made by hand in Accounting is not matched by name, so buying from it through Purchase & Inventory creates a second party unless it was imported into the directory first. The Party screen does not show the directory link.

## Planned slices (vertical, compiling and green after each)
1. **Voucher core**: `Voucher`, `VoucherLine`, `VoucherSequence`, `LedgerEntry`, `ApprovalRecord`; double-entry/balance invariants in the aggregate; Journal voucher type first; sequential gap-free numbering.
2. **Workflow + posting engine**: submit / approve / reject / preview / post / reverse; maker-checker; period and account checks; one transaction; `AccountBalance` snapshots; marks `Account.HasPostings`.
3. **Other voucher types**: Contra, Receipt, Payment, then Sales and Purchase (need parties).
4. **Reports**: General Ledger, Trial Balance, P&L, Balance Sheet, day/cash/bank book, voucher register.
5. **AR / AP**: parties, open items, allocations, credit/debit notes, aging, control-account reconciliation.
6. **Tax**: TaxCode, TaxPolicy (BD), tax lines on vouchers, registers, challan voucher. All rates flagged "verify with accountant".
7. **Bank reconciliation**: bank accounts, statement import, matching, cheque status, reconciliation statement.
8. **Year-end closing**, audit viewer, integration events/contracts, seed templates, README, remaining tests.

## Change log (newest first)

### 2026-12-24 (delete a draft made by another module)
- Problem: a draft locked to its source (order payments from Purchase & Inventory; Sales invoices, credit notes and receipts) had no
  button to remove it. **Delete draft** was shown only on editable vouchers, though the service allowed it and messages ask for it.
- `Voucher.IsDeletable` (any draft), `VoucherDetailDto.IsDeletable` / `SourceModule`; the voucher page shows **Delete draft** on every
  draft to users with `Voucher.Edit`. For a voucher from another module the question says that the entry there is not cancelled.
- Known gap: a locked voucher that was **rejected** can be neither edited, submitted again nor deleted.
- Tests: 1 new in Purchase & Inventory's `AccountingIntegrationTests` (draft deleted, then payment and order cancelled). No migration.
  Not tried in a browser. Commit `8efd689`.

### 2026-12-24 (voucher numbers: never give one that is already used)
- Problem: reversing a posted payment failed with a duplicate key on `IX_Voucher_CompanyId_VoucherType_VoucherNo`. The counter
  belongs to the fiscal year but the number is written with the year's name, so two years with one name, or a counter that fell
  behind, gave a used number again. Which of the two happened in the user's database was not checked.
- `VoucherService.LastUsedNumberAsync` + `VoucherSequence.SkipTo`: posting, reversing and the preview move past used numbers. A clash
  between two users posting at once now shows "Another posting was in progress" instead of an error page.
- `FiscalYearService.CreateAsync` refuses a name that another fiscal year already has (existing years are not changed).
- Tests: 2 new in Purchase & Inventory's `AccountingIntegrationTests` (both failed before the fix). No migration. Commit `f1d49f7`.

### 2026-12-23 (remove a match, so a matched voucher can be reversed)
- Problem: reversing a payment, receipt, note, invoice or bill that was matched, even in part, was refused with "Remove the matches
  first", but no screen could remove a match.
- `IPartyService.RemoveMatchAsync` (needs `Voucher.Post`, audited as `RemoveMatch`): both documents get the amount back as
  outstanding; the ledger does not change. The match between a voucher and its own reversal cannot be removed.
- Voucher page: **Remove match** beside each match (`Party/RemoveMatch`); the refusal message says where it is.
- A match made by Sales or Purchase & Inventory can be removed too. It then shows there as not matched and can be made again.
- Tests: 2 new in Purchase & Inventory's `AccountingIntegrationTests` (unmatched payment reversed; matched payment refused, match
  removed, reversed). Not checked in a browser. No migration. Commit `64b9a9f`.

### 2026-12-23 (for Purchase & Inventory: supplier payments against orders, matching)
- `IPurchaseAccountingGateway` (Erp.Core) gets `CreateDraftSupplierPaymentAsync` (a draft **payment** voucher: Dr the supplier's
  payable, Cr cash or bank, unmatched, locked to its source like Sales' receipts), `SettleAsync` (matches posted payments to
  posted bills of one supplier, oldest first, as far as each has money left; allocations keyed `SET:{payment key}>{bill key}:{n}`,
  needs `Voucher.Post`) and `OpenAmountsAsync` (amount and unmatched part of posted payments and bills by source key).
  Implemented in `Services/PurchaseAccountingGateway.cs`. Records: new `SupplierPaymentVoucherRequest`, `SupplierSettleRequest`,
  `OpenAmountDto`. No Accounting migration.
- Tested through Purchase & Inventory's `AccountingIntegrationTests` (3 new, on the real voucher, posting and allocation
  services); all suites pass (Accounting 242).
- Commit `de61526` (branch `purchase-order-payments`).

### 2026-12-19 (for Construction slice 5: contractors)
- No Accounting code changed. `ConstructionSeeder` adds an ordinary (not control) "Contractor Payable" liability account
  under Current Liabilities; contractor bills and payments arrive as draft journals (source `Construction`, key `CTR:{id}`)
  through `IPurchaseAccountingGateway`, with the project code as cost center on the contractor charges line.
- Commit `eaedb5d` (branch `construction-module`).

### 2026-12-19 (for Purchase & Inventory: cost centers on purchase vouchers)
- `PurchaseVoucherLine` (Erp.Core contract) has an optional `CostCenter`; `PurchaseAccountingGateway.CreateDraftPurchaseAsync`
  copies it to the voucher line. Construction projects' codes arrive this way and on system journals. No Accounting migration.
- Commit `cbf8448` (branch `construction-module`).

### 2026-12-19 (for Purchase & Inventory direct purchases)
- `IPurchaseAccountingGateway.ListCashAccountsAsync` (Erp.Core contract) and its implementation in `PurchaseAccountingGateway`:
  the active cash and bank accounts, for purchases paid at once. Direct purchases are sent as a journal crediting that account
  (cash) or a purchase voucher to the supplier (credit), through the existing gateway methods. No Accounting migration.
- Commit `d8a59a5` (branch `construction-module`).

### 2026-12-19 (for the Construction module: project cost accounts)
- No Accounting code changed. `Erp.Infrastructure/Seed/ConstructionSeeder.cs` adds to an existing chart, once and only when the root accounts exist: an expense group "Project Costs" with nine posting accounts (material consumed, labour wages, labour tips, contractor charges, site staff salary, site food and water, transport, site utilities, miscellaneous) and a "Staff Advances" asset account under Current Assets (or the asset root). Codes come from `AccountCodePolicy.SuggestNext`. No control account is added, so supplier creation still finds a single payable control account.
- Construction projects will use their code as the voucher line cost center. See `Erp.Modules.Construction-Progress.md`.
- Commit `168a745` (branch `construction-module`).

### 2026-12-10 (seeder: Accountant no longer re-granted, branch `user-management`)
- `AccountingSeeder` no longer grants the Accountant role its permissions on every start, because that undid changes made on the new role screen (Administration > Roles). Standard roles, Accountant included, are now seeded once by `IdentitySeeder` from `Erp.Infrastructure/Security/StandardRoles.cs`: when the role is created, or when it has no permission at all. Existing databases keep the claims the Accountant role already has.
- The new standard Accountant prepares vouchers (view, create, edit, bank reconcile, supplier invoices) but cannot approve, post, reverse, close periods or change setup. Approving and posting belong to the new **Finance Manager** role.
- Admin is unchanged: it still gets every Accounting permission, voucher self-approval included, so that a lone administrator can post.
- No Accounting code, migration or behaviour changed. See `Erp.UserManagement-Progress.md`.
- Commit: `cab6534` (branch `user-management`).

### 2026-12-09 (UI refresh: Accounting pages, branch `ui-refresh`)
- The look changed, nothing else: no behaviour, routes, form field names or script element ids changed, and there is no migration.
- List, report and setup pages:
  - a page header with an icon, a help line and the actions on the right;
  - a filter bar instead of the small inline forms;
  - bold voucher, account and cheque numbers and `dd MMM yyyy` dates;
  - status, kind and type values shown as badges;
  - empty states with an icon;
  - Edit, Open, Deactivate and Delete as icon buttons instead of yellow and outline ones.
- Reports keep an "All reports" button in the header. The report index lists each report with an icon. Balanced and not-balanced banners get icons.
- Details pages (voucher, post preview, party statement, fiscal year, year close, bank statements, match workbench, reconciliation):
  - a title row with a status badge and the actions;
  - the facts in a soft panel (voucher, preview, statement, audit row);
  - section titles with icons;
  - icons on Submit, Approve, Reject, Post, Reverse, Match, Reconcile, Lock and similar buttons.
- Forms (vouchers, account, party, tax code, bank account, CSV import): a page header, section titles, and an action bar with Save/Cancel. The remove-line icon in voucher forms has `pe-none`, so clicks still reach the button that the `remove-row` script checks.
- `Shared/_Alerts` shows icons and the Warning message, as in Sales and Purchase & Inventory.
- Commit `edd5fcf`.

### 2026-12-07 (for Sales slice 6: credit notes)
- Contract (`ISalesPostingGateway`): `CreateDraftSalesCreditNoteAsync(SalesInvoiceVoucherRequest)`, a draft **SalesCreditNote** voucher with VAT as Sales credited it (per code, at the invoice's rates), locked to Sales, idempotent by `CN:{id}`. The gateway builds invoices and credit notes through one method (`PartyDocumentAsync`), differing only in the voucher type.
- `SalesMatchRequest.ReceiptSourceKey` renamed `CreditSourceKey`: a match's credit side is now a receipt or a credit note (`CMATCH:{id}`).
- No schema change in Accounting.
- Gaps: the credit-note call has no service-level test (no DB fixture in this project), as for the invoice call.
- Tests: no new Accounting tests; 242 pass. Commit `81e160f` (branch `sales-pos-spec`).

### 2026-12-07 (for Sales slice 5c: customer receipts and their matches)
- Contract (`ISalesPostingGateway`): `CreateDraftCustomerReceiptAsync(SalesReceiptVoucherRequest)` (draft **Receipt** voucher with the customer party and the chosen cash/bank account, unmatched, idempotent by source key `RCV:{id}`); `MatchAsync(SalesMatchRequest)` (matches a posted receipt to a posted invoice, found by their source keys, as an applied `Allocation`, idempotent by `MATCH:{id}`; needs `VoucherPost`, like a manual match); `FindMatchesAsync`; `ListCashAccountsAsync` (active postable cash and bank accounts). Implemented by `SalesAccountingGateway`.
- `Allocation.SourceModule` / `SourceKey` + `SetSource` (unique per company when set, not counting deleted rows).
- `Voucher.TaxAsCharged` renamed `LockedToSource` (`LockToSource()`), now also set on Sales receipts; `VoucherSaveDto.LockToSource` lets a gateway ask for it. Such a voucher cannot be edited in Accounting (delete the draft and send again from its module).
- Migration `20261207082044_AddSalesReceipts` (renames the column, adds the allocation source columns and index, with the Sales receipt tables). Applied to the local database, as are the earlier Sales migrations (`AddSalesCustomerDirectory`, `AddSalesInvoices`), confirmed with `dotnet ef migrations list`.
- Gaps: an Accounting user can still reverse a posted Sales receipt or invoice voucher (after removing its matches by reversal); Sales is not told. `MatchAsync` has no service-level test (no DB fixture in this project).
- Tests: `AllocationTests` +1 (a match's source is set once). 242 Accounting tests pass. Commit `2bcdd32` (branch `sales-pos-spec`).

### 2026-12-07 (for Sales slice 5b: sales invoices with VAT as charged)
- Contract: `ISalesPostingGateway.CreateDraftSalesInvoiceAsync(SalesInvoiceVoucherRequest)` with `SalesInvoiceVoucherLine` (income account code, net, VAT code) and `SalesInvoiceVat` (code, base, amount, rate used), in `Erp.Core/Contracts/Accounting/SalesAccountingContracts.cs`.
- `SalesAccountingGateway` implements it (now optionally takes `IVoucherService`): a draft **Sales** voucher for the customer party (Dr receivable for the gross, Cr income per line, Cr output VAT per code), source module `Sales`, key `INV:{id}`, idempotent; saved and given its source key in one transaction. Rejections come back as `AccountingRejectedException`.
- `TaxCalculator.Charged` (pure): VAT given by another module. The codes are checked as usual (active, effective, mapped, output VAT on a sale); every code on the lines needs exactly one entry whose base is the net of its lines; amount ≥ 0; rate 0–100. The amount is taken as given. `TaxResult` gained an optional `Rate`, so the tax line shows the rate actually charged (custom VAT) in its narration and `TaxRate`.
- `VoucherSaveDto.ChargedTaxes` (`ChargedTaxDto`): when set, `VoucherService.SaveDraftAsync` uses `TaxCalculator.Charged` instead of `Compute` (no withholding allowed with it) and marks the voucher.
- `Voucher.TaxAsCharged` (+ `MarkTaxAsCharged`): such a voucher cannot be edited in Accounting (`UpdateDraft` refuses; the detail DTO reports it not editable). To change it, delete the draft and send it again from Sales. It is submitted, approved, posted and reversed like any sales voucher, and creates the customer's open item as usual.
- Migration `20261207080330_AddSalesInvoices` (adds `acc.Voucher.TaxAsCharged`, default 0, with the Sales invoice tables). **Not yet applied.**
- Tests: `TaxTests` +3 (VAT as charged with its own rate, coverage and base checks, a VAT-as-charged voucher cannot be edited). 241 Accounting tests pass. The gateway itself has no service-level test (no DB fixture in this project). Commit `f0cd2c7` (branch `sales-pos-spec`).

### 2026-12-07 (for the Sales module: gateway, customer parties, journals)
Catch-up entry: these Accounting changes were made with Sales slices 1, 2 and 5a (branch `sales-pos-spec`) and are described in full in `Erp.Modules.Sales-Progress.md`.
- Slice 1 (commit `5aebec6`): contract `ISalesAccountingGateway` in `Erp.Core/Contracts/Accounting/SalesAccountingContracts.cs` (postable accounts; active output VAT codes with a ledger account), implemented by `Services/SalesAccountingGateway.cs`.
- Slice 2 (commit `e0f1a67`): `Party.SalesCustomerId` + `LinkSalesCustomer` (unique per company and kind when set; migration `AddSalesCustomerDirectory`); contract `ISalesCustomerPartyService` implemented by `Services/SalesCustomerPartyService.cs`: a Sales directory customer becomes an Accounting customer party on its first approved order (links the unlinked CRM party of the same company, or creates one on `DefaultReceivableControlAccountCode` / the only receivable control account); opens no transaction; audited `SalesCreate`, `SalesLink`, `SalesUpdate`.
- Slice 5a (commit `9d65e2a`): contract `ISalesPostingGateway` (draft journals through `IAccountingIntegrationService`, find by source key), also implemented by `SalesAccountingGateway` (now optionally takes `IAccountingIntegrationService`). Sales sends cost of goods sold and negative-stock cost corrections as draft journals (source module `Sales`).
- Coming in Sales slice 5b (agreed with the user): a sales-invoice call that posts VAT **as Sales charged it** (amount per tax code), not recalculated by `TaxCalculator`.

### 2026-12-03 (suppliers created from purchase orders)
- A supplier is now entered in the Purchase & Inventory supplier directory and becomes an Accounting supplier when its first purchase order is approved.
- `Party.PurchaseSupplierId` (soft link to the directory supplier, unique per company and kind when set), `Party.LinkPurchaseSupplier`, and a generic `Party.ApplyContact` (CRM's `ApplyCrmContact` now calls it).
- New contract `ISupplierPartyService` in `Erp.Core/Contracts/Accounting/SupplierContracts.cs` (Ensure, Link, UpdateContact), implemented by `Services/SupplierPartyService.cs`. It opens no transaction, so the order approval and the new party commit together; it needs no Accounting permission (a consequence of an approved order); it is audited (`PurchaseCreate`, `PurchaseLink`, `PurchaseUpdate`).
- Payable control account for those parties: new option `Accounting:DefaultPayableControlAccountCode`, or the only active payable control account when there is one.
- `SupplierLookupDto` also carries address, TIN, BIN and the link (used by the directory's import of hand-made Accounting suppliers).
- Migration `AddSupplierDirectory` (shared with Purchase & Inventory) adds the column and index and links every existing supplier party to a directory copy with the same id. **Not yet applied.**
- 238 Accounting tests pass; the new service is tested through the Purchase & Inventory integration tests. Commit `a16502a` (branch `purchase-inventory-stock`).

### 2026-12-03 (README: purchase gateway)
- `Erp.Modules.Accounting/README.md` now describes `IPurchaseAccountingGateway`. Documentation only. Commit `ead97a4` (branch `purchase-inventory-stock`).

### 2026-12-03 (purchase gateway for Purchase & Inventory, slice 6)
- `PurchaseAccountingGateway` implements `Erp.Core/Contracts/Accounting/IPurchaseAccountingGateway`: lists postable accounts and purchase tax codes, creates draft journals (via `AccountingIntegrationService`) and draft **Purchase** vouchers for a supplier (via `VoucherService.SaveDraftAsync` plus source key, in one transaction), and looks vouchers up by source. Drafts only; Accounting's approval and posting still apply, and the acting user needs voucher-create permission. Registered in `Program.cs`.
- No Accounting entity or migration change. 238 tests pass; exercised only by a throwaway in-memory run (see `Erp.Modules.PurchaseInventory-Progress.md`), no repository test of the gateway. Gap: the standard chart template has no goods-received-not-invoiced account. Commit `20f218a` (branch `purchase-inventory-stock`).

### 2026-12-02 (supplier lookup contract for Purchase & Inventory)
- `Erp.Core/Contracts/Accounting/SupplierContracts.cs` (`ISupplierQuery`, `SupplierLookupDto`) and `SupplierQuery` (read-only, parties of kind Supplier), registered in `Program.cs`. No entity or migration change. See `Erp.Modules.PurchaseInventory-Progress.md`. Not committed.

### 2026-12-02 (CRM company Edit fix)
- Edit/Create of a CRM company silently failed when no Mother Company was chosen (non-nullable `int` on the form, validation error not shown). `MotherCompanyId` is now optional on the form (0 maps to null), and the form shows all validation errors. Verified by posting the Edit form with no Mother Company: saved and redirected. The Accounting side (customer created from "Customer" tick) still needs a logged-in check.

### 2026-12-02 (CRM customer sync, phase 3: CRM side)
- `Company.IsCustomer` (migration `AddCompanyIsCustomer`, applied to the local database on 2026-12-02; existing companies default to false, so tick "Customer" on the ones to sync). Company Edit screen (`GetForEditAsync`/`UpdateCompany`), "Customer" checkbox on Create/Edit.
- `CrmCustomerQuery` implements `ICrmCustomerQuery` (customers only, primary contact = first contact). `CrmEventPublisher` (scoped, in-process, failures logged): `CompanyWon` on create-as-customer or when flipped to customer, `CompanyUpdated` on later edits of a customer. Registered in `Program.cs`.
- Build clean. Not exercised in a browser; no CRM tests. Next: phase 4 (apply both migrations, set `Accounting:DefaultReceivableControlAccountCode`, end-to-end check). Not committed.

### 2026-12-02 (CRM customer sync, phase 2: Accounting side)
- `Party.CrmCompanyId` (soft link, no FK) with `LinkCrm` / `ApplyCrmContact` (contact fields only; never credit limit, terms, TIN/BIN, control account). Unique filtered index per company + kind + CRM company.
- `CustomerPartyService` (`ICustomerPartyService` + `ICrmPartyImportService`), `CustomerPartyMatcher` (Created / Linked by normalized name / AlreadyExisted / NeedsReview when several names match), `AccountingOptions` (`Accounting:DefaultReceivableControlAccountCode`, `DefaultCustomerPaymentTermsDays`), handlers `CompanyWonHandler` / `CompanyUpdatedHandler`.
- UI: Party/CrmImport screen, "Sync from CRM" action, offered only when `ICrmCustomerQuery` is registered. Registered in `Program.cs`.
- Migration `AddPartyCrmCompanyId` generated (applied to the local database on 2026-12-02 to the database). 10 new tests (`CustomerPartyTests`), 238 pass.
- Still open: phase 3 CRM side (implement `ICrmCustomerQuery`, publish the events), phase 4 wiring and end-to-end check; set `Accounting:DefaultReceivableControlAccountCode` in config. Not committed.

### 2026-12-01 (CRM customer sync, phase 1: contracts)
- Contracts only, in `Erp.Core/Contracts` (no module touched): `Crm/CrmCustomerDto`, `Crm/ICrmCustomerQuery` (optional dependency: not registered when CRM is absent), `Crm/CrmIntegrationEvents` (`ICrmIntegrationEvent`, `ICrmIntegrationEventHandler<T>`, `CompanyUpdatedIntegrationEvent`, `CompanyWonIntegrationEvent`), `Accounting/CustomerPartyContracts` (`ICustomerPartyService`, `EnsureCustomerPartyResult`, `EnsurePartyOutcome` Created/Linked/AlreadyExisted/NeedsReview).
- Planned next: phase 2 Accounting side (`Party.CrmCompanyId`, migration, default receivable account setting, service, handlers, optional-CRM UI), phase 3 CRM side, phase 4 wiring and tests. Not committed.

### 2026-11-30 (slice 8: year-end, audit viewer, integration, templates, README)
- **Year-end closing**: `YearEndClosing.Build` (income/expense balances to retained earnings), `FiscalYearService.PreviewClosingAsync/CloseYearAsync`, voucher type `YearEndClosing` (prefix `YC`, only created by the closing process, cannot be reversed). One transaction posts the closing voucher, verifies balance-sheet balances other than retained earnings are unchanged, hard-locks all periods and marks the year closed. Refuses while an earlier year is open, vouchers in the year are unposted, or the last period is hard-locked. New permission `Accounting.Year.Close` (Admin only by default). `LedgerEntry.IsClosing` keeps closing entries out of the income statement.
- **Audit viewer**: `AuditQueryService`, `AuditController`, filters (date, user, entity, action, entity id), paging, detail with before/after JSON, CSV export (formula-safe). Migration adds an `INSTEAD OF UPDATE, DELETE` trigger on `acc.AuditLog`. Hash chain not implemented.
- **Integration**: `Erp.Core/Contracts/Accounting` with events `VoucherPosted`, `VoucherReversed`, `PeriodLocked`, `FiscalYearClosed` (in-process publisher, failures logged not thrown) and `IAccountingIntegrationService.CreateDraftVoucherAsync` (idempotent by `SourceModule` + `SourceKey`, draft only, accounts by code). `Voucher.SourceModule/SourceKey` with a unique filtered index.
- **Seed template**: `ChartTemplates` standard Bangladesh chart, loaded from the Chart of Accounts screen into an empty chart.
- **README** at `Erp.Modules.Accounting/README.md` (architecture, posting flow, closing, integration, tax, audit, assumptions).
- Migration `AddYearEndAndIntegration` (applied to the local database on 2026-12-01, as reported by the user). 22 new tests (`YearEndTests`), 228 pass. Web UI not exercised in a browser.

### 2026-11-30 (slice 7: bank reconciliation)
- Added `BankAccount` (bank, branch, account no., currency, linked to a CoA bank ledger), `BankStatement`/`BankStatementLine` (immutable after import; a statement that does not add up, overlaps another or breaks balance continuity is refused), `BankMatch` (group id per match, so one line can match several entries and vice versa), `Cheque` and `BankReconciliation`.
- Import: `IBankStatementParser` interface with a `CsvBankStatementParser` (Date, Description, Reference/Cheque, Debit/Credit or signed Amount, optional Balance; opening/closing taken from the balance column only when it is consistent). Excel is not implemented, the interface is where it plugs in.
- Matching: `BankMatcher.AutoMatch` (same amount, date window, reference when both sides have one, ambiguous cases skipped), manual match with split/merge that must net to zero, undo (blocked once reconciled). Statement lines with no ledger entry can be turned into a draft Payment/Receipt (bank charges, interest) straight from the workbench; post it and run auto-match.
- Cheques: register issued/received, outstanding, post-dated flag, cleared/bounced (reason required)/cancelled; a matched statement line with the same cheque number and amount clears the cheque automatically.
- Reconciliation statement (GL balance, deposits in transit, outstanding payments, unrecorded bank credits/charges) as of the statement end date; completion needs a zero difference and locks the matches inside the period (`Accounting.Bank.Reconcile` permission). Items that clear after the statement date correctly stay outstanding.
- New permissions `Accounting.Bank.View/Manage/Reconcile`; screens: bank accounts, statements + import, match workbench, reconciliation, cheques; dashboard links.
- Migration `AddBankReconciliation` (tables `acc.BankAccount`, `BankStatement`, `BankStatementLine`, `BankMatch`, `Cheque`, `BankReconciliation`). **Not yet applied**. 33 new tests (`BankTests`), 206 pass. Web UI not exercised in a browser.

### 2026-11-30 (slice 6: tax, first cut)
- Added `TaxCode` (kind OutputVat/InputVat/Ait/Tds/Vds, rate %, effective dates, mapped ledger, rounding rule), `TaxKind`/`TaxRounding` enums, pluggable `ITaxPolicy` (`BangladeshTaxPolicy`: sales take output VAT and AIT, purchases input VAT, TDS and VDS) and `TaxCalculator`.
- Sales, purchase, credit and debit notes: each counter line can carry a VAT code; an optional document-level withholding (AIT/TDS/VDS) is deducted from the whole net amount. Tax lines are real voucher lines (`IsTaxLine`, with the base and rate frozen on the line), posted to the code's ledger, shown in preview, balanced, and mirrored on reversal. VAT sits on the counter side; withholdings sit on the party side and reduce the receivable/payable.
- `TaxService`, `TaxController` and views: tax code list/form (with a "verify with accountant" warning), VAT summary (output vs input, net payable, AIT/TDS/VDS totals, current balance of each tax ledger), tax register with CSV export (generic Mushak-style data, flagged as not an official form). Permissions `Accounting.Tax.View` and `Accounting.Tax.Manage` (granted to Admin and Accountant on next startup).
- Seeder adds placeholder codes VAT-STD 15%, VAT-ZERO 0%, IVAT-STD 15%, unmapped and flagged for verification. AIT/TDS/VDS rates are deliberately **not** seeded: they depend on category and must be set by the accountant.
- Migration `20261130*_AddTaxCodes` (table `acc.TaxCode`, tax columns on `acc.VoucherLine`). **Not yet applied**.
- 25 new tests (`TaxTests`); 173 pass. Web UI not exercised in a browser.
- Tax payment (treasury challan): use a Payment voucher that debits the payable ledger; no dedicated challan voucher yet.

### 2026-11-30 (slice 5 tests)
- Added `PartyTests`, `PartyVoucherRulesTests`, `AllocationTests`: party validation and control-account kind, document/settlement line building, split round-trip, open item status, allocate/release/apply/unapply rules. 148 tests pass.

### 2026-11-30 (slice 5: AR / AP)
- Added `Party` (customer/supplier with control account, terms, credit limit, TIN/BIN), `OpenItem` and `Allocation` entities with EF configuration; `PartyVoucherRules` and `PartyPosting` (open item created on posting, allocations applied on posting, reversal settles open items).
- New voucher types **Sales, Purchase, SalesCreditNote, PurchaseDebitNote**; Receipt/Payment can now settle a customer/supplier with optional allocation to invoices/bills (the rest stays as an advance). Party line carries `PartyId`/`DueDate`; posting validates it hits the party's control account.
- `PartyService` (CRUD, statement, aging buckets with control-account reconciliation, manual allocation of advances/credit notes) and `PartyController` + views (customers/suppliers list and form, statement, aging); voucher `PartyForm`, allocation picker, party block on voucher details; dashboard links.
- Migration `20261130092124_AddPartiesAndOpenItems`. **Not yet applied** to the database. Build verified in Release (the Debug build is blocked while `Erp.Web` is running).
- Not verified end-to-end in a browser and no new tests yet.
- Next: tests for party rules/allocation, then slice 6 (tax).

### 2026-11-26 (slice 4: reports)
- `ReportBuilder` (pure, tested): trial balance (opening, movement, closing; balanced check on all three), income statement (period movement), balance sheet (to a date, current earnings shown separately until year-end closing exists, balanced check), general ledger with running balance. An account's stored opening balance is treated as a ledger line on the day before its opening date, so a report starting on that date shows it as opening.
- `ILedgerRepository` / `LedgerRepository`: per-account sums computed in SQL (`GROUP BY` with conditional sums), entry lists capped at 2,000 rows with a "truncated" notice. `ReportService` on top.
- New permission `Accounting.Report.View` (granted to Admin and Accountant by the seeder at startup); `ReportController` with Trial balance, General ledger, Cash and bank book (with current balance cards), Day book, Income statement, Balance sheet. Report lines link to the ledger and vouchers. Dashboard has a Reports link.
- 17 tests added (103 pass). Checked in the running app against the dev ledger: income 6,000.00, expenses 2,100.00, net profit 3,900.00, cash 2,900.00, bank 1,000.00, trial balance and balance sheet both balanced; the reversed journal nets to zero.
- Gaps: no Excel/PDF export or print layout; no comparative columns; the balance sheet lists accounts under a section heading only (no subtotals per section); reports read the ledger directly (no `AccountBalance` snapshots), which is fine at this size but will need snapshots or indexes for large ledgers; no test against a real database.

### 2026-11-26 (slice 3: Receipt, Payment, Contra)
- `CashVoucherRules` (pure, tested): a cash/bank account plus counter lines is turned into balanced journal lines (Receipt Dr cash/bank; Payment Cr cash/bank; Contra Cr "from", Dr "to"). Guards: cash side must be a cash/bank account; receipt/payment counters must not be cash/bank (use contra); contra accepts only cash/bank on both sides, exactly one destination, source differs from destination.
- `VoucherService.SaveDraftAsync` handles the four types (Sales/Purchase still refused); `GetForEditAsync` turns stored lines back into the entry-form shape; the voucher type cannot change on edit. Workflow, posting and reversal needed no change (type-agnostic).
- Web: new `CashForm.cshtml` (account pickers filtered by rule, running total), "New voucher" menu and type filter on the list, `Create?type=`.
- **Bug fixed in the shared kernel:** `GenericRepository.FirstOrDefaultAsync(predicate)` ignored its predicate. The sequence lookup exposed it (all types shared one counter). Now fixed; no other caller used it.
- 18 tests added (86 pass). Smoke-tested in the running app: receipt, payment and contra posted with RV/PY/CV numbers; all four guard messages shown; edit form round trip.
- No migration needed (no schema change).
- Local dev data: the first three smoke-test vouchers of this slice (ids 4, 5, 6) were posted before the fix and carry numbers `RV/PY/CV-...-00003/4/5`; the journal counter sits at 5. Harmless demo data, but the numbers are out of order.

### 2026-11-26 (slice 2: workflow and posting engine)
- Domain: `Voucher.Submit/Approve/Reject/MarkPosted/MarkReversed/CreateReversal` (maker-checker enforced in `Approve`); new entities `VoucherSequence` (gap-free counter, format `JV-<FiscalYear>-00001`), `LedgerEntry` (append-only), `ApprovalRecord` (history).
- `VoucherService`: submit, approve, reject, preview (errors listed, nothing changed), post, reverse. Posting runs in one transaction: period check (soft-closed needs the reopen permission), account check, number from the sequence, ledger rows, `Account.MarkHasPostings`, audit. A concurrent poster hitting the same sequence is rolled back and told to retry. Permissions are checked in the service too (`IAccountingUserContext.Require`).
- Web: `VoucherController` Submit/Approve/Reject/Preview/Post/Reverse; new `Preview.cshtml`; `Details.cshtml` has role-aware buttons, reject and reverse forms, and a history table.
- Migration `AddVoucherPosting` (tables `acc.VoucherSequence`, `acc.LedgerEntry`, `acc.ApprovalRecord`, new workflow columns on `acc.Voucher`); both voucher migrations applied to the local database.
- 11 workflow tests added; 68 tests pass. Smoke-tested in the running app: create, submit, approve, preview, post (JV number issued), reverse (mirror voucher posted, original marked Reversed).
- Gaps: no concurrency test against a real database; `AccountBalance` snapshots not built (reports will read `LedgerEntry`); posting does not check that the fiscal year is closed (year-end slice); a second user is needed to see the maker-checker block in the UI (the seeded admin has self-approve); only Journal vouchers can be created.

### 2026-11-26 (slice 1)
- Slice 1, voucher core: `Voucher` / `VoucherLine` entities with balance and double-entry invariants, EF configuration, `VoucherRepository`, `IAccountingUnitOfWork` / `UnitOfWork` members, `VoucherService` (search, get, save draft, delete draft), DTOs, `VoucherController` and views (Index, Form, Details), Dashboard link, DI in `Program.cs`. 17 voucher tests added; 57 tests pass in total. *(uncommitted)*
- Added migration `20261126033406_AddVoucherCore` (tables `acc.Voucher`, `acc.VoucherLine`). **Not yet applied** to the database (`dotnet ef database update`). *(uncommitted)*
- Not yet in slice 1 (moved to slice 2): `VoucherSequence` gap-free numbering, `LedgerEntry`, `ApprovalRecord`, submit/approve/post/reverse.

### 2026-11-25
- Created this progress log and added the update rule to CLAUDE.md.
- Added 39 domain unit tests (`AccountTests`, `FiscalYearTests`): account rules, code policy, fiscal year/period rules. 40 tests pass in total. *(uncommitted at time of writing)*
- Built the Accounting web UI: Dashboard, Chart of Accounts (tree, create, edit, move, activate/deactivate, delete, CSV import/export), Fiscal years and periods (create, soft-close, hard-lock, reopen with reason). Commit `cf15470`.
- Added `FiscalYearService`, `WebAccountingUserContext`, `AccountingSeeder` (Admin/Accountant permission claims, five root accounts) and DI registrations in `Program.cs`. Commit `cf15470`.
- Applied migration `20261125034034_AddAccountingModule` (tables `acc.Account`, `acc.AuditLog`, `acc.FiscalYear`, `acc.FiscalPeriod`). Commit `cf15470`.
- Implemented Accounting repositories and the `IAccountingUnitOfWork` members in `UnitOfWork`; fixed the solution build. Commit `cf15470`.

### Earlier (previous session, reconstructed from the code)
- Created the module skeleton: entities (`Account`, `FiscalYear`, `FiscalPeriod`, `AuditLog`), enums, DTOs, mapping extensions, EF configuration, `AccountService`, `AuditService`, `AccountCodePolicy`, `SimpleCsv`, `AccountingPermissions`, repository interfaces, Accounting menu link in `_Layout.cshtml`.
