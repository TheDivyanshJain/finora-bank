using System.Net;

namespace FinoraBank.Tests;

public class HealthTests(AuthApiFactory auth, AccountsApiFactory accounts)
    : IClassFixture<AuthApiFactory>, IClassFixture<AccountsApiFactory>
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Probes_answer_without_a_token(string path)
    {
        Assert.Equal(HttpStatusCode.OK, (await auth.CreateClient().GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await accounts.CreateClient().GetAsync(path)).StatusCode);
    }
}