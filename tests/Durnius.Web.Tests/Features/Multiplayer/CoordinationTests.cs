using Durnius.Web.Features.Lobby;
using Durnius.Web.Features.Multiplayer;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Durnius.Web.Tests.Features.Multiplayer;

[CollectionDefinition("Coordination", DisableParallelization = true)]
public sealed class CoordinationCollection;

[Collection("Coordination")]
public sealed class CoordinationTests
{
    private static readonly Guid DuoLobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000d2");
    private static readonly Guid OtherLobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000d3");
    private static readonly Guid TrioLobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000d4");
    private static readonly Guid Flex2LobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000f2");
    private static readonly Guid Flex3LobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000f3");
    private static readonly Guid Flex4LobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000f4");
    private static readonly Guid PrivateFlex4LobbyId = Guid.Parse("00000000-0000-0000-0000-0000000000b4");

    private static (LobbyManager Lobby, MatchManager Match, MultiplayerCoordinator Coordinator, SessionStore Sessions)
        NewSystem()
    {
        TestState.Reset();

        var registry = new MatchRegistry()
            .Register<DuelMatch>("duo")
            .Register<OtherDuelMatch>("other")
            .Register<TrioMatch>("trio")
            .Register<FlexibleMatch>("flex");
        var matches = new MatchManager(registry);
        var lobbies = new[]
        {
            new LobbyInstanceConfig(DuoLobbyId, "duo", "Duo (2 players)", 2, false),
            new LobbyInstanceConfig(OtherLobbyId, "other", "Other (2 players)", 2, false),
            new LobbyInstanceConfig(TrioLobbyId, "trio", "Trio (3 players)", 3, false),
            new LobbyInstanceConfig(Flex2LobbyId, "flex", "Flex (2 players)", 2, false),
            new LobbyInstanceConfig(Flex3LobbyId, "flex", "Flex (3 players)", 3, false),
            new LobbyInstanceConfig(Flex4LobbyId, "flex", "Flex (4 players)", 4, false),
            new LobbyInstanceConfig(PrivateFlex4LobbyId, "flex", "Flex private (4 players)", 4, true),
        };
        var lobby = new LobbyManager(registry, matches, lobbies);
        return (lobby, matches, new MultiplayerCoordinator(lobby, matches), new SessionStore());
    }

    private static Session S(string id, string? username = null) => new(id, username ?? id);

    private static T? Effect<T>(CoordinationEffects? effects) where T : CoordinationEffect =>
        effects?.Items.OfType<T>().FirstOrDefault();

    private static async Task<(CoordinationEffects A, CoordinationEffects B)> FillDuo(
        LobbyManager lobby, Session a, Session b)
    {
        var first = await lobby.JoinAsync(a, DuoLobbyId);
        var second = await lobby.JoinAsync(b, DuoLobbyId);
        Assert.Null(first.Rejection);
        Assert.Null(second.Rejection);
        return (first.Effects!, second.Effects!);
    }

    [Fact]
    public async Task SameSessionCannotJoinTwoLobbies()
    {
        var (lobby, _, _, _) = NewSystem();
        var session = S("c1");

        var first = await lobby.JoinAsync(session, DuoLobbyId);
        var second = await lobby.JoinAsync(session, OtherLobbyId);

        Assert.Null(first.Rejection);
        Assert.Equal("Already in another lobby", second.Rejection);
    }

    [Fact]
    public async Task ConcurrentJoinsClaimSessionOnlyOnce()
    {
        var (lobby, _, _, _) = NewSystem();
        var session = S("c1");

        var results = await Task.WhenAll(
            lobby.JoinAsync(session, DuoLobbyId),
            lobby.JoinAsync(session, OtherLobbyId));

        Assert.Single(results, r => r.Rejection is null);
        Assert.Single(results, r => r.Rejection is not null);
    }

    [Fact]
    public async Task JoinIsRejectedWhenSessionIsInMatchOrLobby()
    {
        var (lobby, _, _, _) = NewSystem();
        var a = S("a");
        var b = S("b");

        await FillDuo(lobby, a, b);
        Assert.Equal("Already in a match", (await lobby.JoinAsync(a, DuoLobbyId)).Rejection);


        var c = S("c", "duplicate");
        Assert.Null((await lobby.JoinAsync(c, TrioLobbyId)).Rejection);
        Assert.Equal("Already in another lobby", (await lobby.JoinAsync(c, TrioLobbyId)).Rejection);
        Assert.Equal("Already in this lobby", (await lobby.JoinAsync(S("d", "duplicate"), TrioLobbyId)).Rejection);
        Assert.Equal("Unknown lobby", (await lobby.JoinAsync(S("e"), Guid.Parse("00000000-0000-0000-0000-00000000dead"))).Rejection);
    }

    [Fact]
    public async Task CapacityFillCreatesOneMatchMovesEveryoneAndResetsLobby()
    {
        var (lobby, matches, _, _) = NewSystem();
        var a = S("a", "Alice");
        var b = S("b", "Bob");

        var (effectsA, effectsB) = await FillDuo(lobby, a, b);

        Assert.Null(Effect<ResponseEffect>(effectsA));
        var response = Effect<ResponseEffect>(effectsB);
        Assert.NotNull(response);
        Assert.Equal(response.MatchId, Assert.Single(matches.ActiveMatchIds));
        Assert.Equal(["a", "b"], [.. TestState.LastOptions!.Select(p => p.ConnectionId)]);
        Assert.Single(response.Response.Public);
        Assert.Equal(response.MatchId, matches.GetMatchId("a"));
        Assert.Equal(response.MatchId, matches.GetMatchId("b"));

        // Nobody is left in the lobby, and moves are routed to the match.
        Assert.Null(await lobby.LeaveAsync(a));
        Assert.NotNull(await matches.ForwardMoveAsync(a, new object()));

        // The lobby is reusable immediately for the next game.
        var c = S("c");
        var d = S("d", "Dora");
        var nextFirst = await lobby.JoinAsync(c, DuoLobbyId);
        var nextSecond = await lobby.JoinAsync(d, DuoLobbyId);
        Assert.Equal(1, Effect<LobbyUpdateEffect>(nextFirst.Effects)!.Update.Count);
        var nextResponse = Effect<ResponseEffect>(nextSecond.Effects);
        Assert.NotNull(nextResponse);
        Assert.NotEqual(response.MatchId, nextResponse.MatchId);
    }

    [Fact]
    public async Task ConcurrentMovesForOneMatchAreSerialized()
    {
        var (lobby, matches, _, _) = NewSystem();
        TestState.Mode = TestMatchMode.DetectOverlap;

        var a = S("a");
        var b = S("b");
        await FillDuo(lobby, a, b);

        await Task.WhenAll(
            Task.Run(async () =>
            {
                for (var i = 0; i < 25; i++)
                {
                    await matches.ForwardMoveAsync(a, new object());
                }
            }),
            Task.Run(async () =>
            {
                for (var i = 0; i < 25; i++)
                {
                    await matches.ForwardMoveAsync(b, new object());
                }
            }));

        Assert.Equal(0, TestState.Overlaps);
        Assert.Equal(50, ((TestMatchBase)TestState.LastCreated!).Moves);
    }

    [Fact]
    public async Task OrdinaryMoveDoesNotRecordMatchHistory()
    {
        var (lobby, matches, _, _) = NewSystem();
        var a = S("a");
        var b = S("b");
        await FillDuo(lobby, a, b);

        var effects = await matches.ForwardMoveAsync(a, new object());

        Assert.Null(Effect<RecordMatchEffect>(effects));
    }

    [Fact]
    public async Task MoveAfterEndIsNoOpAndMatchIsCleanedUp()
    {
        var (lobby, matches, _, _) = NewSystem();
        TestState.Mode = TestMatchMode.EndOnFirstMove;

        var a = S("a");
        var b = S("b");
        await FillDuo(lobby, a, b);

        var ending = await matches.ForwardMoveAsync(a, new object());
        Assert.NotNull(Effect<ResponseEffect>(ending));
        var record = Effect<RecordMatchEffect>(ending);
        Assert.NotNull(record);
        Assert.Equal("duo", record.Game);
        Assert.Equal(DuoLobbyId, record.LobbyId);
        Assert.Equal(["a", "b"], record.Result.Placements.Select(p => p.Player.Username));
        Assert.Equal([1, 2], record.Result.Placements.Select(p => p.Placement));
        Assert.Empty(matches.ActiveMatchIds);
        Assert.Null(matches.GetMatchId("a"));
        Assert.Null(matches.GetMatchId("b"));

        Assert.Null(await matches.ForwardMoveAsync(b, new object()));
        Assert.Equal(1, ((TestMatchBase)TestState.LastCreated!).Moves);
    }

    [Fact]
    public async Task LobbyDisconnectBroadcastsUpdateAndReleasesOwnership()
    {
        var (lobby, _, coordinator, _) = NewSystem();
        var session = S("a");
        await lobby.JoinAsync(session, TrioLobbyId);

        var effects = await coordinator.DisconnectAsync(session);

        var update = Effect<LobbyUpdateEffect>(effects);
        Assert.NotNull(update);
        Assert.Equal(TrioLobbyId.ToString(), update.LobbyId);
        Assert.Equal(0, update.Update.Count);
        Assert.Null(await lobby.LeaveAsync(session));
        Assert.Null((await lobby.JoinAsync(session, DuoLobbyId)).Rejection);
    }

    [Fact]
    public async Task MatchDisconnectEndsMatchAndIsIdempotent()
    {
        var (lobby, matches, coordinator, _) = NewSystem();
        var a = S("a");
        var b = S("b");
        await FillDuo(lobby, a, b);

        var effects = await coordinator.DisconnectAsync(a);

        var response = Effect<ResponseEffect>(effects);
        Assert.NotNull(response);
        Assert.Contains(response.Response.Public, m => m.Method == "MatchEnded");
        var record = Effect<RecordMatchEffect>(effects);
        Assert.NotNull(record);
        Assert.Equal("duo", record.Game);
        Assert.Equal(DuoLobbyId, record.LobbyId);
        Assert.Equal(["b", "a"], record.Result.Placements.Select(p => p.Player.Username));
        Assert.Equal([1, 2], record.Result.Placements.Select(p => p.Placement));
        Assert.Empty(matches.ActiveMatchIds);
        Assert.Null(matches.GetMatchId("a"));
        Assert.Null(matches.GetMatchId("b"));

        // Duplicate disconnect and moves after end are no-ops.
        Assert.Null(await coordinator.DisconnectAsync(a));
        Assert.Null(await coordinator.DisconnectAsync(b));
        Assert.Null(await matches.ForwardMoveAsync(b, new object()));
        Assert.Equal(1, ((TestMatchBase)TestState.LastCreated!).Disconnects);
    }

    private static async Task AssertOwnsAtMostOneRoom(
        LobbyManager lobby, MatchManager matches, Session session)
    {
        var leave = await lobby.LeaveAsync(session);
        var move = await matches.ForwardMoveAsync(session, new object());
        Assert.False(leave is not null && move is not null);
    }

    [Fact]
    public async Task JoinVersusDisconnectNeverLeavesSessionInTwoRooms()
    {
        for (var i = 0; i < 25; i++)
        {
            var (lobby, matches, coordinator, _) = NewSystem();
            var session = S("racer");
            await lobby.JoinAsync(session, TrioLobbyId);

            using var start = new ManualResetEventSlim();
            var join = Task.Run(async () =>
            {
                start.Wait();
                return await lobby.JoinAsync(session, DuoLobbyId);
            });
            var disconnect = Task.Run(async () =>
            {
                start.Wait();
                return await coordinator.DisconnectAsync(session);
            });
            start.Set();

            await Task.WhenAll(join, disconnect).WaitAsync(TimeSpan.FromSeconds(5));
            await AssertOwnsAtMostOneRoom(lobby, matches, session);
        }
    }

    [Fact]
    public async Task JoinVersusMatchTransitionNeverLeavesSessionInTwoRooms()
    {
        for (var i = 0; i < 25; i++)
        {
            var (lobby, matches, _, _) = NewSystem();
            var a = S("a");
            var b = S("b");
            var c = S("c");
            await lobby.JoinAsync(a, TrioLobbyId);
            await lobby.JoinAsync(b, TrioLobbyId);

            using var start = new ManualResetEventSlim();
            var fill = Task.Run(async () =>
            {
                start.Wait();
                return await lobby.JoinAsync(c, TrioLobbyId);
            });
            var racer = Task.Run(async () =>
            {
                start.Wait();
                return await lobby.JoinAsync(a, DuoLobbyId);
            });
            start.Set();

            await Task.WhenAll(fill, racer).WaitAsync(TimeSpan.FromSeconds(5));
            await AssertOwnsAtMostOneRoom(lobby, matches, a);
        }
    }

    [Fact]
    public void StaleDisconnectDoesNotRemoveNewerSession()
    {
        var (_, _, _, sessions) = NewSystem();
        var old = S("c1");
        sessions.Add(old);
        Assert.Throws<InvalidOperationException>(() => sessions.Add(S("c1")));

        Assert.True(sessions.Remove(old));
        var newer = S("c1");
        sessions.Add(newer);

        Assert.False(sessions.Remove(old));
        Assert.Same(newer, sessions.Get("c1"));
        Assert.Equal(1, sessions.Count);
    }

    [Fact]
    public async Task JoinByGuidWorksForPublicAndPrivateLobbies()
    {
        var (lobby, _, _, _) = NewSystem();

        var publicJoin = await lobby.JoinAsync(S("pub"), Flex2LobbyId);
        Assert.Null(publicJoin.Rejection);
        var publicUpdate = Effect<LobbyUpdateEffect>(publicJoin.Effects);
        Assert.NotNull(publicUpdate);
        Assert.Equal(Flex2LobbyId, publicUpdate.Update.Id);
        Assert.False(publicUpdate.Update.IsPrivate);
        Assert.Equal("flex", publicUpdate.Update.GameType);

        var privateJoin = await lobby.JoinAsync(S("priv"), PrivateFlex4LobbyId);
        Assert.Null(privateJoin.Rejection);
        var privateUpdate = Effect<LobbyUpdateEffect>(privateJoin.Effects);
        Assert.NotNull(privateUpdate);
        Assert.Equal(PrivateFlex4LobbyId, privateUpdate.Update.Id);
        Assert.True(privateUpdate.Update.IsPrivate);
        Assert.Equal("Flex private (4 players)", privateUpdate.Update.Name);
    }

    [Fact]
    public async Task UnknownGuidIsRejected()
    {
        var (lobby, _, _, _) = NewSystem();

        var result = await lobby.JoinAsync(S("x"), Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));

        Assert.Equal("Unknown lobby", result.Rejection);
    }

    [Fact]
    public async Task DurniusStyleLobbiesStartOnlyAtConfiguredCapacity()
    {
        var (lobby, matches, _, _) = NewSystem();

        var a = S("a");
        var b = S("b");
        var c = S("c");
        var d = S("d");

        Assert.Null(Effect<ResponseEffect>((await lobby.JoinAsync(a, Flex3LobbyId)).Effects));
        Assert.Null(Effect<ResponseEffect>((await lobby.JoinAsync(b, Flex3LobbyId)).Effects));
        var third = await lobby.JoinAsync(c, Flex3LobbyId);
        var response = Effect<ResponseEffect>(third.Effects);
        Assert.NotNull(response);
        Assert.Equal(["a", "b", "c"], [.. TestState.LastOptions!.Select(p => p.ConnectionId)]);

        // 4-player lobby should not start at 3.
        Assert.Null(Effect<ResponseEffect>((await lobby.JoinAsync(S("p1"), Flex4LobbyId)).Effects));
        Assert.Null(Effect<ResponseEffect>((await lobby.JoinAsync(S("p2"), Flex4LobbyId)).Effects));
        Assert.Null(Effect<ResponseEffect>((await lobby.JoinAsync(S("p3"), Flex4LobbyId)).Effects));
        Assert.Null(matches.GetMatchId("p1"));
        var fourth = await lobby.JoinAsync(S("p4"), Flex4LobbyId);
        Assert.NotNull(Effect<ResponseEffect>(fourth.Effects));
        Assert.Equal(4, TestState.LastOptions!.Count);
    }

    [Fact]
    public async Task MultipleLobbiesForSameGameTypeCoexistIndependently()
    {
        var (lobby, matches, _, _) = NewSystem();

        var a = S("a");
        var b = S("b");
        await lobby.JoinAsync(a, Flex2LobbyId);
        await lobby.JoinAsync(b, Flex2LobbyId); // fills 2-player lobby

        // 3-player lobby of same game type is independent and still waiting.
        var c = S("c");
        var d = S("d");
        var cJoin = await lobby.JoinAsync(c, Flex3LobbyId);
        var dJoin = await lobby.JoinAsync(d, Flex3LobbyId);
        Assert.Null(Effect<ResponseEffect>(cJoin.Effects));
        Assert.Null(Effect<ResponseEffect>(dJoin.Effects));
        Assert.Null(matches.GetMatchId("c"));
        Assert.Null(matches.GetMatchId("d"));
        Assert.NotNull(matches.GetMatchId("a")); // from the 2-player lobby
    }

    [Fact]
    public async Task PrivateLobbyIsHiddenFromPublicListButJoinableById()
    {
        var (lobby, _, _, _) = NewSystem();

        var publicLobbies = await lobby.ListPublicAsync();

        Assert.DoesNotContain(publicLobbies, l => l.Id == PrivateFlex4LobbyId);
        Assert.Contains(publicLobbies, l => l.Id == Flex4LobbyId);

        var join = await lobby.JoinAsync(S("secret"), PrivateFlex4LobbyId);
        Assert.Null(join.Rejection);
        Assert.True(Effect<LobbyUpdateEffect>(join.Effects)!.Update.IsPrivate);
    }

    [Fact]
    public async Task ListLobbiesEndpointReturnsOnlyPublicLobbies()
    {
        var (lobby, _, _, _) = NewSystem();
        var controller = new LobbyController(lobby);

        var result = await controller.Get(null);

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsAssignableFrom<IEnumerable<LobbyListDto>>(ok.Value).ToList();
        Assert.DoesNotContain(items, l => l.IsPrivate);
        Assert.Contains(items, l => l.Id == DuoLobbyId && l.GameType == "duo" && l.Capacity == 2 && l.Name == "Duo (2 players)");
        Assert.Contains(items, l => l.Id == Flex3LobbyId && l.GameType == "flex" && l.Capacity == 3);
        Assert.All(items, l => Assert.False(l.IsPrivate));
    }

    [Fact]
    public async Task ListLobbiesEndpointCanFilterByGameType()
    {
        var (lobby, _, _, _) = NewSystem();
        var controller = new LobbyController(lobby);

        var result = await controller.Get("flex");

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsAssignableFrom<IEnumerable<LobbyListDto>>(ok.Value).ToList();
        Assert.NotEmpty(items);
        Assert.All(items, l => Assert.Equal("flex", l.GameType));
        Assert.DoesNotContain(items, l => l.Id == PrivateFlex4LobbyId);
    }

    [Fact]
    public void InvalidLobbyConfigIsRejected()
    {
        var registry = new MatchRegistry().Register<FlexibleMatch>("flex");
        var matches = new MatchManager(registry);

        Assert.Throws<ArgumentException>(() => new LobbyManager(registry, matches,
        [
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000001"), "flex", "bad", 1, false)
        ]));

        Assert.Throws<ArgumentException>(() => new LobbyManager(registry, matches,
        [
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000001"), "missing", "bad", 2, false)
        ]));

        Assert.Throws<ArgumentException>(() => new LobbyManager(registry, matches,
        [
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000001"), "flex", "a", 2, false),
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000001"), "flex", "b", 3, false)
        ]));
    }

    [Fact]
    public async Task CreatePrivateLobbyReturnsPrivateOwnedLobbyAndRejectsInvalidInput()
    {
        var (lobby, _, _, _) = NewSystem();

        var created = lobby.CreatePrivate(42, "flex", 3);

        Assert.Equal(201, created.StatusCode);
        Assert.NotNull(created.Value);
        Assert.NotEqual(Guid.Empty, created.Value!.Id);
        Assert.Equal("flex", created.Value.GameType);
        Assert.Equal(3, created.Value.Capacity);
        Assert.True(created.Value.IsPrivate);
        Assert.True(created.Value.IsOwner);
        Assert.Equal(0, created.Value.Count);
        Assert.Equal(0, created.Value.BuyIn);

        var paid = lobby.CreatePrivate(43, "duo", 2, 25);
        Assert.Equal(25, paid.Value!.BuyIn);
        Assert.Equal(400, lobby.CreatePrivate(44, "duo", 2, 10_001).StatusCode);
        Assert.Equal(400, lobby.CreatePrivate(44, "duo", 2, -1).StatusCode);

        var badType = lobby.CreatePrivate(42, "missing", 2);
        Assert.Equal(400, badType.StatusCode);

        var badCapacity = lobby.CreatePrivate(42, "duo", 3);
        Assert.Equal(400, badCapacity.StatusCode);

        var mine = await lobby.ListMineAsync(42);
        Assert.Contains(mine, l => l.Id == created.Value.Id);

        var publicLobbies = await lobby.ListPublicAsync();
        Assert.DoesNotContain(publicLobbies, l => l.Id == created.Value.Id);
    }

    [Fact]
    public async Task CancelPrivateLobbyByOwnerRemovesLobby()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "duo", 2).Value!;

        var cancel = await lobby.CancelAsync(7, created.Id);

        Assert.Null(cancel.Error);
        Assert.Equal("Unknown lobby", (await lobby.JoinAsync(S("late"), created.Id)).Rejection);
        Assert.DoesNotContain(await lobby.ListMineAsync(7), l => l.Id == created.Id);
    }

    [Fact]
    public async Task CancelPrivateLobbyByNonOwnerIsRejected()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "duo", 2).Value!;

        var cancel = await lobby.CancelAsync(99, created.Id);

        Assert.Equal(404, cancel.StatusCode);
        Assert.Null((await lobby.JoinAsync(S("ok"), created.Id)).Rejection);
    }

    [Fact]
    public async Task CancelWaitingPrivateLobbyDetachesMembersAndEmitsLobbyClosed()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "duo", 2).Value!;
        var waiting = S("waiting");

        var join = await lobby.JoinAsync(waiting, created.Id);
        Assert.Null(join.Rejection);

        var cancel = await lobby.CancelAsync(7, created.Id);

        Assert.Null(cancel.Error);
        var effects = cancel.Value!;
        Assert.Contains(effects.Items.OfType<LobbyClosedEffect>(), e => e.ConnectionId == "waiting" && e.Payload.LobbyId == created.Id);
        Assert.Contains(effects.Items.OfType<RemoveFromGroupEffect>(), e => e.ConnectionId == "waiting" && e.Group == created.Id.ToString());
        Assert.Null(waiting.Room);

        // Detached member can join another lobby afterwards.
        var rejoin = await lobby.JoinAsync(waiting, DuoLobbyId);
        Assert.Null(rejoin.Rejection);
    }

    [Fact]
    public async Task DisposablePrivateLobbyIsRemovedOnMatchStartButFixedLobbyRemainsReusable()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "duo", 2).Value!;
        var a = S("a");
        var b = S("b");

        Assert.Null((await lobby.JoinAsync(a, created.Id)).Rejection);
        Assert.Null((await lobby.JoinAsync(b, created.Id)).Rejection);

        // Disposable lobby is gone after match start.
        Assert.Equal("Unknown lobby", (await lobby.JoinAsync(S("late"), created.Id)).Rejection);
        Assert.DoesNotContain(await lobby.ListMineAsync(7), l => l.Id == created.Id);

        // Fixed public lobby is still reusable (existing behavior).
        var c = S("c");
        var d = S("d");
        var e = S("e");
        var f = S("f");
        Assert.Null((await lobby.JoinAsync(c, DuoLobbyId)).Rejection);
        Assert.Null((await lobby.JoinAsync(d, DuoLobbyId)).Rejection);
        Assert.Null((await lobby.JoinAsync(e, DuoLobbyId)).Rejection);
        Assert.Null((await lobby.JoinAsync(f, DuoLobbyId)).Rejection);
    }

    [Fact]
    public async Task HostLeavingDisposableLobbyDeletesLobbyAndNotifiesOthers()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "trio", 3).Value!;
        var host = new Session("host-conn", "host", 7);
        var guest = new Session("guest-conn", "guest", 8);

        Assert.Null((await lobby.JoinAsync(host, created.Id)).Rejection);
        Assert.Null((await lobby.JoinAsync(guest, created.Id)).Rejection);

        var effects = await lobby.LeaveAsync(host);

        Assert.NotNull(effects);
        Assert.Contains(effects!.Items.OfType<LobbyClosedEffect>(), e => e.ConnectionId == "host-conn" && e.Payload.Reason == "host_left" && e.Payload.LobbyId == created.Id);
        Assert.Contains(effects.Items.OfType<LobbyClosedEffect>(), e => e.ConnectionId == "guest-conn" && e.Payload.Reason == "host_left" && e.Payload.LobbyId == created.Id);
        Assert.Null(host.Room);
        Assert.Null(guest.Room);
        Assert.Equal("Unknown lobby", (await lobby.JoinAsync(S("late"), created.Id)).Rejection);
    }

    [Fact]
    public async Task HostLeavingDisposableLobbyAloneStillEmitsHostLeftClose()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "duo", 2).Value!;
        var host = new Session("host-conn", "host", 7);

        Assert.Null((await lobby.JoinAsync(host, created.Id)).Rejection);

        var effects = await lobby.LeaveAsync(host);

        Assert.NotNull(effects);
        Assert.Contains(effects!.Items.OfType<LobbyClosedEffect>(), e =>
            e.ConnectionId == "host-conn" &&
            e.Payload.Reason == "host_left" &&
            e.Payload.LobbyId == created.Id);
        Assert.Null(host.Room);
        Assert.Equal("Unknown lobby", (await lobby.JoinAsync(S("late"), created.Id)).Rejection);
    }

    [Fact]
    public async Task DisposableLobbyIsDeletedWhenLastPlayerLeaves()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "duo", 2).Value!;
        var guest = new Session("guest-conn", "guest", 8);

        Assert.Null((await lobby.JoinAsync(guest, created.Id)).Rejection);
        var effects = await lobby.LeaveAsync(guest);

        Assert.NotNull(effects);
        Assert.Null(guest.Room);
        Assert.Equal("Unknown lobby", (await lobby.JoinAsync(S("late"), created.Id)).Rejection);
        Assert.DoesNotContain(await lobby.ListMineAsync(7), l => l.Id == created.Id);
    }

    [Fact]
    public async Task GetLobbyReturnsLobbyByIdForJoinFlow()
    {
        var (lobby, _, _, _) = NewSystem();
        var created = lobby.CreatePrivate(7, "flex", 4).Value!;

        var found = await lobby.GetAsync(created.Id);
        Assert.NotNull(found);
        Assert.Equal("flex", found!.GameType);
        Assert.Equal(created.Id, found.Id);

        Assert.Null(await lobby.GetAsync(Guid.NewGuid()));
    }
}