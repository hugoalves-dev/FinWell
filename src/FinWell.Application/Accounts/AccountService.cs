using FinWell.Application.Abstractions;
using FinWell.Application.Audit;
using FinWell.Application.Common;
using FinWell.Application.Ledger;
using FinWell.Application.Model;
using FinWell.Domain.Ledger;
using Microsoft.EntityFrameworkCore;

namespace FinWell.Application.Accounts;

public sealed record CreateAccountRequest(
    string Name,
    AccountKind Kind,
    string? Institution = null,
    LiquidityScope? Liquidity = null,
    long OpeningBalanceCents = 0,
    DateOnly? OpeningDate = null);

/// <summary>BalanceCents is signed from the owner's perspective: assets positive, debts negative.</summary>
public sealed record AccountDto(
    Guid Id, string Name, AccountKind Kind, string? Institution, LiquidityScope Liquidity,
    bool Archived, long BalanceCents, string Currency, DateOnly AsOf);

public sealed record AccountBalanceDto(Guid AccountId, DateOnly AsOf, long BalanceCents, string Currency);

/// <summary>Real cash = all cash accounts; free cash = only accounts with free liquidity.</summary>
public sealed record CashPositionDto(DateOnly AsOf, long RealCashCents, long FreeCashCents, long RestrictedCashCents);

public sealed class AccountService(IFinWellDb db, LedgerService ledger, AuditService audit, IClock clock)
{
    public static LedgerAccountType LedgerTypeFor(AccountKind kind) => kind switch
    {
        AccountKind.CreditCard or AccountKind.Loan or AccountKind.OtherLiability => LedgerAccountType.Liability,
        _ => LedgerAccountType.Asset,
    };

    /// <summary>Adds the account and its ledger account to the unit of work, without saving.</summary>
    public async Task<Account> AddAsync(CreateAccountRequest req, CancellationToken ct = default)
    {
        var name = Guard.Text(req.Name, "Nome", 120);
        var ledgerAccount = new LedgerAccount { Name = name, Type = LedgerTypeFor(req.Kind) };
        var account = new Account
        {
            Name = name,
            Kind = req.Kind,
            Institution = req.Institution?.Trim(),
            Liquidity = req.Liquidity ?? (req.Kind == AccountKind.Benefit ? LiquidityScope.Restricted : LiquidityScope.Free),
            LedgerAccountId = ledgerAccount.Id,
        };
        db.LedgerAccounts.Add(ledgerAccount);
        db.Accounts.Add(account);

        if (req.OpeningBalanceCents != 0)
        {
            Domain.Money.MoneyCents.Ensure(req.OpeningBalanceCents);
            var date = req.OpeningDate ?? clock.Today;
            var opening = await ledger.SystemAccountAsync(SystemAccounts.Opening, ct);
            var entry = ledger.Post(date, $"Saldo inicial — {name}", EntrySource.Manual,
            [
                new JournalLine(ledgerAccount.Id, req.OpeningBalanceCents),
                new JournalLine(opening.Id, -req.OpeningBalanceCents),
            ]);
            db.Transactions.Add(new Transaction
            {
                Kind = TransactionKind.OpeningBalance,
                Status = TransactionStatus.Posted,
                OccurredOn = date,
                PostedOn = date,
                CompetenceMonth = Guard.FirstOfMonth(date),
                Description = "Saldo inicial",
                AccountId = account.Id,
                AmountCents = req.OpeningBalanceCents,
                JournalEntryId = entry.Id,
                Source = EntrySource.Manual,
            });
        }
        audit.Record("account.create", nameof(Account), account.Id, new { account.Name, account.Kind });
        return account;
    }

    public async Task<AccountDto> CreateAsync(CreateAccountRequest req, CancellationToken ct = default)
    {
        if (req.Kind is AccountKind.CreditCard or AccountKind.Loan)
            throw AppException.Invalid("Cartões e financiamentos são criados em suas próprias telas.");
        var account = await AddAsync(req, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(account.Id, clock.Today, ct);
    }

    public async Task<AccountDto> GetAsync(Guid id, DateOnly asOf, CancellationToken ct = default)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw AppException.NotFound("Conta");
        var balance = await ledger.BalanceAsync(account.LedgerAccountId, asOf, ct);
        return ToDto(account, balance, asOf);
    }

    public async Task<IReadOnlyList<AccountDto>> ListAsync(DateOnly asOf, bool includeArchived, CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => includeArchived || !a.Archived)
            .OrderBy(a => a.Kind).ThenBy(a => a.Name)
            .ToListAsync(ct);
        var balances = await ledger.BalancesAsync(accounts.Select(a => a.LedgerAccountId).ToList(), asOf, ct);
        return accounts.Select(a => ToDto(a, balances[a.LedgerAccountId], asOf)).ToList();
    }

    public async Task<AccountBalanceDto> BalanceAsync(Guid id, DateOnly asOf, CancellationToken ct = default)
    {
        var dto = await GetAsync(id, asOf, ct);
        return new AccountBalanceDto(id, asOf, dto.BalanceCents, "BRL");
    }

    public async Task<CashPositionDto> CashPositionAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var cash = await CashAccountsAsync(ct);
        var balances = await ledger.BalancesAsync(cash.Select(a => a.LedgerAccountId).ToList(), asOf, ct);
        long real = 0, free = 0;
        foreach (var a in cash)
        {
            var b = balances[a.LedgerAccountId];
            real += b;
            if (a.Liquidity == LiquidityScope.Free) free += b;
        }
        return new CashPositionDto(asOf, real, free, real - free);
    }

    public Task<List<Account>> CashAccountsAsync(CancellationToken ct = default) =>
        db.Accounts.AsNoTracking()
            .Where(a => a.Kind == AccountKind.Checking || a.Kind == AccountKind.Savings || a.Kind == AccountKind.Wallet || a.Kind == AccountKind.Benefit)
            .ToListAsync(ct);

    public async Task<AccountDto> ArchiveAsync(Guid id, bool archived, CancellationToken ct = default)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw AppException.NotFound("Conta");
        account.Archived = archived;
        audit.Record(archived ? "account.archive" : "account.unarchive", nameof(Account), id);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, clock.Today, ct);
    }

    public async Task<Account> RequireAsync(Guid id, CancellationToken ct = default) =>
        await db.Accounts.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw AppException.NotFound("Conta");

    private static AccountDto ToDto(Account a, long balance, DateOnly asOf) =>
        new(a.Id, a.Name, a.Kind, a.Institution, a.Liquidity, a.Archived, balance, "BRL", asOf);
}
