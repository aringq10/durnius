using System.Net;
using System.Net.Http.Json;
using Durnius.Web.Data;
using Durnius.Web.Features.Skins;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Durnius.Web.Tests.Integration;

public class SkinsEndpointTests
{
    [Fact]
    public async Task GetSkins_RequiresAuth_AndReturnsOwnedEquippedFlags()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/skins")).StatusCode);

        int userId;
        int ownedId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = new User { Username = "Alice", PasswordHash = "x", Gold = 50 };
            var owned = new Skin { Name = "Red", Price = 10 };
            var other = new Skin { Name = "Blue", Price = 20 };
            db.Users.Add(user);
            db.Skins.AddRange(owned, other);
            await db.SaveChangesAsync();
            db.UserSkins.Add(new UserSkin { UserId = user.Id, SkinId = owned.Id });
            user.CurrentSkinId = owned.Id;
            await db.SaveChangesAsync();
            userId = user.Id;
            ownedId = owned.Id;
        }

        client.WithToken(TestTokens.Create(username: "Alice", userId: userId));
        var response = await client.GetAsync("/api/skins");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var skins = await response.Content.ReadFromJsonAsync<List<SkinDto>>();
        Assert.NotNull(skins);
        Assert.Contains(skins, s => s.Id == ownedId && s.Owned && s.Equipped);
        Assert.Contains(skins, s => s.Id != ownedId && !s.Owned && !s.Equipped);
    }

    [Fact]
    public async Task BuyEquipUnequip_WorkEndToEnd()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient();

        int userId;
        int skinId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = new User { Username = "Alice", PasswordHash = "x", Gold = 100 };
            var skin = new Skin { Name = "Red", Price = 40 };
            db.Users.Add(user);
            db.Skins.Add(skin);
            await db.SaveChangesAsync();
            userId = user.Id;
            skinId = skin.Id;
        }

        client.WithToken(TestTokens.Create(username: "Alice", userId: userId));

        var buy = await client.PostAsync($"/api/skins/{skinId}/buy", content: null);
        Assert.Equal(HttpStatusCode.OK, buy.StatusCode);
        var bought = await buy.Content.ReadFromJsonAsync<SkinDto>();
        Assert.NotNull(bought);
        Assert.True(bought.Owned);
        Assert.False(bought.Equipped);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(60, (await db.Users.FindAsync(userId))!.Gold);
        }

        var equip = await client.PostAsync($"/api/skins/{skinId}/equip", content: null);
        Assert.Equal(HttpStatusCode.OK, equip.StatusCode);
        var equipped = await equip.Content.ReadFromJsonAsync<SkinDto>();
        Assert.NotNull(equipped);
        Assert.True(equipped.Equipped);

        var unequip = await client.PostAsync("/api/skins/unequip", content: null);
        Assert.Equal(HttpStatusCode.NoContent, unequip.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Null((await db.Users.FindAsync(userId))!.CurrentSkinId);
        }
    }

    [Fact]
    public async Task Buy_MapsErrorsThroughPipeline()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient();

        int userId;
        int skinId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = new User { Username = "Alice", PasswordHash = "x", Gold = 5 };
            var skin = new Skin { Name = "Expensive", Price = 50 };
            db.Users.Add(user);
            db.Skins.Add(skin);
            await db.SaveChangesAsync();
            userId = user.Id;
            skinId = skin.Id;
        }

        client.WithToken(TestTokens.Create(username: "Alice", userId: userId));

        var insufficient = await client.PostAsync($"/api/skins/{skinId}/buy", content: null);
        Assert.Equal(HttpStatusCode.PaymentRequired, insufficient.StatusCode);

        var missing = await client.PostAsync("/api/skins/999999/buy", content: null);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // Not owned equip -> conflict
        var notOwned = await client.PostAsync($"/api/skins/{skinId}/equip", content: null);
        Assert.Equal(HttpStatusCode.Conflict, notOwned.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.CreateClient().PostAsync("/api/skins/unequip", content: null)).StatusCode);
    }
}
