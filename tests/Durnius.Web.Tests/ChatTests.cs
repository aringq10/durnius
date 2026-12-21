using Durnius.Web.Features.Multiplayer;
using Durnius.Web.Tests.Features.Multiplayer;
using Xunit;

namespace Durnius.Web.Tests;

[Collection("Coordination")]
public sealed class ChatTests
{
    private static readonly Guid DuoLobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000d2");

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static (LobbyManager Lobby, MatchManager Match) NewSystem()
    {
        TestState.Reset();

        var registry = new MatchRegistry().Register<DuelMatch>("duo");
        var matches = new MatchManager(registry);
        var lobbies = new[]
        {
            new LobbyInstanceConfig(DuoLobbyId, "duo", "Duo (2 players)", 2, false),
        };
        return (new LobbyManager(registry, matches, lobbies), matches);
    }

    private static Session S(string id, string? username = null) => new(id, username ?? id);

    [Fact]
    public async Task SessionOutsideAnyRoomGetsNoResult()
    {
        var chat = new ChatManager();

        Assert.Null(await chat.SendAsync(S("a"), "hello"));
    }

    [Fact]
    public async Task LobbyMessageGoesToLobbyGroupWithTrimmedText()
    {
        var (lobby, _) = NewSystem();
        var chat = new ChatManager();
        var session = S("a", "Alice");
        await lobby.JoinAsync(session, DuoLobbyId);

        var result = await chat.SendAsync(session, "  hello  ");

        Assert.NotNull(result);
        Assert.Null(result.Rejection);
        Assert.Equal(DuoLobbyId.ToString(), result.Group);
        Assert.Equal("Alice", result.Message?.Username);
        Assert.Equal("hello", result.Message?.Text);
    }

    [Fact]
    public async Task MatchMessageGoesToMatchGroup()
    {
        var (lobby, matches) = NewSystem();
        var chat = new ChatManager();
        var a = S("a");
        var b = S("b");
        await lobby.JoinAsync(a, DuoLobbyId);
        await lobby.JoinAsync(b, DuoLobbyId);

        var result = await chat.SendAsync(b, "gg");

        Assert.NotNull(result);
        Assert.Null(result.Rejection);
        Assert.Equal(matches.GetMatchId("b")?.ToString(), result.Group);
        Assert.NotEqual(DuoLobbyId.ToString(), result.Group);
    }

    [Fact]
    public async Task MessageAfterLeavingLobbyGetsNoResult()
    {
        var (lobby, _) = NewSystem();
        var chat = new ChatManager();
        var session = S("a");
        await lobby.JoinAsync(session, DuoLobbyId);
        await lobby.LeaveAsync(session);

        Assert.Null(await chat.SendAsync(session, "hello"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyMessageIsRejected(string? text)
    {
        var (lobby, _) = NewSystem();
        var chat = new ChatManager();
        var session = S("a");
        await lobby.JoinAsync(session, DuoLobbyId);

        var result = await chat.SendAsync(session, text);

        Assert.NotNull(result);
        Assert.Equal("Message is empty", result.Rejection);
        Assert.Null(result.Message);
    }

    [Fact]
    public async Task TooLongMessageIsRejected()
    {
        var (lobby, _) = NewSystem();
        var chat = new ChatManager();
        var session = S("a");
        await lobby.JoinAsync(session, DuoLobbyId);

        var tooLong = await chat.SendAsync(session, new string('x', ChatManager.MaxMessageLength + 1));
        var exact = await chat.SendAsync(session, new string('x', ChatManager.MaxMessageLength));

        Assert.Equal("Message is too long", tooLong?.Rejection);
        Assert.Null(exact?.Rejection);
    }

    [Fact]
    public async Task BurstIsRejectedUntilTheWindowPasses()
    {
        var (lobby, _) = NewSystem();
        var time = new ManualTimeProvider();
        var chat = new ChatManager(time);
        var session = S("a");
        await lobby.JoinAsync(session, DuoLobbyId);

        for (var i = 0; i < ChatManager.MaxMessagesPerWindow; i++)
        {
            Assert.Null((await chat.SendAsync(session, "hi"))?.Rejection);
        }

        Assert.Equal("You are sending messages too fast", (await chat.SendAsync(session, "hi"))?.Rejection);

        time.Advance(ChatManager.Window);

        Assert.Null((await chat.SendAsync(session, "hi"))?.Rejection);
    }

    [Fact]
    public async Task RateLimitIsPerSession()
    {
        var (lobby, _) = NewSystem();
        var chat = new ChatManager(new ManualTimeProvider());
        var a = S("a");
        var b = S("b");
        await lobby.JoinAsync(a, DuoLobbyId);
        await lobby.JoinAsync(b, DuoLobbyId);

        for (var i = 0; i < ChatManager.MaxMessagesPerWindow; i++)
        {
            await chat.SendAsync(a, "hi");
        }

        Assert.NotNull((await chat.SendAsync(a, "hi"))?.Rejection);
        Assert.Null((await chat.SendAsync(b, "hi"))?.Rejection);
    }

    [Fact]
    public async Task ForgetClearsTheRateLimitHistory()
    {
        var (lobby, _) = NewSystem();
        var chat = new ChatManager(new ManualTimeProvider());
        var session = S("a");
        await lobby.JoinAsync(session, DuoLobbyId);

        for (var i = 0; i < ChatManager.MaxMessagesPerWindow; i++)
        {
            await chat.SendAsync(session, "hi");
        }

        chat.Forget("a");

        Assert.Null((await chat.SendAsync(session, "hi"))?.Rejection);
    }
}
