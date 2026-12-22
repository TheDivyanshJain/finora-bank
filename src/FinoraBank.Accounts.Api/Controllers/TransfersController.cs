using System.ComponentModel.DataAnnotations;
using FinoraBank.Common.Security;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinoraBank.Accounts.Api.Controllers;

public sealed record TransferRequest(
    [Required] Guid? FromAccountId,
    [Required, RegularExpression(@"^\d{12}$", ErrorMessage = "Beneficiary account number must be 12 digits.")] string ToAccountNumber,
    [Required] decimal? Amount,
    [StringLength(100)] string? Description);

public sealed record TransferView(
    Guid Id,
    TransferStatus Status,
    Guid FromAccountId,
    string ToAccountNumber,
    decimal Amount,
    string Description,
    string? FailureReason,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

[ApiController]
[Authorize]
[Route("api/v1/transfers")]
public class TransfersController(TransferService transfers) : ControllerBase
{
    private string UserId => User.GetUserId()!;

    [HttpPost]
    public async Task<ActionResult<TransferView>> Create(
        TransferRequest request,
        [FromHeader(Name = AccountsController.IdempotencyHeader), Required, StringLength(64, MinimumLength = 8)] string idempotencyKey,
        CancellationToken ct)
    {
        var result = await transfers.RequestAsync(
            UserId, request.FromAccountId!.Value, request.ToAccountNumber, request.Amount!.Value,
            request.Description, idempotencyKey.Trim(), ct);

        return result.Status switch
        {
            TransferRequestStatus.Accepted =>
                AcceptedAtAction(nameof(Get), new { id = result.Transfer!.Id }, ToView(result.Transfer)),
            TransferRequestStatus.SourceNotFound => NotFound(),
            TransferRequestStatus.BeneficiaryNotFound => Refuse(
                StatusCodes.Status404NotFound, "Beneficiary account not found", "Check the account number and try again."),
            TransferRequestStatus.SourceNotActive => Refuse(StatusCodes.Status409Conflict, "Account is not active"),
            TransferRequestStatus.InsufficientFunds => Refuse(StatusCodes.Status409Conflict, "Insufficient funds"),
            TransferRequestStatus.DailyLimitExceeded => Refuse(
                StatusCodes.Status409Conflict,
                "Daily transfer limit reached",
                $"You can transfer at most {Money.FromPaise(TransferService.DailyLimitPaise):N0} rupees a day."),
            TransferRequestStatus.SameAccount => Refuse(
                StatusCodes.Status400BadRequest, "Choose a different beneficiary account"),
            _ => Refuse(
                StatusCodes.Status400BadRequest,
                "Invalid amount",
                $"Amount must be above zero, at most {Money.MaxPerTransaction:N0}, with no more than two decimals.")
        };
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TransferView>> Get(Guid id, CancellationToken ct)
    {
        var transfer = await transfers.FindAsync(UserId, id, ct);
        return transfer is null ? NotFound() : ToView(transfer);
    }

    private ObjectResult Refuse(int statusCode, string title, string? detail = null) =>
        Problem(statusCode: statusCode, title: title, detail: detail);

    private static TransferView ToView(Transfer t) => new(
        t.Id, t.Status, t.FromAccountId, Money.Mask(t.ToAccountNumber), Money.FromPaise(t.AmountPaise),
        t.Description, t.FailureReason, t.CreatedAtUtc, t.CompletedAtUtc);
}
