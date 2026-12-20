namespace Durnius.Web.Features.Multiplayer;

/// <summary>
/// A coordination scope. All room-local state is mutated under <see cref="Gate"/>.
/// </summary>
public abstract class Room
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
}

/// <summary>
/// A waiting room for one lobby instance. Fixed lobbies are reset to empty when
/// a match starts; disposable lobbies are removed on match start or cancellation.
/// </summary>
public sealed class LobbyRoom(
    Guid id,
    string gameType,
    string name,
    int capacity,
    bool isPrivate,
    int? createdByUserId = null,
    bool isDisposable = false,
    int buyIn = 0) : Room
{
    private readonly List<Session> _members = [];

    public Guid Id { get; } = id;
    public string GameType { get; } = gameType;
    public string Name { get; } = name;
    public int Capacity { get; } = capacity;
    public bool IsPrivate { get; } = isPrivate;
    public int? CreatedByUserId { get; } = createdByUserId;
    public bool IsDisposable { get; } = isDisposable;
    /// <summary>Gold each member pays to enter. Zero for free lobbies.</summary>
    public int BuyIn { get; } = buyIn;

    // Guarded by Gate.
    internal IReadOnlyList<Session> Members => _members;
    internal bool IsFull => _members.Count >= Capacity;
    internal bool Cancelled { get; set; }

    internal void Add(Session session) => _members.Add(session);
    internal bool Remove(Session session) => _members.Remove(session);
    internal void Clear() => _members.Clear();

    internal LobbyState State =>
        new(
            Id,
            GameType,
            Name,
            Capacity,
            _members.Count,
            _members.Select(m => new MatchPlayer(m.ConnectionId, m.Username)).ToList(),
            IsPrivate,
            BuyIn);
}

/// <summary>
/// An active match. Ownership of all players is published atomically with
/// registration, and the room is finalized at most once.
/// </summary>
public sealed class MatchRoom : Room
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Game { get; }
    public IMatch Match { get; }
    public IReadOnlyList<Session> Players { get; }
    /// <summary>Lobby the buy-in pot belongs to, if any.</summary>
    public Guid? LobbyId { get; }

    // Guarded by Gate.
    internal bool Finalized { get; set; }

    internal MatchRoom(
        IMatch match,
        IEnumerable<Session> players,
        string game,
        Guid? lobbyId = null)
    {
        Match = match;
        Players = players.ToList();
        Game = game;
        LobbyId = lobbyId;
    }
}
