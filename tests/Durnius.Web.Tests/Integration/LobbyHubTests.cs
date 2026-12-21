using Durnius.Web.Data;
using Durnius.Web.Features.Multiplayer;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Durnius.Web.Tests.Integration;

public class LobbyHubTests
{
    private static HubConnection CreateConnection(TestAppFactory factory, string? token = null)
    {
        return new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "hubs/lobby"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                if (token is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                }
            })
            .Build();
    }

    private static async Task<int> SeedUserAsync(TestAppFactory factory, string username, int gold = 100)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new User { Username = username, PasswordHash = "x", Gold = gold };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Connect_RequiresValidToken()
    {
        using var factory = new TestAppFactory();
        var userId = await SeedUserAsync(factory, "Alice");
        var token = TestTokens.Create(username: "Alice", userId: userId);

        await using (var authed = CreateConnection(factory, token))
        {
            await authed.StartAsync();
            Assert.Equal(HubConnectionState.Connected, authed.State);
        }

        await using var anonymous = CreateConnection(factory);
        await Assert.ThrowsAnyAsync<Exception>(() => anonymous.StartAsync());
    }

    [Fact]
    public async Task CreatePrivateLobby_GetLobby_AndJoinInvalidId()
    {
        using var factory = new TestAppFactory();
        var userId = await SeedUserAsync(factory, "Alice");
        var token = TestTokens.Create(username: "Alice", userId: userId);

        await using var connection = CreateConnection(factory, token);
        var rejected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<string>("JoinRejected", reason => rejected.TrySetResult(reason));

        await connection.StartAsync();

        var created = await connection.InvokeAsync<PrivateLobbyDto>(
            "CreatePrivateLobby", "karas", 2, 0);
        Assert.NotNull(created);
        Assert.Equal("karas", created.GameType);
        Assert.Equal(2, created.Capacity);
        Assert.True(created.IsPrivate);

        var fetched = await connection.InvokeAsync<LobbyListDto?>("GetLobby", created.Id.ToString());
        Assert.NotNull(fetched);
        Assert.Equal(created.Id, fetched.Id);

        await connection.InvokeAsync("JoinLobby", Guid.NewGuid().ToString());
        var reason = await rejected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Unknown lobby", reason);
    }

    [Fact]
    public async Task JoinToCapacity_StartsMatch_EndToEnd()
    {
        using var factory = new TestAppFactory();
        var aliceId = await SeedUserAsync(factory, "Alice");
        var bobId = await SeedUserAsync(factory, "Bob");

        await using var alice = CreateConnection(factory, TestTokens.Create("Alice", aliceId));
        await using var bob = CreateConnection(factory, TestTokens.Create("Bob", bobId));

        var aliceStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bobStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        alice.On<object>("MatchStarted", _ => aliceStarted.TrySetResult(true));
        bob.On<object>("MatchStarted", _ => bobStarted.TrySetResult(true));

        await alice.StartAsync();
        await bob.StartAsync();

        // Use a real public 2-player lobby so the match starts deterministically.
        using var scope = factory.Services.CreateScope();
        var lobbyManager = scope.ServiceProvider.GetRequiredService<LobbyManager>();
        var lobbies = await lobbyManager.ListPublicAsync();
        var lobby = lobbies.First(l => l.Capacity == 2);

        await alice.InvokeAsync("JoinLobby", lobby.Id.ToString());
        await bob.InvokeAsync("JoinLobby", lobby.Id.ToString());

        var started = await Task.WhenAll(
            aliceStarted.Task.WaitAsync(TimeSpan.FromSeconds(10)),
            bobStarted.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.All(started, Assert.True);
    }
}
