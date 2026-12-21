using System.Net;
using System.Net.Http.Json;
using Durnius.Web.Features.Multiplayer;
using Xunit;

namespace Durnius.Web.Tests.Integration;

public class LobbyEndpointTests
{
    [Fact]
    public async Task GetLobbies_RequiresAuth_AndReturnsPublicLobbies()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/lobbies")).StatusCode);

        client.WithToken(TestTokens.Create(username: "Alice", userId: 1));
        var response = await client.GetAsync("/api/lobbies");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lobbies = await response.Content.ReadFromJsonAsync<List<LobbyListDto>>();
        Assert.NotNull(lobbies);
        Assert.NotEmpty(lobbies);
        Assert.All(lobbies, l => Assert.False(l.IsPrivate));
    }

    [Fact]
    public async Task GetLobbies_FiltersByGameType()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient().WithToken(TestTokens.Create(username: "Alice", userId: 1));

        var all = await client.GetFromJsonAsync<List<LobbyListDto>>("/api/lobbies");
        Assert.NotNull(all);
        var gameType = all.Select(l => l.GameType).First();

        var response = await client.GetAsync($"/api/lobbies?gameType={gameType}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lobbies = await response.Content.ReadFromJsonAsync<List<LobbyListDto>>();
        Assert.NotNull(lobbies);
        Assert.NotEmpty(lobbies);
        Assert.All(lobbies, l => Assert.Equal(gameType, l.GameType));
        Assert.All(lobbies, l => Assert.False(l.IsPrivate));
    }
}
