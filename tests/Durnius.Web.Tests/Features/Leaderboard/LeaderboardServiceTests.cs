using Durnius.Web.Data;
using Durnius.Web.Features.Leaderboard;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Durnius.Web.Tests.Features.Leaderboard;

public sealed class LeaderboardServiceTests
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

    [Fact]
    public async Task GetDailyAsync_ReturnsTodaysStandingsAndWindow()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var today = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
        var alice = new User { Username = "Alice", PasswordHash = "x" };
        var bob = new User { Username = "Bob", PasswordHash = "x" };
        db.Users.AddRange(alice, bob);
        await db.SaveChangesAsync();

        db.MatchHistories.AddRange(
            new MatchHistory
            {
                GameType = "karas",
                MatchDate = today.AddHours(2),
                Participants =
                [
                    new MatchParticipant { UserId = alice.Id, Placement = 1 },
                    new MatchParticipant { UserId = bob.Id, Placement = 2 }
                ]
            },
            new MatchHistory
            {
                GameType = "karas",
                MatchDate = today.AddDays(-1).AddHours(23), // yesterday, should not count
                Participants =
                [
                    new MatchParticipant { UserId = bob.Id, Placement = 1 },
                    new MatchParticipant { UserId = alice.Id, Placement = 2 }
                ]
            });

        await db.SaveChangesAsync();

        var service = new LeaderboardService(db);
        var response = await service.GetDailyAsync();

        Assert.Equal(today, response.PeriodStartUtc);
        Assert.Equal(today.AddDays(1), response.ResetAtUtc);
        var entry = Assert.Single(response.Entries);
        Assert.Equal("Alice", entry.Username);
        Assert.Equal(1, entry.Wins);
        Assert.Equal(1, entry.Rank);
    }

    [Fact]
    public async Task GetStandingsAsync_OrdersByWinsThenUsernameThenId()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var day = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
        var zed = new User { Username = "Zed", PasswordHash = "x" };
        var amy = new User { Username = "Amy", PasswordHash = "x" };
        var bob = new User { Username = "Bob", PasswordHash = "x" };
        db.Users.AddRange(zed, amy, bob);
        await db.SaveChangesAsync();

        // Amy and Bob both win once (tie) -> Amy comes before Bob by username; Zed wins twice.
        db.MatchHistories.AddRange(
            Win(day.AddHours(1), zed),
            Win(day.AddHours(2), zed),
            Win(day.AddHours(3), amy),
            Win(day.AddHours(4), bob));
        await db.SaveChangesAsync();

        var service = new LeaderboardService(db);
        var standings = await service.GetStandingsAsync(day, 10);

        Assert.Equal(["Zed", "Amy", "Bob"], standings.Select(s => s.Username).ToArray());
        Assert.Equal([1, 2, 3], standings.Select(s => s.Rank).ToArray());
        Assert.Equal([2, 1, 1], standings.Select(s => s.Wins).ToArray());
    }

    [Fact]
    public async Task Controller_ReturnsOkWithLeaderboardResponse()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var controller = new LeaderboardController(new LeaderboardService(db));
        var result = await controller.Get(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<LeaderboardResponse>(ok.Value);
        Assert.Empty(response.Entries);
    }

    private static MatchHistory Win(DateTime when, User user) => new()
    {
        GameType = "karas",
        MatchDate = when,
        Participants = [new MatchParticipant { UserId = user.Id, Placement = 1 }]
    };
}
