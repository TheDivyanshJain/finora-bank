using FinoraBank.Admin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinoraBank.Admin.Controllers;

public sealed record CustomerList(Paged<Customer> Customers, string? Search);

public sealed record CustomerDetail(Customer Customer, List<CustomerAccount> Accounts);

public sealed record AuditPage(Paged<AuditRow> SignIns, List<AuditRow> Money, string? SubjectId);

[Authorize(Roles = "Admin,Teller")]
public class CustomersController(AuthApiClient auth, AccountsApiClient accounts) : Controller
{
    public async Task<IActionResult> Index(string? search, int page = 1) =>
        View(new CustomerList(await auth.CustomersAsync(search, page), search));

    public async Task<IActionResult> Details(string id) =>
        View(new CustomerDetail(await auth.CustomerAsync(id), await accounts.AccountsAsync(id)));

    public async Task<IActionResult> Audit(string? subjectId, int page = 1) =>
        View(new AuditPage(await auth.AuditAsync(subjectId, page), await accounts.AuditAsync(subjectId), subjectId));

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Unlock(string id)
    {
        await RunAsync(() => auth.UnlockAsync(id), "Customer unlocked.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetStatus(string id, Guid accountId, string status, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            TempData["Error"] = "Give a reason for the change.";
        }
        else
        {
            await RunAsync(() => accounts.SetStatusAsync(accountId, status, reason), "Account updated.");
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task RunAsync(Func<Task> action, string success)
    {
        try
        {
            await action();
            TempData["Message"] = success;
        }
        catch (ApiException ex) when (ex.Status != System.Net.HttpStatusCode.Unauthorized)
        {
            TempData["Error"] = ex.Message;
        }
    }
}
