# Construction: user guide

How to keep a building site's accounts in the ERP: materials bought and used, site expenses, contractors and staff
salaries, each against a project. Everything is under **Construction** in the sidebar, except material purchases and
issues, which are under **Purchase & Inventory**.

## The idea in one paragraph

Every entry belongs to a **project** (a site). Materials go into the project's **site store** when bought and become a
cost only when **issued** for use, so you always know what was bought, what was used and what is left. Every entry starts
as a **draft**; **posting** it makes it final and sends a draft journal to Accounting with the project code as the
**cost center**, so Accounting's ledgers and reports can be filtered by project. The journal is then approved and posted
in Accounting as usual.

## Who does what (standard roles)

| Role | Can do |
|---|---|
| **Site Incharge** | Writes the **material register** (what the site received) and sees nothing else in the system: no prices, stock, expenses or other modules. |
| **Site Engineer** | Enter drafts: site expenses, contractor bills and payments, salary sheets and advances, material issues and site purchases. Sees projects and stock. Cannot post. |
| **Project Manager** | Everything the engineer does, plus: create and edit projects, construction setup, and post all of the above. Holds Accounting's *Voucher.Create*, which posting needs. |
| **Accountant / Finance Manager** | Approve and post the draft journals in Accounting; pay suppliers. |

An administrator can give these roles to users under user management, or change what a role holds.

## Once, when starting

1. **Accounts.** The seeder adds a *Project Costs* group (Material Consumed, Labour Wages, Labour Tips and Bakshish,
   Contractor Charges, Site Staff Salary, Site Food and Water, Transport and Carrying, Site Utilities, Miscellaneous Site
   Expenses), *Staff Advances* and *Contractor Payable*. Check them in Accounting's chart of accounts.
2. **Purchase & Inventory posting settings.** Set the consumption account to *Material Consumed* (so material used is a
   project cost) and the non-stock account to a project cost account.
3. **Construction > Settings.** Check the contractor cost and payable accounts and the salary and staff advance accounts.
4. **Construction > Expense heads.** The seeder adds the usual heads (labour payment, labour tips, tea and snacks, drinking
   water, transport, utilities, small items, miscellaneous). Add your own; each head points at an expense account.
5. **Materials.** Cement (bag), sand and stone chips (CFT), bricks (pcs), rod (ton), wire (coil) and others are seeded.
   Add more under Purchase & Inventory > Products. Keep one unit per material: always buy and issue cement in bags.

## For each new site

**Construction > Projects > New.** Code (for example `P1`; it becomes the cost center), name, address, client, dates and
budget. Saving creates the project's site store.

## Day to day

| What happened | Where to enter it |
|---|---|
| Materials arrived at the site | The site incharge writes it in Construction > **Material register**, one register per delivery. See *Material register* below. |
| Bought materials from a supplier, or from a shop for cash | Purchase & Inventory > **Direct purchases**. Choose the project; the store fills in. With no supplier, write the shop's name. Enter trucks, vehicle number and challan if you have them (for example 3 trucks = 1,200 CFT of sand). |
| A big order through a purchase order | The normal PO and goods receipt, received into the project's site store. |
| Materials taken from the store for work | Purchase & Inventory > **Issues**. Choose the project and write the work area (for example "3rd floor slab"). It is valued at the average cost. |
| Labour payment, tips, tea, water, transport, small items | Construction > **Site expenses**. One entry can have several lines, each with a head and who was paid. |
| A contractor's job | Construction > **Contractors**, then a **work order** (project, job, agreed amount). |
| A contractor's running bill, or a payment to them | Construction > **Contractor entries**: a bill, or a payment (an advance before any bill is allowed). Only bills count as project cost. |
| Paying a contractor a little every few days for work done | Open the work order > **Bill and pay** (or tick **Bill and pay together** on a new payment): a bill and a payment of the same amount are posted at once, so it shows as project cost. Needs the post permission. |
| Money given to staff in advance | Construction > **Staff advances**. |

After entering, the Project Manager opens the draft and **posts** it.

## Material register

1. **On site:** Construction > **Material register** > **New register**. Date, project, supplier, challan and vehicle number, then each
   material with its quantity and unit. Choose from the list, or type a tool or item that is not in it. **Save and write another**
   keeps the date and project for the next delivery. A register can be edited or cancelled until the office has entered it.
2. **Checking:** the **Registers** tab lists them by date. The **Materials received** tab lists every material date by date with the
   total of each. Both filter by dates, project, status and search.
3. **In the office:** filter by **Not entered yet**, enter the goods in Purchase & Inventory (goods receipt or direct purchase) as
   usual, then open the register and click **Mark as entered** with the document number. The register itself does not change stock.

To give someone this section only: Administration > Users, and give the login the role **Site Incharge** and no other role with permissions.

## Every month

**Construction > Salary sheets > New**, choose the project and month. The lines are copied from the last sheet; change what
is different. The *advance cut* is filled in with what each person owes (up to their salary), and anyone who owes an
advance taken on this project but is not on the last sheet is added: give them a salary, or empty the row. Change a cut
if less is to be recovered this month; the sheet shows each person's outstanding advance, and posting
refuses a cut larger than what is outstanding (the form shows what is still due as you type the cut). Post the sheet on
payment day. The sheet's page (and its print) shows for each person the monthly salary, the advance taken this month, the
advance owed, the advance cut, other cuts, the net paid and the **advance still due** after the cut.

## Mistakes

- **A draft:** edit it, or cancel it.
- **A posted entry:** *reverse* it, giving a reason, then enter it again. Reversing is allowed only while Accounting holds no
  live journal for it: if the journal is already posted, reverse it in Accounting first.
  For a site expense, **Copy to new expense** opens the new entry already filled in: change the wrong item and post it.

## Reports (Construction > Reports)

All of them can be filtered by project and dates, and printed.

- **Project cost:** every project's materials used, items bought that are not stocked, site expenses, contractor bills and
  salaries, the total against the budget, what is still in the store and what is owed to contractors. Click a
  project's contractor amount to see its bills. The project's own
  page shows the same as "Cost so far".
- **Project spending:** everything spent on one project, with materials counted in full when **ordered** (used, in the
  store or still to come): each product's total quantity and amount from the project's approved purchase orders and direct
  purchases (click **every purchase** to open a page with each one, and how much of an order is received),
  items not stocked, site expenses by head (labour payment, internet bill, ...), contractor
  bills by contractor (click **details** for a page with each work order's agreed, billed, paid and owed amounts, and every
  bill and payment), and **Staff: Paid** (one total: net salaries plus advances given), with the **total spent** against the
  budget. Staff count as paid: an advance when it is given and a salary net of its advance cut, so an advance is counted
  once. Click **details** beside it for a page with each person's salary, advances, cuts, total paid and advance still due, and every staff payment (salary
  lines and advances) by date. The project's page shows it as "Total spent". A bill entered directly in Accounting is not included.
- **Cost by month:** each kind of cost per month, with site expenses split by head.
- **Material purchases:** per material, how much was bought (with trucks), for how much, and the average, lowest and
  highest rate, from suppliers and from shops. Tick "Show every line" to see each purchase.
- **Material used:** per material, how much was used and its value, beside how much was bought.
- **Site store balance:** opening + received − used ± adjustments = what is left, with its value.
- **Supplier dues:** in Accounting (supplier aging and statements); the reports page links to it.
- **A contractor's statement:** on the contractor's page.

Only posted entries count in the reports. Materials in the store are not a cost until they are issued.

## Not covered yet

Partial salary payment, retention or tax deducted from contractor bills, attendance-based labour, supplier dues per
project, and export to Excel. See *Known gaps* in `Erp.Modules.Construction-Progress.md`.
