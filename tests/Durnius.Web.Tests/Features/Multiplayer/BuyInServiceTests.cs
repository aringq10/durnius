using Durnius.Web.Data;
using Durnius.Web.Features.Multiplayer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Durnius.Web.Tests.Features.Multiplayer;

public sealed class BuyInServiceTests
{
    private static readonly Guid LobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000ee");

    private static async Task<ServiceProvider> NewServicesAsync(SqliteConnection connection)
    {
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(options => options.UseSqlite(connection))
            .AddSingleton<BuyInLedger>()
            .AddScoped<BuyInService>()
            .AddScoped<MatchHistoryRecorder>()
            .AddLogging()
            .BuildServiceProvider();

        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Database.EnsureCreatedAsync();
        return services;
    }

    private static async Task<int> GoldAsync(AppDbContext db, int userId) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.Gold)
            .SingleAsync();

    [Fact]
    public async Task ChargeDeductsOnceAndSkipsReservationsFromRetries()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var services = await NewServicesAsync(connection);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();

        var alice = new User { Username = "Alice", PasswordHash = "x", Gold = 100 };
        db.Users.Add(alice);
        await db.SaveChangesAsync();

        var buyIns = provider.GetRequiredService<BuyInService>();
        var first = await buyIns.ChargeAsync(alice.Id, LobbyId, 25);
        Assert.True(first.Success);
        Assert.True(first.Charged);
        Assert.Equal(75, await GoldAsync(db, alice.Id));

        var retry = await buyIns.ChargeAsync(alice.Id, LobbyId, 25);
        Assert.True(retry.Success);
        Assert.False(retry.Charged);
        Assert.Equal(75, await GoldAsync(db, alice.Id));
    }

    [Fact]
    public async Task InsufficientGoldFailsAndCanBeRetriedLater()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var services = await NewServicesAsync(connection);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();

        var bob = new User { Username = "Bob", PasswordHash = "x", Gold = 5 };
        db.Users.Add(bob);
        await db.SaveChangesAsync();

        var buyIns = provider.GetRequiredService<BuyInService>();
        var failed = await buyIns.ChargeAsync(bob.Id, LobbyId, 25);
        Assert.False(failed.Success);
        Assert.Contains("Not enough gold", failed.Error);
        Assert.Equal(5, await GoldAsync(db, bob.Id));

        await db.Users.Where(user => user.Id == bob.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Gold, 30));
        var paid = await buyIns.ChargeAsync(bob.Id, LobbyId, 25);
        Assert.True(paid.Success);
        Assert.Equal(5, await GoldAsync(db, bob.Id));
    }

    [Fact]
    public async Task RefundAndRefundAllRestoreGold()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var services = await NewServicesAsync(connection);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();

        var alice = new User { Username = "Alice", PasswordHash = "x", Gold = 50 };
        var bob = new User { Username = "Bob", PasswordHash = "x", Gold = 50 };
        db.Users.AddRange(alice, bob);
        await db.SaveChangesAsync();

        var buyIns = provider.GetRequiredService<BuyInService>();
        await buyIns.ChargeAsync(alice.Id, LobbyId, 20);
        await buyIns.ChargeAsync(bob.Id, LobbyId, 20);
        Assert.Equal(30, await GoldAsync(db, alice.Id));
        Assert.Equal(30, await GoldAsync(db, bob.Id));

        await buyIns.RefundAsync(alice.Id, LobbyId);
        Assert.Equal(50, await GoldAsync(db, alice.Id));
        Assert.Equal(30, await GoldAsync(db, bob.Id));

        await buyIns.RefundAllAsync(LobbyId);
        Assert.Equal(50, await GoldAsync(db, bob.Id));
    }

    [Fact]
    public async Task WinnerReceivesTheWholePotAndMatchIsRecorded()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var services = await NewServicesAsync(connection);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();

        var alice = new User { Username = "Alice", PasswordHash = "x", Gold = 100 };
        var bob = new User { Username = "Bob", PasswordHash = "x", Gold = 100 };
        db.Users.AddRange(alice, bob);
        await db.SaveChangesAsync();

        var buyIns = provider.GetRequiredService<BuyInService>();
        await buyIns.ChargeAsync(alice.Id, LobbyId, 25);
        await buyIns.ChargeAsync(bob.Id, LobbyId, 25);

        var placements = new List<MatchPlacement>
        {
            new(new MatchPlayer("a", "Alice"), 1),
            new(new MatchPlayer("b", "Bob"), 2)
        };
        var payout = provider.GetRequiredService<BuyInLedger>().Settle(LobbyId, "Alice");
        Assert.NotNull(payout);
        Assert.Equal(50, payout!.Amount);

        await provider.GetRequiredService<MatchHistoryRecorder>()
            .RecordAsync("duo", placements, payout);

        Assert.Equal(125, await GoldAsync(db, alice.Id));
        Assert.Equal(75, await GoldAsync(db, bob.Id));
        Assert.Equal(1, await db.MatchHistories.CountAsync());
    }
}
