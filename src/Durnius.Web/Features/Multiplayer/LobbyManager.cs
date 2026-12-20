namespace Durnius.Web.Features.Multiplayer;

using System.Collections.Concurrent;

public record LobbyState(
    Guid Id,
    string GameType,
    string Name,
    int Capacity,
    int Count,
    IReadOnlyList<MatchPlayer> Players,
    bool IsPrivate,
    int BuyIn = 0);

public record LobbyUpdateDto
{
    public Guid Id { get; init; }
    public string Name { get; init; }
    public string GameType { get; init; }
    public int Capacity { get; init; }
    public int Count { get; init; }
    public IReadOnlyList<string> Players { get; init; }
    public bool IsPrivate { get; init; }
    public int BuyIn { get; init; }

    public LobbyUpdateDto(LobbyState state)
    {
        Id = state.Id;
        Name = state.Name;
        GameType = state.GameType;
        Capacity = state.Capacity;
        Count = state.Count;
        Players = state.Players.Select(player => player.Username).ToList();
        IsPrivate = state.IsPrivate;
        BuyIn = state.BuyIn;
    }
}

public record LobbyListDto(
    Guid Id,
    string Name,
    string GameType,
    int Capacity,
    int Count,
    bool IsPrivate,
    int BuyIn = 0);

public sealed record LobbyInstanceConfig(
    Guid Id,
    string GameType,
    string Name,
    int Capacity,
    bool IsPrivate,
    int? CreatedByUserId = null,
    bool IsDisposable = false,
    int BuyIn = 0);

public sealed record CreatePrivateLobbyRequest(string GameType, int Capacity);

public sealed record PrivateLobbyDto(
    Guid Id,
    string Name,
    string GameType,
    int Capacity,
    int Count,
    bool IsPrivate,
    bool IsOwner,
    int BuyIn = 0);

public sealed record LobbyClosedDto(Guid LobbyId, string Reason);

public sealed record LobbyOperationResult<T>(T? Value, string? Error, int StatusCode)
{
    public static LobbyOperationResult<T> Ok(T value) => new(value, null, 200);
    public static LobbyOperationResult<T> Created(T value) => new(value, null, 201);
    public static LobbyOperationResult<T> Fail(string error, int statusCode) => new(default, error, statusCode);
}

public sealed record JoinResult(string? Rejection, CoordinationEffects? Effects)
{
    public static JoinResult Rejected(string reason) => new(reason, null);
    public static JoinResult Accepted(CoordinationEffects effects) => new(null, effects);
}

/// <summary>
/// Owns lobby rooms and the atomic lobby-to-match transition.
/// </summary>
/// <remarks>
/// Lock order: lobby gate, then session gate. During a transition the new
/// match gate and the remaining member session gates are acquired while still
/// holding the lobby gate; because room actions always take their room gate
/// before a session gate, no member can hold a session gate while waiting for
/// this lobby gate.
/// </remarks>
public sealed class LobbyManager
{
    /// <summary>Upper bound for a host-chosen buy-in, so a typo cannot drain an account.</summary>
    public const int MaxBuyIn = 10_000;

    private readonly MatchRegistry _matchRegistry;
    private readonly MatchManager _matches;
    private readonly ConcurrentDictionary<Guid, LobbyRoom> _lobbies = new();
    private readonly object _registryGate = new();

    public LobbyManager(
        MatchRegistry matchRegistry,
        MatchManager matches,
        IEnumerable<LobbyInstanceConfig> instances)
    {
        _matchRegistry = matchRegistry;
        _matches = matches;

        foreach (var instance in instances)
        {
            if (_lobbies.ContainsKey(instance.Id))
            {
                throw new ArgumentException($"Duplicate lobby id '{instance.Id}'.", nameof(instances));
            }

            if (!matchRegistry.TryGetDefinition(instance.GameType, out var definition))
            {
                throw new ArgumentException(
                    $"Unknown game type '{instance.GameType}' for lobby '{instance.Id}'.",
                    nameof(instances));
            }

            if (instance.Capacity < definition.MinPlayers || instance.Capacity > definition.MaxPlayers)
            {
                throw new ArgumentException(
                    $"Lobby '{instance.Id}' capacity {instance.Capacity} is not allowed for game type '{instance.GameType}' ({definition.MinPlayers}-{definition.MaxPlayers}).",
                    nameof(instances));
            }

            _lobbies[instance.Id] = new LobbyRoom(
                instance.Id,
                instance.GameType,
                instance.Name,
                instance.Capacity,
                instance.IsPrivate,
                instance.CreatedByUserId,
                instance.IsDisposable,
                instance.BuyIn);
        }
    }

    public async Task<JoinResult> JoinAsync(Session session, Guid lobbyId)
    {
        if (!_lobbies.TryGetValue(lobbyId, out var lobby))
        {
            return JoinResult.Rejected("Unknown lobby");
        }

        await lobby.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await session.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (lobby.Cancelled || !_lobbies.ContainsKey(lobbyId))
                {
                    return JoinResult.Rejected("Unknown lobby");
                }
                if (session.Room is MatchRoom)
                {
                    return JoinResult.Rejected("Already in a match");
                }
                if (session.Room is not null)
                {
                    return JoinResult.Rejected("Already in another lobby");
                }
                if (lobby.Members.Any(m => m.Username == session.Username))
                {
                    return JoinResult.Rejected("Already in this lobby");
                }

                var players = lobby.Members.Append(session).ToList();
                var startsMatch = players.Count >= lobby.Capacity;

                // Create first so an invalid match definition cannot leave a
                // half-completed join behind.
                MatchRoom? room = null;
                Response? initialResponse = null;
                if (startsMatch)
                {
                    (room, initialResponse) = _matches.Create(lobby.GameType, players, lobby.Id);
                }

                lobby.Add(session);
                session.Room = lobby;

                var effects = new CoordinationEffects();
                var group = lobby.Id.ToString();
                effects.AddToGroup(session.ConnectionId, group);
                effects.LobbyUpdated(lobby.State);

                if (startsMatch)
                {
                    await TransitionToMatchAsync(lobby, session, room!, initialResponse!, players, effects)
                        .ConfigureAwait(false);
                }

                return JoinResult.Accepted(effects);
            }
            finally
            {
                session.Gate.Release();
            }
        }
        finally
        {
            lobby.Gate.Release();
        }
    }

    public Task<CoordinationEffects?> LeaveAsync(Session session) =>
        session.RunInRoomAsync<LobbyRoom, CoordinationEffects>(lobby => LeaveInRoomAsync(session, lobby));

    public async Task<IReadOnlyList<LobbyListDto>> ListPublicAsync()
    {
        var result = new List<LobbyListDto>();
        foreach (var lobby in _lobbies.Values)
        {
            if (lobby.IsPrivate)
            {
                continue;
            }

            await lobby.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (lobby.Cancelled)
                {
                    continue;
                }

                result.Add(new LobbyListDto(
                    lobby.Id,
                    lobby.Name,
                    lobby.GameType,
                    lobby.Capacity,
                    lobby.Members.Count,
                    lobby.IsPrivate,
                    lobby.BuyIn));
            }
            finally
            {
                lobby.Gate.Release();
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<PrivateLobbyDto>> ListMineAsync(int userId)
    {
        var result = new List<PrivateLobbyDto>();
        foreach (var lobby in _lobbies.Values)
        {
            if (lobby.CreatedByUserId != userId || !lobby.IsDisposable)
            {
                continue;
            }

            await lobby.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (lobby.Cancelled)
                {
                    continue;
                }

                result.Add(new PrivateLobbyDto(
                    lobby.Id,
                    lobby.Name,
                    lobby.GameType,
                    lobby.Capacity,
                    lobby.Members.Count,
                    lobby.IsPrivate,
                    IsOwner: true,
                    BuyIn: lobby.BuyIn));
            }
            finally
            {
                lobby.Gate.Release();
            }
        }

        return result;
    }

    public async Task<LobbyListDto?> GetAsync(Guid lobbyId)
    {
        if (!_lobbies.TryGetValue(lobbyId, out var lobby))
        {
            return null;
        }

        await lobby.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (lobby.Cancelled)
            {
                return null;
            }

            return new LobbyListDto(
                lobby.Id,
                lobby.Name,
                lobby.GameType,
                lobby.Capacity,
                lobby.Members.Count,
                lobby.IsPrivate,
                lobby.BuyIn);
        }
        finally
        {
            lobby.Gate.Release();
        }
    }

    public LobbyOperationResult<PrivateLobbyDto> CreatePrivate(
        int userId, string gameType, int capacity, int buyIn = 0)
    {
        if (buyIn < 0 || buyIn > MaxBuyIn)
        {
            return LobbyOperationResult<PrivateLobbyDto>.Fail(
                $"Buy-in must be between 0 and {MaxBuyIn} gold.", 400);
        }

        if (string.IsNullOrWhiteSpace(gameType))
        {
            return LobbyOperationResult<PrivateLobbyDto>.Fail("Game type is required.", 400);
        }

        if (!_matchRegistry.TryGetDefinition(gameType, out var definition))
        {
            return LobbyOperationResult<PrivateLobbyDto>.Fail("Unknown game type.", 400);
        }

        if (capacity < definition.MinPlayers || capacity > definition.MaxPlayers)
        {
            return LobbyOperationResult<PrivateLobbyDto>.Fail(
                $"Capacity must be between {definition.MinPlayers} and {definition.MaxPlayers} for '{gameType}'.",
                400);
        }

        lock (_registryGate)
        {
            var existing = _lobbies.Values.FirstOrDefault(l =>
                l.IsDisposable && l.CreatedByUserId == userId && !l.Cancelled);
            if (existing is not null)
            {
                return LobbyOperationResult<PrivateLobbyDto>.Fail(
                    "You already have a private lobby.",
                    409);
            }

            var id = Guid.NewGuid();
            var name = $"{FormatGameTypeName(gameType)} private ({capacity} players)";
            var lobby = new LobbyRoom(
                id,
                gameType,
                name,
                capacity,
                isPrivate: true,
                createdByUserId: userId,
                isDisposable: true,
                buyIn);

            if (!_lobbies.TryAdd(id, lobby))
            {
                return LobbyOperationResult<PrivateLobbyDto>.Fail("Could not create lobby.", 500);
            }

            return LobbyOperationResult<PrivateLobbyDto>.Created(new PrivateLobbyDto(
                id,
                name,
                gameType,
                capacity,
                0,
                true,
                IsOwner: true,
                BuyIn: buyIn));
        }
    }

    public async Task<LobbyOperationResult<CoordinationEffects?>> CancelAsync(int userId, Guid lobbyId)
    {
        if (!_lobbies.TryGetValue(lobbyId, out var lobby))
        {
            return LobbyOperationResult<CoordinationEffects?>.Fail("Lobby not found.", 404);
        }

        await lobby.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_lobbies.TryGetValue(lobbyId, out var current) || !ReferenceEquals(current, lobby) || lobby.Cancelled)
            {
                return LobbyOperationResult<CoordinationEffects?>.Fail("Lobby not found.", 404);
            }

            if (!lobby.IsDisposable || lobby.CreatedByUserId != userId)
            {
                // Hide existence/ownership details for non-owners and non-cancellable lobbies.
                return LobbyOperationResult<CoordinationEffects?>.Fail("Lobby not found.", 404);
            }

            var effects = new CoordinationEffects();
            var group = lobby.Id.ToString();
            var members = lobby.Members.OrderBy(p => p.ConnectionId, StringComparer.Ordinal).ToList();
            var held = new List<Session>();
            try
            {
                foreach (var member in members)
                {
                    await member.Gate.WaitAsync().ConfigureAwait(false);
                    held.Add(member);
                }

                foreach (var member in members)
                {
                    if (ReferenceEquals(member.Room, lobby))
                    {
                        lobby.Remove(member);
                        member.Room = null;
                        effects.RemoveFromGroup(member.ConnectionId, group);
                        effects.LobbyClosed(member.ConnectionId, lobby.Id, "cancelled");
                    }
                }

                lobby.Cancelled = true;
                _lobbies.TryRemove(new KeyValuePair<Guid, LobbyRoom>(lobby.Id, lobby));
            }
            finally
            {
                for (var i = held.Count - 1; i >= 0; i--)
                {
                    held[i].Gate.Release();
                }
            }

            return LobbyOperationResult<CoordinationEffects?>.Ok(effects);
        }
        finally
        {
            lobby.Gate.Release();
        }
    }

    // Caller holds lobby.Gate and session.Gate.
    internal async Task<CoordinationEffects> LeaveInRoomAsync(Session session, LobbyRoom lobby)
    {
        var group = lobby.Id.ToString();
        var effects = new CoordinationEffects();

        var isHostLeaving = lobby.IsDisposable
            && lobby.CreatedByUserId is not null
            && session.UserId == lobby.CreatedByUserId;

        if (isHostLeaving)
        {
            // Host leaving before match start cancels the private lobby.
            lobby.Remove(session);
            session.Room = null;
            effects.RemoveFromGroup(session.ConnectionId, group);
            effects.LobbyClosed(session.ConnectionId, lobby.Id, "host_left");

            var others = lobby.Members
                .Where(m => !ReferenceEquals(m, session))
                .OrderBy(m => m.ConnectionId, StringComparer.Ordinal)
                .ToList();
            var held = new List<Session>();
            try
            {
                foreach (var member in others)
                {
                    await member.Gate.WaitAsync().ConfigureAwait(false);
                    held.Add(member);
                }

                foreach (var member in others)
                {
                    if (ReferenceEquals(member.Room, lobby))
                    {
                        lobby.Remove(member);
                        member.Room = null;
                        effects.RemoveFromGroup(member.ConnectionId, group);
                        effects.LobbyClosed(member.ConnectionId, lobby.Id, "host_left");
                    }
                }

                lobby.Cancelled = true;
                _lobbies.TryRemove(new KeyValuePair<Guid, LobbyRoom>(lobby.Id, lobby));
            }
            finally
            {
                for (var i = held.Count - 1; i >= 0; i--)
                {
                    held[i].Gate.Release();
                }
            }

            return effects;
        }

        lobby.Remove(session);
        session.Room = null;
        effects.RemoveFromGroup(session.ConnectionId, group);
        effects.MemberLeft(session.ConnectionId, lobby.Id);

        if (lobby.IsDisposable && lobby.Members.Count == 0)
        {
            lobby.Cancelled = true;
            _lobbies.TryRemove(new KeyValuePair<Guid, LobbyRoom>(lobby.Id, lobby));
            return effects;
        }

        effects.LobbyUpdated(lobby.State);
        return effects;
    }

    private static string FormatGameTypeName(string gameType) =>
        string.IsNullOrEmpty(gameType)
            ? gameType
            : char.ToUpperInvariant(gameType[0]) + gameType[1..];

    // Caller holds lobby.Gate and joiner.Gate.
    private async Task TransitionToMatchAsync(
        LobbyRoom lobby,
        Session joiner,
        MatchRoom room,
        Response initialResponse,
        IReadOnlyList<Session> players,
        CoordinationEffects effects)
    {
        await room.Gate.WaitAsync().ConfigureAwait(false);
        var held = new List<Session>();
        try
        {
            // Deterministic order; the joiner's gate is already held by the caller.
            foreach (var player in players.OrderBy(p => p.ConnectionId, StringComparer.Ordinal))
            {
                if (ReferenceEquals(player, joiner))
                {
                    continue;
                }

                await player.Gate.WaitAsync().ConfigureAwait(false);
                held.Add(player);
            }

            // Publish room ownership while nobody can discover the match
            // through a partially initialized registration.
            foreach (var player in players)
            {
                player.Room = room;
            }

            if (lobby.IsDisposable)
            {
                lobby.Cancelled = true;
                _lobbies.TryRemove(new KeyValuePair<Guid, LobbyRoom>(lobby.Id, lobby));
            }
            else
            {
                lobby.Clear();
            }

            _matches.Publish(room);

            var group = lobby.Id.ToString();
            foreach (var player in players)
            {
                effects.RemoveFromGroup(player.ConnectionId, group);
                effects.AddToGroup(player.ConnectionId, room.Id.ToString());
            }
            effects.SendResponse(room.Id, initialResponse);
        }
        finally
        {
            for (var i = held.Count - 1; i >= 0; i--)
            {
                held[i].Gate.Release();
            }
            room.Gate.Release();
        }
    }
}
