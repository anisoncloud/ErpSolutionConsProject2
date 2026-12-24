using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Repositories;
using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    /// <summary>
    /// Expense heads (kind of site cost → Accounting expense account) and site expenses. Posting an expense sends a draft journal
    /// to Accounting at once (source "Construction", key "EXP:{id}"): Dr each head's account with the project code as cost center,
    /// Cr the cash or bank account. Without Accounting (no gateway) expenses still post, and can be sent later.
    /// </summary>
    public interface ISiteExpenseService
    {
        Task<List<ExpenseHeadDto>> ListHeadsAsync(bool includeInactive = false);
        Task<ExpenseHeadDto?> GetHeadAsync(int id);
        Task<int> SaveHeadAsync(ExpenseHeadDto dto);
        /// <summary>The accounts a head can go to (ordinary accounts, not cash, bank or control).</summary>
        Task<IReadOnlyList<PostingAccountDto>> ListExpenseAccountsAsync();

        Task<List<SiteExpenseListItemDto>> ListAsync(int? projectId = null, SiteExpenseStatus? status = null, DateTime? from = null,
            DateTime? to = null, string? term = null);
        Task<SiteExpenseDetailsDto?> GetAsync(int id);
        Task<SiteExpenseEditDto?> GetForEditAsync(int id);
        /// <summary>A new, unsaved expense filled in from an existing one of any status, e.g. to enter a reversed one again corrected.</summary>
        Task<SiteExpenseEditDto?> GetCopyAsync(int id);
        Task<SiteExpenseFormOptions> FormOptionsAsync(int? keepProjectId = null);
        Task<int> SaveAsync(SiteExpenseEditDto dto);
        Task PostAsync(int id);
        /// <summary>Sends the journal of a posted expense that has none in Accounting (e.g. its draft was deleted there).</summary>
        Task SendToAccountingAsync(int id);
        Task CancelAsync(int id, string reason);
        /// <summary>Allowed once Accounting holds no live voucher for it (none, or reversed there).</summary>
        Task ReverseAsync(int id, string reason);
    }

    public class SiteExpenseService : ISiteExpenseService
    {
        public const string Module = ConstructionPosting.Module;
        public static string Key(int id) => $"EXP:{id}";

        private readonly IConstructionUnitOfWork _uow;
        private readonly IConstructionUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;

        public SiteExpenseService(IConstructionUnitOfWork uow, IConstructionUserContext user, IPurchaseAccountingGateway? accounting = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new ConstructionDomainException("You do not have permission to do this.");
        }

        private Task<T> InTransactionAsync<T>(Func<Task<T>> operation) => ConstructionPosting.InTransactionAsync(_uow, operation);

        // ================================================================== heads

        public async Task<IReadOnlyList<PostingAccountDto>> ListExpenseAccountsAsync() =>
            _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListPostingAccountsAsync();

        public async Task<List<ExpenseHeadDto>> ListHeadsAsync(bool includeInactive = false)
        {
            var q = _uow.ExpenseHeads.Query().AsNoTracking().Where(h => !h.IsDeleted);
            if (!includeInactive) q = q.Where(h => h.IsActive);
            var heads = await q.OrderBy(h => h.Name).Select(h => new ExpenseHeadDto
            {
                Id = h.Id, Name = h.Name, AccountCode = h.AccountCode, Description = h.Description, IsActive = h.IsActive
            }).ToListAsync();
            var names = (await ListExpenseAccountsAsync()).ToDictionary(a => a.Code, a => a.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var h in heads) h.AccountName = names.GetValueOrDefault(h.AccountCode);
            return heads;
        }

        public async Task<ExpenseHeadDto?> GetHeadAsync(int id) => (await ListHeadsAsync(includeInactive: true)).FirstOrDefault(h => h.Id == id);

        public async Task<int> SaveHeadAsync(ExpenseHeadDto dto)
        {
            Require(ConstructionPermissions.SetupManage);
            var by = _user.UserName;
            var name = (dto.Name ?? "").Trim();
            if (await _uow.ExpenseHeads.ExistsAsync(h => h.Id != dto.Id && !h.IsDeleted && h.Name == name))
                throw new ConstructionDomainException($"There is already an expense head named {name}.");
            var code = (dto.AccountCode ?? "").Trim();
            if (_accounting is not null && code.Length > 0)
            {
                var account = (await _accounting.ListPostingAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, code, StringComparison.OrdinalIgnoreCase))
                              ?? throw new ConstructionDomainException($"Account {code} cannot take postings (choose an active expense account, not a group, cash, bank or control account).");
                code = account.Code;
            }

            ExpenseHead head;
            if (dto.Id == 0)
            {
                head = ExpenseHead.Create(name, code, dto.Description, by);
                if (!dto.IsActive) head.Update(name, code, dto.Description, false, by);
                await _uow.ExpenseHeads.AddAsync(head);
            }
            else
            {
                head = await _uow.ExpenseHeads.Query().FirstOrDefaultAsync(h => h.Id == dto.Id && !h.IsDeleted)
                       ?? throw new ConstructionDomainException("The expense head was not found.");
                head.Update(name, code, dto.Description, dto.IsActive, by);
            }
            await _uow.SaveChangesAsync();
            return head.Id;
        }

        // ================================================================== expenses

        private async Task<Dictionary<int, ProjectLookupDto>> ProjectsAsync() =>
            (await _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted).ToListAsync())
            .ToDictionary(p => p.Id, p => new ProjectLookupDto(p.Id, p.Code, p.Name, p.WarehouseId, p.Status.ToString(), p.IsActive));

        private static string Label(Dictionary<int, ProjectLookupDto> projects, int id) =>
            projects.TryGetValue(id, out var p) ? $"{p.Code} - {p.Name}" : $"Project #{id}";

        private async Task<SiteExpense> LoadAsync(int id) =>
            await _uow.SiteExpenses.Query().Include(e => e.Lines).FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted)
            ?? throw new ConstructionDomainException("The site expense was not found.");

        private Task<string> NextNumberAsync(DateTime today, string? by) => ConstructionPosting.NextNumberAsync(_uow, "EXP", today, by);

        public async Task<List<SiteExpenseListItemDto>> ListAsync(int? projectId = null, SiteExpenseStatus? status = null, DateTime? from = null,
            DateTime? to = null, string? term = null)
        {
            var q = _uow.SiteExpenses.Query().AsNoTracking().Include(e => e.Lines).Where(e => !e.IsDeleted);
            if (projectId is int pid) q = q.Where(e => e.ProjectId == pid);
            if (status is SiteExpenseStatus s) q = q.Where(e => e.Status == s);
            if (from is DateTime f) q = q.Where(e => e.ExpenseDate >= f.Date);
            if (to is DateTime t) q = q.Where(e => e.ExpenseDate <= t.Date);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var x = term.Trim();
                q = q.Where(e => e.Number.Contains(x) || (e.Notes != null && e.Notes.Contains(x))
                                 || e.Lines.Any(l => (l.PaidTo != null && l.PaidTo.Contains(x)) || (l.Description != null && l.Description.Contains(x))));
            }
            var rows = await q.OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id).Take(500).ToListAsync();
            var projects = await ProjectsAsync();
            var heads = await _uow.ExpenseHeads.Query().AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name);
            return rows.Select(e => new SiteExpenseListItemDto
            {
                Id = e.Id, Number = e.Number, ExpenseDate = e.ExpenseDate, ProjectId = e.ProjectId, ProjectLabel = Label(projects, e.ProjectId),
                Total = e.Total, Status = e.Status,
                Heads = string.Join(", ", e.Lines.OrderBy(l => l.LineNo).Select(l => heads.GetValueOrDefault(l.ExpenseHeadId) ?? "?").Distinct())
            }).ToList();
        }

        public async Task<SiteExpenseDetailsDto?> GetAsync(int id)
        {
            var e = await _uow.SiteExpenses.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (e is null) return null;
            var heads = await _uow.ExpenseHeads.Query().AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name);
            var dto = new SiteExpenseDetailsDto
            {
                Id = e.Id, Number = e.Number, ExpenseDate = e.ExpenseDate, ProjectId = e.ProjectId, ProjectLabel = Label(await ProjectsAsync(), e.ProjectId),
                PaymentAccountCode = e.PaymentAccountCode, Notes = e.Notes, Status = e.Status, Total = e.Total, CreatedBy = e.CreatedBy,
                PostedBy = e.PostedBy, PostedAt = e.PostedAt, CancelReason = e.CancelReason, ReversalReason = e.ReversalReason,
                AccountingConnected = _accounting is not null,
                Lines = e.Lines.OrderBy(l => l.LineNo).Select(l => new SiteExpenseLineEditDto
                {
                    ExpenseHeadId = l.ExpenseHeadId, HeadName = heads.GetValueOrDefault(l.ExpenseHeadId) ?? "?", PaidTo = l.PaidTo,
                    Description = l.Description, Quantity = l.Quantity, Unit = l.Unit, Amount = l.Amount
                }).ToList()
            };
            if (_accounting is not null)
            {
                dto.PaymentAccountName = (await _accounting.ListCashAccountsAsync())
                    .FirstOrDefault(a => string.Equals(a.Code, e.PaymentAccountCode, StringComparison.OrdinalIgnoreCase))?.Name;
                if (e.Status is SiteExpenseStatus.Posted or SiteExpenseStatus.Reversed
                    && (await _accounting.FindAsync(Module, new[] { Key(e.Id) })).TryGetValue(Key(e.Id), out var v))
                {
                    dto.VoucherId = v.VoucherId;
                    dto.VoucherNo = v.VoucherNo;
                    dto.VoucherStatus = v.Status;
                }
            }
            return dto;
        }

        public async Task<SiteExpenseEditDto?> GetForEditAsync(int id)
        {
            var e = await _uow.SiteExpenses.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return e is null || e.Status != SiteExpenseStatus.Draft ? null : ToEdit(e);
        }

        public async Task<SiteExpenseEditDto?> GetCopyAsync(int id)
        {
            var e = await _uow.SiteExpenses.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (e is null) return null;
            var copy = ToEdit(e);
            copy.Id = 0;
            copy.Number = null;
            return copy;
        }

        private static SiteExpenseEditDto ToEdit(SiteExpense e) => new()
        {
            Id = e.Id, Number = e.Number, ExpenseDate = e.ExpenseDate, ProjectId = e.ProjectId, PaymentAccountCode = e.PaymentAccountCode, Notes = e.Notes,
            Lines = e.Lines.OrderBy(l => l.LineNo).Select(l => new SiteExpenseLineEditDto
            {
                ExpenseHeadId = l.ExpenseHeadId, PaidTo = l.PaidTo, Description = l.Description, Quantity = l.Quantity, Unit = l.Unit, Amount = l.Amount
            }).ToList()
        };

        public async Task<SiteExpenseFormOptions> FormOptionsAsync(int? keepProjectId = null)
        {
            var projects = (await ProjectsAsync()).Values
                .Where(p => (p.IsActive && p.Status != nameof(ProjectStatus.Completed)) || p.Id == keepProjectId)
                .OrderBy(p => p.Code).ToList();
            return new SiteExpenseFormOptions
            {
                Projects = projects,
                Heads = await ListHeadsAsync(),
                CashAccounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync()
            };
        }

        public async Task<int> SaveAsync(SiteExpenseEditDto dto)
        {
            Require(ConstructionPermissions.ExpenseManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var saved = dto.Id == 0 ? null : await _uow.SiteExpenses.Query().AsNoTracking().Include(e => e.Lines).FirstOrDefaultAsync(e => e.Id == dto.Id && !e.IsDeleted);

            var project = dto.ProjectId <= 0 ? null : await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(p => p.Id == dto.ProjectId && !p.IsDeleted);
            if (dto.ProjectId > 0 && project is null) throw new ConstructionDomainException("The project was not found.");
            if (project is not null && !project.IsOpen && saved?.ProjectId != project.Id)
                throw new ConstructionDomainException($"Project {project.Code} is closed for new expenses.");

            var lines = dto.Lines.Where(l => l.ExpenseHeadId != 0 || l.Amount != 0)
                .Select(l => new SiteExpenseLineInput(l.ExpenseHeadId, l.Amount, l.PaidTo, l.Description, l.Quantity, l.Unit)).ToList();
            var headIds = lines.Select(l => l.ExpenseHeadId).Distinct().ToList();
            var heads = await _uow.ExpenseHeads.Query().AsNoTracking().Where(h => headIds.Contains(h.Id) && !h.IsDeleted).ToDictionaryAsync(h => h.Id);
            var keptHeads = saved?.Lines.Select(l => l.ExpenseHeadId).ToHashSet() ?? new HashSet<int>();
            foreach (var id in headIds.Where(i => i > 0))
            {
                if (!heads.TryGetValue(id, out var h)) throw new ConstructionDomainException("An expense head on the expense was not found.");
                if (!h.IsActive && !keptHeads.Contains(id)) throw new ConstructionDomainException($"The expense head {h.Name} is not in use any more.");
            }

            var payFrom = (dto.PaymentAccountCode ?? "").Trim();
            if (_accounting is not null && payFrom.Length > 0)
                payFrom = (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, payFrom, StringComparison.OrdinalIgnoreCase))?.Code
                          ?? throw new ConstructionDomainException($"Account {payFrom} is not an active cash or bank account.");

            return await InTransactionAsync(async () =>
            {
                SiteExpense expense;
                if (dto.Id == 0)
                {
                    expense = SiteExpense.Create(await NextNumberAsync(today, by), dto.ExpenseDate, dto.ProjectId, payFrom, dto.Notes, today, by);
                    await _uow.SiteExpenses.AddAsync(expense);
                }
                else
                {
                    expense = await LoadAsync(dto.Id);
                    expense.SetHeader(dto.ExpenseDate, dto.ProjectId, payFrom, dto.Notes, today, by);
                }
                expense.SetLines(lines, by);
                await _uow.SaveChangesAsync();
                return expense.Id;
            });
        }

        public async Task PostAsync(int id)
        {
            Require(ConstructionPermissions.ExpensePost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var expense = await LoadAsync(id);
                expense.MarkPosted(by, DateTime.UtcNow);
                await _uow.SaveChangesAsync();
                await SendAsync(expense);   // a refusal by Accounting undoes the posting
                return expense.Id;
            });
        }

        public async Task SendToAccountingAsync(int id)
        {
            Require(ConstructionPermissions.ExpensePost);
            if (_accounting is null) throw new ConstructionDomainException("Accounting is not available.");
            var expense = await LoadAsync(id);
            if (expense.Status != SiteExpenseStatus.Posted) throw new ConstructionDomainException("Only a posted expense is sent to Accounting.");
            await SendAsync(expense);
        }

        /// <summary>The journal: one debit per expense account (with the project code), one credit to the cash or bank account.</summary>
        public static SystemVoucherRequest BuildJournal(SiteExpense expense, string projectCode, IReadOnlyDictionary<int, ExpenseHead> heads)
        {
            var debits = expense.Lines
                .GroupBy(l => heads[l.ExpenseHeadId].AccountCode.ToUpperInvariant())
                .Select(g => new SystemVoucherLine(heads[g.First().ExpenseHeadId].AccountCode, g.Sum(l => l.Amount), 0,
                    Narrate(string.Join(", ", g.Select(l => heads[l.ExpenseHeadId].Name).Distinct())
                        + (g.Any(l => l.PaidTo != null) ? " - " + string.Join(", ", g.Where(l => l.PaidTo != null).Select(l => l.PaidTo).Distinct()) : "")),
                    projectCode))
                .ToList();
            debits.Add(new SystemVoucherLine(expense.PaymentAccountCode, 0, expense.Total, $"Paid for site {projectCode}"));
            return new SystemVoucherRequest(Module, Key(expense.Id), expense.ExpenseDate, expense.Number,
                Narrate($"Site expense {expense.Number}, project {projectCode}" + (expense.Notes is null ? "" : $": {expense.Notes}")), debits);
        }

        private static string Narrate(string text) => ConstructionPosting.Narrate(text);

        private async Task SendAsync(SiteExpense expense)
        {
            if (_accounting is null) return;
            var project = await _uow.Projects.Query().AsNoTracking().FirstAsync(p => p.Id == expense.ProjectId);
            var ids = expense.Lines.Select(l => l.ExpenseHeadId).Distinct().ToList();
            var heads = await _uow.ExpenseHeads.Query().AsNoTracking().Where(h => ids.Contains(h.Id)).ToDictionaryAsync(h => h.Id);
            foreach (var h in heads.Values.Where(h => string.IsNullOrWhiteSpace(h.AccountCode)))
                throw new ConstructionDomainException($"The expense head {h.Name} has no account. Set it under expense heads.");
            await ConstructionPosting.SendAsync(_accounting, BuildJournal(expense, project.Code, heads));
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(ConstructionPermissions.ExpenseManage);
            var expense = await LoadAsync(id);
            expense.Cancel(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }

        public async Task ReverseAsync(int id, string reason)
        {
            Require(ConstructionPermissions.ExpensePost);
            await ConstructionPosting.RequireNoLiveVoucherAsync(_accounting, Key(id), "expense");
            var expense = await LoadAsync(id);
            expense.MarkReversed(reason, _user.UserName);
            await InTransactionAsync(async () => { await _uow.SaveChangesAsync(); return id; });
        }
    }
}
