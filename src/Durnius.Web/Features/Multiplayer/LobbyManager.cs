namespace Durnius.Web.Features.Multiplayer;

public record LobbyState(
    Guid Id,
    string GameType,
    string Name,
    int Capacity,
    int Count,
    IReadOnlyList<MatchPlayer> Players,
    bool IsPrivate);

public record LobbyUpdateDto
{
    public Guid Id { get; init; }
    public string Name { get; init; }
    public string GameType { get; init; }
    public int Capacity { get; init; }
    public int Count { get; init; }
    public IReadOnlyList<string> Players { get; init; }
    public bool IsPrivate { get; init; }

    public LobbyUpdateDto(LobbyState state)
    {
        Id = state.Id;
        Name = state.Name;
        GameType = state.GameType;
        Capacity = state.Capacity;
        Count = state.Count;
        Players = state.Players.Select(player => player.Username).ToList();
        IsPrivate = state.IsPrivate;
    }
}

public record LobbyListDto(
    Guid Id,
    string Name,
    string GameType,
    int Capacity,
    int Count,
    bool IsPrivate);

public sealed record LobbyInstanceConfig(
    Guid Id,
    string GameType,
    string Name,
    int Capacity,
    bool IsPrivate);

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
    private readonly MatchManager _matches;
    private readonly Dictionary<Guid, LobbyRoom> _lobbies = [];

    public LobbyManager(
        MatchRegistry matchRegistry,
        MatchManager matches,
        IEnumerable<LobbyInstanceConfig> instances)
    {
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
                instance.IsPrivate);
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
                    (room, initialResponse) = _matches.Create(lobby.GameType, players);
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
                result.Add(new LobbyListDto(
                    lobby.Id,
                    lobby.Name,
                    lobby.GameType,
                    lobby.Capacity,
                    lobby.Members.Count,
                    lobby.IsPrivate));
            }
            finally
            {
                lobby.Gate.Release();
            }
        }

        return result;
    }

    // Caller holds lobby.Gate and session.Gate.
    internal Task<CoordinationEffects> LeaveInRoomAsync(Session session, LobbyRoom lobby)
    {
        lobby.Remove(session);
        session.Room = null;

        var effects = new CoordinationEffects();
        var group = lobby.Id.ToString();
        effects.RemoveFromGroup(session.ConnectionId, group);
        effects.LobbyUpdated(lobby.State);
        return Task.FromResult(effects);
    }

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
            lobby.Clear();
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
