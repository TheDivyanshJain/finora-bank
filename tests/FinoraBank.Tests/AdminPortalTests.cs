using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinoraBank.Tests;

public class AdminPortalTests(WebApplicationFactory<FinoraBank.Admin.Program> factory)
    : IClassFixture<WebApplicationFactory<FinoraBank.Admin.Program>>
{
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/")]
    [InlineData("/Customers/Audit")]
    public async Task Anonymous_visitors_are_sent_to_sign_in(string path)
    {
        var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/account/login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Posting_without_the_antiforgery_token_is_rejected()
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = "a@example.com", ["Password"] = "x" });

        var response = await _client.PostAsync("/account/login", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Pages_carry_security_headers()
    {
        var response = await _client.GetAsync("/account/login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(response.Headers.CacheControl!.NoStore);
    }
}
