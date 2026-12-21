using Durnius.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Durnius.Web.Features.Multiplayer;

/// <summary>
/// Persists a finished match and one <see cref="MatchParticipant"/> per player.
/// The number of placements depends on the game, so games with more than two
/// players (up to eight) can use the same path as Karas.
/// </summary>
public class MatchHistoryRecorder(AppDbContext db, ILogger<MatchHistoryRecorder> logger)
{
    private readonly AppDbContext _db = db;
    private readonly ILogger<MatchHistoryRecorder> _logger = logger;

    /// <summary>
    /// Records the match and, when the lobby had a buy-in, pays the pot to the
    /// winner in the same transaction so history and gold cannot disagree.
    /// </summary>
    public async Task RecordAsync(
        string game,
        IReadOnlyList<MatchPlacement> placements,
        BuyInPayout? payout = null)
    {
        var usernames = placements
            .Select(placement => placement.Player.Username)
            .Concat(payout is null ? [] : [payout.WinnerUsername])
            .Distinct()
            .ToArray();

        var users = await _db.Users
            .AsNoTracking()
            .Where(user => usernames.Contains(user.Username))
            .ToDictionaryAsync(user => user.Username);

        var participants = new List<MatchParticipant>();
        foreach (var placement in placements)
        {
            if (!users.TryGetValue(placement.Player.Username, out var user))
            {
                _logger.LogWarning(
                    "Cannot store match participant {Username}: user not found.",
                    placement.Player.Username);
                continue;
            }

            participants.Add(new MatchParticipant
            {
                UserId = user.Id,
                Placement = placement.Placement
            });
        }

        if (participants.Count == 0)
        {
            _logger.LogWarning("Skipping {Game} match history: no known participants.", game);
            if (payout is null)
            {
                return;
            }
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();

        if (payout is not null)
        {
            if (users.TryGetValue(payout.WinnerUsername, out var winner))
            {
                await _db.Users
                    .Where(user => user.Id == winner.Id)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(
                        user => user.Gold, user => user.Gold + payout.Amount));
            }
            else
            {
                _logger.LogWarning(
                    "Cannot pay buy-in pot: winner {Username} was not found.",
                    payout.WinnerUsername);
            }
        }

        if (participants.Count > 0)
        {
            _db.MatchHistories.Add(new MatchHistory
            {
                GameType = game,
                MatchDate = DateTime.UtcNow,
                Participants = participants
            });
        }

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
