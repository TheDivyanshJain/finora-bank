using System.ComponentModel.DataAnnotations;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Services;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinoraBank.Accounts.Api.Controllers;

public sealed record OpenAccountRequest([Required] AccountType? Type);

public sealed record DepositRequest([Required] decimal? Amount, [StringLength(200)] string? Description);

public sealed record AccountSummary(
    Guid Id, string AccountNumber, AccountType Type, AccountStatus Status, decimal Balance, string Currency);

public sealed record AccountDetail(
    Guid Id, string AccountNumber, AccountType Type, AccountStatus Status, decimal Balance, string Currency, DateTime CreatedAtUtc);

public sealed record StatementLine(
    long Id, EntryType Type, decimal Amount, decimal BalanceAfter, string Description, string Reference, DateTime CreatedAtUtc);

public sealed record StatementPage(IReadOnlyList<StatementLine> Items, int Page, int PageSize, int TotalCount, int TotalPages);

[ApiController]
[Authorize]
[Route("api/v1/accounts")]
public class AccountsController(AccountService accounts) : ControllerBase
{
    public const string IdempotencyHeader = "Idempotency-Key";

    private string UserId => User.GetUserId()!;

    [HttpGet]
    public async Task<IReadOnlyList<AccountSummary>> List(CancellationToken ct) =>
        (await accounts.ListAsync(UserId, ct))
            .Select(a => new AccountSummary(
                a.Id, Money.Mask(a.AccountNumber), a.Type, a.Status, Money.FromPaise(a.BalancePaise), a.Currency))
            .ToList();

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AccountDetail>> Get(Guid id, CancellationToken ct)
    {
        var account = await accounts.FindAsync(UserId, id, ct);
        return account is null ? NotFound() : ToDetail(account);
    }

    [HttpPost]
    public async Task<ActionResult<AccountDetail>> Open(OpenAccountRequest request, CancellationToken ct)
    {
        var account = await accounts.OpenAsync(UserId, request.Type!.Value, ct);
        if (account is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Account limit reached",
                detail: $"A customer can hold at most {AccountService.MaxAccountsPerCustomer} accounts.");
        }

        return CreatedAtAction(nameof(Get), new { id = account.Id }, ToDetail(account));
    }

    [HttpPost("{id:guid}/deposits")]
    public async Task<ActionResult<StatementLine>> Deposit(
        Guid id,
        DepositRequest request,
        [FromHeader(Name = IdempotencyHeader), StringLength(64)] string? idempotencyKey,
        CancellationToken ct)
    {
        var reference = string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey.Trim();
        var result = await accounts.DepositAsync(UserId, id, request.Amount!.Value, request.Description, reference, ct);

        return result.Status switch
        {
            DepositStatus.Completed => ToLine(result.Entry!),
            DepositStatus.AccountNotFound => NotFound(),
            DepositStatus.AccountNotActive => Problem(
                statusCode: StatusCodes.Status409Conflict, title: "Account is not active"),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid amount",
                detail: $"Amount must be above zero, at most {Money.MaxPerTransaction:N0}, with no more than two decimals.")
        };
    }

    [HttpGet("{id:guid}/transactions")]
    public async Task<ActionResult<StatementPage>> Statement(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = AccountService.DefaultPageSize,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        CancellationToken ct = default)
    {
        var result = await accounts.GetStatementAsync(UserId, id, page, pageSize, fromUtc, toUtc, ct);
        if (result is null)
        {
            return NotFound();
        }

        return new StatementPage(
            result.Items.Select(ToLine).ToList(), result.PageNumber, result.PageSize, result.TotalCount, result.TotalPages);
    }

    private static AccountDetail ToDetail(Account a) => new(
        a.Id, a.AccountNumber, a.Type, a.Status, Money.FromPaise(a.BalancePaise), a.Currency, a.CreatedAtUtc);

    private static StatementLine ToLine(LedgerEntry e) => new(
        e.Id, e.Type, Money.FromPaise(e.AmountPaise), Money.FromPaise(e.BalanceAfterPaise), e.Description, e.Reference, e.CreatedAtUtc);
}
