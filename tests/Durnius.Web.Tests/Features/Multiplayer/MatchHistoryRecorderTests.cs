using Durnius.Web.Data;
using Durnius.Web.Features.Multiplayer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Durnius.Web.Tests.Features.Multiplayer;

public sealed class MatchHistoryRecorderTests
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

    private static MatchHistoryRecorder NewRecorder(AppDbContext db) =>
        new(db, NullLogger<MatchHistoryRecorder>.Instance);

    [Fact]
    public async Task RecordAsync_SavesMatchAndParticipants()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var alice = new User { Username = "Alice", PasswordHash = "x" };
        var bob = new User { Username = "Bob", PasswordHash = "x" };
        db.Users.AddRange(alice, bob);
        await db.SaveChangesAsync();

        var recorder = NewRecorder(db);
        await recorder.RecordAsync("karas",
        [
            new MatchPlacement(new MatchPlayer("c1", "Alice"), 1),
            new MatchPlacement(new MatchPlayer("c2", "Bob"), 2)
        ]);

        var match = await db.MatchHistories.Include(m => m.Participants).SingleAsync();
        Assert.Equal("karas", match.GameType);
        Assert.Equal(2, match.Participants.Count);
        Assert.Contains(match.Participants, p => p.UserId == alice.Id && p.Placement == 1);
        Assert.Contains(match.Participants, p => p.UserId == bob.Id && p.Placement == 2);
    }

    [Fact]
    public async Task RecordAsync_PaysWinnerAndRecordsInSameTransaction()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var alice = new User { Username = "Alice", PasswordHash = "x", Gold = 100 };
        var bob = new User { Username = "Bob", PasswordHash = "x", Gold = 100 };
        db.Users.AddRange(alice, bob);
        await db.SaveChangesAsync();

        var recorder = NewRecorder(db);
        await recorder.RecordAsync("duo",
        [
            new MatchPlacement(new MatchPlayer("a", "Alice"), 1),
            new MatchPlacement(new MatchPlayer("b", "Bob"), 2)
        ],
        new BuyInPayout("Alice", 50));

        db.ChangeTracker.Clear();
        Assert.Equal(150, (await db.Users.SingleAsync(u => u.Username == "Alice")).Gold);
        Assert.Equal(100, (await db.Users.SingleAsync(u => u.Username == "Bob")).Gold);
        Assert.Equal(1, await db.MatchHistories.CountAsync());
    }

    [Fact]
    public async Task RecordAsync_SkipsUnknownParticipantsButRecordsKnownOnes()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var alice = new User { Username = "Alice", PasswordHash = "x" };
        db.Users.Add(alice);
        await db.SaveChangesAsync();

        var recorder = NewRecorder(db);
        await recorder.RecordAsync("karas",
        [
            new MatchPlacement(new MatchPlayer("a", "Alice"), 1),
            new MatchPlacement(new MatchPlayer("ghost", "Ghost"), 2)
        ]);

        var match = await db.MatchHistories.Include(m => m.Participants).SingleAsync();
        var participant = Assert.Single(match.Participants);
        Assert.Equal(alice.Id, participant.UserId);
        Assert.Equal(1, participant.Placement);
    }

    [Fact]
    public async Task RecordAsync_NoKnownParticipantsAndNoPayout_DoesNothing()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var recorder = NewRecorder(db);
        await recorder.RecordAsync("karas",
        [
            new MatchPlacement(new MatchPlayer("ghost", "Ghost"), 1)
        ]);

        Assert.Equal(0, await db.MatchHistories.CountAsync());
    }

    [Fact]
    public async Task RecordAsync_NoKnownParticipantsButPayout_PaysWinnerWithoutHistory()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var alice = new User { Username = "Alice", PasswordHash = "x", Gold = 10 };
        db.Users.Add(alice);
        await db.SaveChangesAsync();

        var recorder = NewRecorder(db);
        await recorder.RecordAsync("duo",
        [
            new MatchPlacement(new MatchPlayer("ghost", "Ghost"), 1)
        ],
        new BuyInPayout("Alice", 30));

        db.ChangeTracker.Clear();
        Assert.Equal(40, (await db.Users.SingleAsync(u => u.Username == "Alice")).Gold);
        Assert.Equal(0, await db.MatchHistories.CountAsync());
    }

    [Fact]
    public async Task RecordAsync_PayoutWinnerMissing_LogsAndStillRecordsHistory()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        var bob = new User { Username = "Bob", PasswordHash = "x", Gold = 10 };
        db.Users.Add(bob);
        await db.SaveChangesAsync();

        var recorder = NewRecorder(db);
        await recorder.RecordAsync("duo",
        [
            new MatchPlacement(new MatchPlayer("b", "Bob"), 2)
        ],
        new BuyInPayout("MissingWinner", 30));

        db.ChangeTracker.Clear();
        Assert.Equal(10, (await db.Users.SingleAsync(u => u.Username == "Bob")).Gold);
        Assert.Equal(1, await db.MatchHistories.CountAsync());
    }
}
