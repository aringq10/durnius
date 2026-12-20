namespace Durnius.Web.Features.Multiplayer;

/// <summary>
/// Winner's share of one lobby's buy-in pot.
/// </summary>
/// <param name="WinnerUsername">Username of the player in first place.</param>
/// <param name="Amount">Total gold collected from every member.</param>
public sealed record BuyInPayout(string WinnerUsername, int Amount);

/// <summary>
/// In-memory ownership of buy-in pots and paid entries.
/// </summary>
/// <remarks>
/// A single lock guards both maps. An entry stays reserved while the player is
/// in the lobby so a reconnect or a retried join cannot charge them twice.
/// Leaving during the lobby phase, a rejected join, or a cancelled lobby
/// releases that player's entry; only entries still in the pot when the match
/// starts are paid to the winner ("winner takes all"). Like lobbies and
/// matches, this state is lost on restart.
/// </remarks>
public sealed class BuyInLedger
{
    private sealed class Pot
    {
        public Dictionary<int, int> Contributions { get; } = [];
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Pot> _pots = [];
    private readonly HashSet<(Guid LobbyId, int UserId)> _paid = [];

    /// <summary>
    /// Records a charge. Returns false when this user already paid for this
    /// lobby, meaning the caller must skip the gold deduction.
    /// </summary>
    public bool TryReserve(Guid lobbyId, int userId, int amount)
    {
        lock (_gate)
        {
            if (!_paid.Add((lobbyId, userId)))
            {
                return false;
            }

            if (!_pots.TryGetValue(lobbyId, out var pot))
            {
                pot = new Pot();
                _pots[lobbyId] = pot;
            }

            pot.Contributions[userId] = amount;
            return true;
        }
    }

    /// <summary>Returns the gold to refund when a player leaves the lobby, if any.</summary>
    public int Release(Guid lobbyId, int userId)
    {
        lock (_gate)
        {
            if (!_paid.Remove((lobbyId, userId)) ||
                !_pots.TryGetValue(lobbyId, out var pot) ||
                !pot.Contributions.Remove(userId, out var amount))
            {
                return 0;
            }

            if (pot.Contributions.Count == 0)
            {
                _pots.Remove(lobbyId);
            }

            return amount;
        }
    }

    /// <summary>
    /// Closes the pot and returns what the first-place player should receive.
    /// Returns null when there is nothing to pay or no known winner.
    /// </summary>
    public BuyInPayout? Settle(Guid lobbyId, string? winnerUsername)
    {
        lock (_gate)
        {
            if (!_pots.Remove(lobbyId, out var pot) || string.IsNullOrEmpty(winnerUsername))
            {
                return null;
            }

            foreach (var userId in pot.Contributions.Keys)
            {
                _paid.Remove((lobbyId, userId));
            }

            var amount = pot.Contributions.Values.Sum();
            return amount > 0 ? new BuyInPayout(winnerUsername, amount) : null;
        }
    }

    /// <summary>
    /// Closes the pot without a winner and returns each contribution so the
    /// caller can credit the accounts back (e.g. the host cancelled the lobby).
    /// </summary>
    public IReadOnlyDictionary<int, int> RefundAll(Guid lobbyId)
    {
        lock (_gate)
        {
            if (!_pots.Remove(lobbyId, out var pot))
            {
                return new Dictionary<int, int>();
            }

            foreach (var userId in pot.Contributions.Keys)
            {
                _paid.Remove((lobbyId, userId));
            }

            return new Dictionary<int, int>(pot.Contributions);
        }
    }
}
