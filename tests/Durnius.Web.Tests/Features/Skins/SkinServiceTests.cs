using Durnius.Web.Common;
using Durnius.Web.Data;
using Durnius.Web.Features.Skins;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Durnius.Web.Tests.Features.Skins;

public sealed class SkinServiceTests
{
    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static async Task<User> SeedUserAsync(AppDbContext db, string name = "Alice", int gold = 100)
    {
        var user = new User { Username = name, PasswordHash = "x", Gold = gold };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<Skin> SeedSkinAsync(AppDbContext db, string name = "Red", int price = 50)
    {
        var skin = new Skin { Name = name, Price = price };
        db.Skins.Add(skin);
        await db.SaveChangesAsync();
        return skin;
    }

    [Fact]
    public async Task GetSkinsAsync_ReturnsOwnedAndEquippedFlags()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db);
        var owned = await SeedSkinAsync(db, "Owned", 10);
        var other = await SeedSkinAsync(db, "Other", 20);
        db.UserSkins.Add(new UserSkin { UserId = user.Id, SkinId = owned.Id });
        user.CurrentSkinId = owned.Id;
        await db.SaveChangesAsync();

        var service = new SkinService(db);
        var skins = await service.GetSkinsAsync(user.Id);

        Assert.Equal(2, skins.Count);
        Assert.Collection(skins,
            s =>
            {
                Assert.Equal(owned.Id, s.Id);
                Assert.True(s.Owned);
                Assert.True(s.Equipped);
            },
            s =>
            {
                Assert.Equal(other.Id, s.Id);
                Assert.False(s.Owned);
                Assert.False(s.Equipped);
            });
    }

    [Fact]
    public async Task BuyAsync_BuysSkinAndDeductsGold()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db, gold: 100);
        var skin = await SeedSkinAsync(db, price: 40);
        var service = new SkinService(db);

        var result = await service.BuyAsync(user.Id, skin.Id);

        var dto = AssertSuccess(result);
        Assert.Equal(skin.Id, dto.Id);
        Assert.True(dto.Owned);
        Assert.False(dto.Equipped);

        db.ChangeTracker.Clear();
        var reloaded = await db.Users.SingleAsync(u => u.Id == user.Id);
        Assert.Equal(60, reloaded.Gold);
        Assert.True(await db.UserSkins.AnyAsync(us => us.UserId == user.Id && us.SkinId == skin.Id));
    }

    [Fact]
    public async Task BuyAsync_RejectsMissingSkin()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db);
        var service = new SkinService(db);

        var result = await service.BuyAsync(user.Id, 999);

        var (error, messages) = AssertFailure(result);
        Assert.Equal(SkinError.SkinNotFound, error);
        Assert.Contains("That skin does not exist.", messages);
    }

    [Fact]
    public async Task BuyAsync_RejectsMissingUser()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var skin = await SeedSkinAsync(db);
        var service = new SkinService(db);

        var result = await service.BuyAsync(999, skin.Id);

        var (error, _) = AssertFailure(result);
        Assert.Equal(SkinError.UserNotFound, error);
    }

    [Fact]
    public async Task BuyAsync_RejectsAlreadyOwned()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db, gold: 100);
        var skin = await SeedSkinAsync(db, price: 10);
        db.UserSkins.Add(new UserSkin { UserId = user.Id, SkinId = skin.Id });
        await db.SaveChangesAsync();

        var service = new SkinService(db);
        var result = await service.BuyAsync(user.Id, skin.Id);

        var (error, messages) = AssertFailure(result);
        Assert.Equal(SkinError.AlreadyOwned, error);
        Assert.Contains("You already own this skin.", messages);
    }

    [Fact]
    public async Task BuyAsync_RejectsInsufficientGold()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db, gold: 5);
        var skin = await SeedSkinAsync(db, price: 50);
        var service = new SkinService(db);

        var result = await service.BuyAsync(user.Id, skin.Id);

        var (error, messages) = AssertFailure(result);
        Assert.Equal(SkinError.InsufficientGold, error);
        Assert.Contains("Not enough gold for this skin.", messages);

        db.ChangeTracker.Clear();
        Assert.Equal(5, (await db.Users.SingleAsync(u => u.Id == user.Id)).Gold);
        Assert.False(await db.UserSkins.AnyAsync(us => us.UserId == user.Id && us.SkinId == skin.Id));
    }

    [Fact]
    public async Task EquipAsync_EquipsOwnedSkin()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db);
        var skin = await SeedSkinAsync(db);
        db.UserSkins.Add(new UserSkin { UserId = user.Id, SkinId = skin.Id });
        await db.SaveChangesAsync();

        var service = new SkinService(db);
        var result = await service.EquipAsync(user.Id, skin.Id);

        var dto = AssertSuccess(result);
        Assert.True(dto.Equipped);
        Assert.True(dto.Owned);

        db.ChangeTracker.Clear();
        Assert.Equal(skin.Id, (await db.Users.SingleAsync(u => u.Id == user.Id)).CurrentSkinId);
    }

    [Fact]
    public async Task EquipAsync_RejectsMissingSkin()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db);
        var service = new SkinService(db);

        var result = await service.EquipAsync(user.Id, 999);

        var (error, _) = AssertFailure(result);
        Assert.Equal(SkinError.SkinNotFound, error);
    }

    [Fact]
    public async Task EquipAsync_RejectsUnownedSkin()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db);
        var skin = await SeedSkinAsync(db);
        var service = new SkinService(db);

        var result = await service.EquipAsync(user.Id, skin.Id);

        var (error, messages) = AssertFailure(result);
        Assert.Equal(SkinError.NotOwned, error);
        Assert.Contains("You do not own this skin.", messages);
    }


    [Fact]
    public async Task UnequipAsync_ClearsCurrentSkin()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var user = await SeedUserAsync(db);
        var skin = await SeedSkinAsync(db);
        user.CurrentSkinId = skin.Id;
        await db.SaveChangesAsync();

        var service = new SkinService(db);
        var result = await service.UnequipAsync(user.Id);

        var value = AssertSuccess(result);
        Assert.True(value);

        db.ChangeTracker.Clear();
        Assert.Null((await db.Users.SingleAsync(u => u.Id == user.Id)).CurrentSkinId);
    }

    [Fact]
    public async Task UnequipAsync_RejectsMissingUser()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var service = new SkinService(db);
        var result = await service.UnequipAsync(999);

        var (error, _) = AssertFailure(result);
        Assert.Equal(SkinError.UserNotFound, error);
    }

    private static T AssertSuccess<T>(ServiceResult<T, SkinError> result)
    {
        return result.Match(
            value => value,
            (error, messages) => throw new Xunit.Sdk.XunitException(
                $"Expected success but got {error}: {string.Join("; ", messages)}"));
    }

    private static (SkinError Error, IReadOnlyList<string> Messages) AssertFailure<T>(
        ServiceResult<T, SkinError> result)
    {
        return result.Match<(SkinError, IReadOnlyList<string>)>(
            value => throw new Xunit.Sdk.XunitException($"Expected failure but got success: {value}"),
            (error, messages) => (error, messages));
    }
}
