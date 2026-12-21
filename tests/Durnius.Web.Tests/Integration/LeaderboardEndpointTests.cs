using System.Net;
using System.Net.Http.Json;
using Durnius.Web.Data;
using Durnius.Web.Features.Leaderboard;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Durnius.Web.Tests.Integration;

public class LeaderboardEndpointTests
{
    [Fact]
    public async Task GetLeaderboard_IsPublic_AndReturnsEmptyWindow()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/leaderboard");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LeaderboardResponse>();
        Assert.NotNull(body);
        Assert.Empty(body.Entries);
        Assert.Equal(body.PeriodStartUtc.AddDays(1), body.ResetAtUtc);
    }

    [Fact]
    public async Task GetLeaderboard_ReturnsRankedEntries()
    {
        using var factory = new TestAppFactory();
        using var client = factory.CreateClient();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var alice = new User { Username = "Alice", PasswordHash = "x" };
            var bob = new User { Username = "Bob", PasswordHash = "x" };
            db.Users.AddRange(alice, bob);
            await db.SaveChangesAsync();

            var today = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
            db.MatchHistories.AddRange(
                new MatchHistory
                {
                    GameType = "karas",
                    MatchDate = today.AddHours(1),
                    Participants =
                    [
                        new MatchParticipant { UserId = alice.Id, Placement = 1 },
                        new MatchParticipant { UserId = bob.Id, Placement = 2 }
                    ]
                },
                new MatchHistory
                {
                    GameType = "karas",
                    MatchDate = today.AddHours(2),
                    Participants =
                    [
                        new MatchParticipant { UserId = alice.Id, Placement = 1 },
                        new MatchParticipant { UserId = bob.Id, Placement = 2 }
                    ]
                });
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/leaderboard");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<LeaderboardResponse>();
        Assert.NotNull(body);
        var entry = Assert.Single(body.Entries);
        Assert.Equal("Alice", entry.Username);
        Assert.Equal(2, entry.Wins);
        Assert.Equal(1, entry.Rank);
    }
}
