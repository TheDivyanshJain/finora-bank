using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;

// Drives running Auth and Accounts APIs, then checks that no money was created or lost.
// The Auth API needs RateLimiting__LoginPermitPerMinute raised, because every user signs in from one address.
// Usage: dotnet run -c Release -- [authUrl] [accountsUrl] [users] [concurrency] [seconds]
string Argument(int index, string fallback) => args.Length > index ? args[index] : fallback;
var authUrl = Argument(0, "http://localhost:5178");
var accountsUrl = Argument(1, "http://localhost:5295");
var userCount = int.Parse(Argument(2, "50"));
var concurrency = int.Parse(Argument(3, "25"));
var duration = TimeSpan.FromSeconds(int.Parse(Argument(4, "20")));
const decimal Deposit = 100_000m;
const string Password = "L0adTest!Only-Password";

using var auth = new HttpClient { BaseAddress = new Uri(authUrl) };
using var bank = new HttpClient { BaseAddress = new Uri(accountsUrl) };

var run = Guid.NewGuid().ToString("N")[..8];
var users = new List<User>();
for (var i = 0; i < userCount; i++)
{
    var email = $"load-{run}-{i}@example.com";
    (await auth.PostAsJsonAsync("/api/v1/auth/register", new { email, password = Password, fullName = "Load Test" }))
        .EnsureSuccessStatusCode();
    var signedIn = await auth.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password });
    var token = (await signedIn.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Token>())!.AccessToken;

    var opened = await Send(HttpMethod.Post, "/api/v1/accounts", token, new { type = "Savings" });
    var account = (await opened.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Account>())!;
    (await Send(HttpMethod.Post, $"/api/v1/accounts/{account.Id}/deposits", token, new { amount = Deposit }))
        .EnsureSuccessStatusCode();
    users.Add(new User(email, token, account.Id, account.AccountNumber));
}

Console.WriteLine($"{userCount} users ready. {concurrency} concurrent callers, {duration.TotalSeconds:0} s per scenario.\n");
Console.WriteLine("| Scenario | Requests | Errors | Req/s | p50 ms | p95 ms | p99 ms |");
Console.WriteLine("|---|---|---|---|---|---|---|");

await Measure("List accounts", user => Send(HttpMethod.Get, "/api/v1/accounts", user.Token));
await Measure("Statement", user => Send(HttpMethod.Get, $"/api/v1/accounts/{user.AccountId}/transactions", user.Token));
await Measure("Sign in", user => auth.PostAsJsonAsync("/api/v1/auth/login", new { email = user.Email, password = Password }));

var transfers = new ConcurrentBag<(User Owner, Guid Id)>();
await Measure("Request transfer", async user =>
{
    var other = users[(users.IndexOf(user) + 1 + Random.Shared.Next(users.Count - 1)) % users.Count];
    var response = await Send(
        HttpMethod.Post, "/api/v1/transfers", user.Token,
        new { fromAccountId = user.AccountId, toAccountNumber = other.AccountNumber, amount = 1m },
        Guid.NewGuid().ToString("N"));
    if (response.IsSuccessStatusCode)
    {
        transfers.Add((user, (await response.Content.ReadFromJsonAsync<Transfer>())!.Id));
    }

    return response;
});

// How long the queue takes to drain after the last request, then how long each transfer waited.
var drain = Stopwatch.StartNew();
var settled = new ConcurrentBag<Transfer>();
var waiting = transfers.ToList();
while (waiting.Count > 0 && drain.Elapsed < TimeSpan.FromMinutes(10))
{
    var stillPending = new ConcurrentBag<(User, Guid)>();
    await Parallel.ForEachAsync(waiting, new ParallelOptions { MaxDegreeOfParallelism = concurrency }, async (item, ct) =>
    {
        var response = await Send(HttpMethod.Get, $"/api/v1/transfers/{item.Item2}", item.Item1.Token);
        var transfer = (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Transfer>(ct))!;
        if (transfer.Status == "Pending") stillPending.Add(item);
        else settled.Add(transfer);
    });
    waiting = stillPending.ToList();
    if (waiting.Count > 0) await Task.Delay(1000);
}

var balances = 0m;
foreach (var user in users)
{
    var response = await Send(HttpMethod.Get, "/api/v1/accounts", user.Token);
    balances += (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<List<Account>>())!.Sum(a => a.Balance);
}

var waits = settled.Where(t => t.CompletedAtUtc is not null)
    .Select(t => (t.CompletedAtUtc!.Value - t.CreatedAtUtc).TotalSeconds).Order().ToList();
Console.WriteLine();
Console.WriteLine($"Transfers accepted: {transfers.Count}, completed: {settled.Count(t => t.Status == "Completed")}, " +
    $"failed: {settled.Count(t => t.Status == "Failed")}, still pending: {waiting.Count}");
Console.WriteLine($"Settlement time: p50 {Percentile(waits, 50):0.0} s, p95 {Percentile(waits, 95):0.0} s, max {waits.LastOrDefault():0.0} s; " +
    $"queue drained {drain.Elapsed.TotalSeconds:0} s after the last request");
var expected = Deposit * userCount;
Console.WriteLine($"Money check: balances {balances:N2}, deposits {expected:N2} -> {(balances == expected ? "MATCH" : "MISMATCH")}");
return balances == expected && waiting.Count == 0 ? 0 : 1;

async Task<HttpResponseMessage> Send(HttpMethod method, string path, string token, object? body = null, string? key = null)
{
    var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    if (key is not null) request.Headers.Add("Idempotency-Key", key);
    return await bank.SendAsync(request);
}

async Task Measure(string name, Func<User, Task<HttpResponseMessage>> call)
{
    var timings = new ConcurrentBag<double>();
    var errors = new ConcurrentDictionary<string, int>();
    var clock = Stopwatch.StartNew();
    await Task.WhenAll(Enumerable.Range(0, concurrency).Select(async worker =>
    {
        while (clock.Elapsed < duration)
        {
            var started = Stopwatch.GetTimestamp();
            using var response = await call(users[Random.Shared.Next(users.Count)]);
            timings.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if (!response.IsSuccessStatusCode) errors.AddOrUpdate(((int)response.StatusCode).ToString(), 1, (_, n) => n + 1);
        }
    }));
    var sorted = timings.Order().ToList();
    var failed = errors.IsEmpty ? "0" : string.Join(", ", errors.Select(e => $"{e.Value} x {e.Key}"));
    Console.WriteLine($"| {name} | {sorted.Count} | {failed} | {sorted.Count / clock.Elapsed.TotalSeconds:0} | " +
        $"{Percentile(sorted, 50):0} | {Percentile(sorted, 95):0} | {Percentile(sorted, 99):0} |");
}

static double Percentile(List<double> sorted, int percent) =>
    sorted.Count == 0 ? 0 : sorted[Math.Max(0, (int)Math.Ceiling(sorted.Count * percent / 100.0) - 1)];

record Token(string AccessToken);
record Account(Guid Id, string AccountNumber, decimal Balance);
record Transfer(Guid Id, string Status, DateTime CreatedAtUtc, DateTime? CompletedAtUtc);
record User(string Email, string Token, Guid AccountId, string AccountNumber);