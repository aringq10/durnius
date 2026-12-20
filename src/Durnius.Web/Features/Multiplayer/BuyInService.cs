using Durnius.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Durnius.Web.Features.Multiplayer;

/// <summary>
/// Outcome of an attempt to charge a buy-in. <see cref="Charged"/> is true only
/// when this particular call deducted the gold, so only that caller may refund.
/// </summary>
public sealed record BuyInChargeResult(bool Success, bool Charged, string? Error)
{
    public static BuyInChargeResult Ok(bool charged = false) => new(true, charged, null);
    public static BuyInChargeResult Failed(string error) => new(false, false, error);
}

/// <summary>
/// Gold side of buy-ins. All balance changes are conditional SQL updates, so
/// two concurrent spends cannot overdraw an account. Reservation/deduplication
/// lives in <see cref="BuyInLedger"/>; this service only touches the database.
/// </summary>
public sealed class BuyInService(AppDbContext db, BuyInLedger ledger)
{
    private readonly AppDbContext _db = db;
    private readonly BuyInLedger _ledger = ledger;

    /// <summary>Checks whether the player can cover a buy-in before a lobby is created.</summary>
    public Task<bool> HasEnoughGoldAsync(
        int userId, int amount, CancellationToken cancellationToken = default) =>
        amount <= 0
            ? Task.FromResult(true)
            : _db.Users.AnyAsync(
                user => user.Id == userId && user.Gold >= amount, cancellationToken);

    /// <summary>
    /// Charges the player once for the lobby. A player whose entry is already
    /// reserved (reconnect, retried join) is a no-op success.
    /// </summary>
    public async Task<BuyInChargeResult> ChargeAsync(
        int userId, Guid lobbyId, int amount, CancellationToken cancellationToken = default)
    {
        if (amount <= 0)
        {
            return BuyInChargeResult.Ok();
        }

        if (!_ledger.TryReserve(lobbyId, userId, amount))
        {
            // Already paid, e.g. a reconnect or a retried join.
            return BuyInChargeResult.Ok();
        }

        // The row count doubles as the balance check: gold can only be taken
        // while it covers the buy-in, so a concurrent spend cannot overdraw.
        var deducted = await _db.Users
            .Where(user => user.Id == userId && user.Gold >= amount)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.Gold, user => user.Gold - amount),
                cancellationToken);

        if (deducted == 0)
        {
            _ledger.Release(lobbyId, userId);
            return BuyInChargeResult.Failed("Not enough gold for this lobby's buy-in.");
        }

        return BuyInChargeResult.Ok(charged: true);
    }

    /// <summary>Returns a single entry's gold and drops its reservation.</summary>
    public async Task RefundAsync(
        int userId, Guid lobbyId, CancellationToken cancellationToken = default)
    {
        var amount = _ledger.Release(lobbyId, userId);
        await CreditAsync(userId, amount, cancellationToken);
    }

    /// <summary>Refunds every entry in a lobby that never started a match.</summary>
    public async Task RefundAllAsync(
        Guid lobbyId, CancellationToken cancellationToken = default)
    {
        var contributions = _ledger.RefundAll(lobbyId);
        if (contributions.Count == 0)
        {
            return;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var (userId, amount) in contributions)
        {
            await CreditAsync(userId, amount, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task CreditAsync(int userId, int amount, CancellationToken cancellationToken)
    {
        if (amount <= 0)
        {
            return;
        }

        await _db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.Gold, user => user.Gold + amount),
                cancellationToken);
    }
}
