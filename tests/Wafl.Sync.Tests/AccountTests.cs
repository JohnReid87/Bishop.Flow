using System.Net;
using static Wafl.Sync.Tests.SignInTests;

namespace Wafl.Sync.Tests;

public sealed class AccountTests : IDisposable
{
    private readonly SyncServerHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task SigningOut_RevokesThatToken_Only()
    {
        string home = await _host.SignInAsync(1, "a");
        string work = await _host.SignInAsync(1, "a");

        (await _host.App(home).PostAsync("/signout", null, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _host.App(home).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _host.App(work).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DeletingTheAccount_RemovesItsWords_AndSignsOutEveryPc()
    {
        string home = await _host.SignInAsync(1, "a");
        string work = await _host.SignInAsync(1, "a");
        await _host.App(home).SendAsync(Put("{\"glossary\": [\"Roslyn\"]}", "\"0\""), TestContext.Current.CancellationToken);

        (await _host.App(home).DeleteAsync("/account", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _host.App(home).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _host.App(work).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        string again = await _host.SignInAsync(1, "a");
        (await _host.App(again).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ADeletedAccount_FreesItsPlaceUnderTheCap()
    {
        using var host = new SyncServerHost(userCap: 1);
        string first = await host.SignInAsync(1, "a");
        await host.App(first).DeleteAsync("/account", TestContext.Current.CancellationToken);

        string second = await host.SignInAsync(2, "b");

        (await host.App(second).GetAsync("/words", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
