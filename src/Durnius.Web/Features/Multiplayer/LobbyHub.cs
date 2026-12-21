using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Durnius.Web.Features.Multiplayer;

/// <summary>
/// Transport only: coordination state lives in the session store and managers.
/// </summary>
[Authorize]
public class LobbyHub(
    SessionStore sessions,
    LobbyManager lobby,
    MatchManager match,
    MultiplayerCoordinator coordinator,
    ChatManager chat,
    MatchHistoryRecorder matchHistory,
    BuyInService buyIns,
    BuyInLedger buyInLedger,
    ILogger<LobbyHub> logger) : Hub
{
    private readonly SessionStore _sessions = sessions;
    private readonly LobbyManager _lobby = lobby;
    private readonly MatchManager _match = match;
    private readonly MultiplayerCoordinator _coordinator = coordinator;
    private readonly ChatManager _chat = chat;
    private readonly MatchHistoryRecorder _matchHistory = matchHistory;
    private readonly BuyInService _buyIns = buyIns;
    private readonly BuyInLedger _buyInLedger = buyInLedger;
    private readonly ILogger<LobbyHub> _logger = logger;

    public override Task OnConnectedAsync()
    {
        var userIdClaim = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        int? userId = int.TryParse(userIdClaim, out var parsed) ? parsed : null;
        _sessions.Add(new Session(Context.ConnectionId, Context.User!.Identity!.Name!, userId));
        return base.OnConnectedAsync();
    }

    public async Task JoinLobby(string lobbyId)
    {
        if (!Guid.TryParse(lobbyId, out var id))
        {
            await Clients.Caller.SendAsync("JoinRejected", "Unknown lobby");
            return;
        }

        var session = _sessions.Get(Context);
        var info = await _lobby.GetAsync(id);
        var buyIn = info?.BuyIn ?? 0;
        var charged = false;

        if (buyIn > 0)
        {
            if (session.UserId is null)
            {
                await Clients.Caller.SendAsync(
                    "JoinRejected", "Log in to join a lobby with a buy-in.");
                return;
            }

            var charge = await _buyIns.ChargeAsync(session.UserId.Value, id, buyIn);
            if (!charge.Success)
            {
                await Clients.Caller.SendAsync("JoinRejected", charge.Error ?? "Buy-in failed.");
                return;
            }

            charged = charge.Charged;
        }

        var result = await _lobby.JoinAsync(session, id);

        if (result.Rejection is { } rejection)
        {
            // Only the call that actually deducted gold may give it back: a
            // concurrent retry from another tab is still a paid member.
            if (charged && session.UserId is { } userId)
            {
                await _buyIns.RefundAsync(userId, id);
            }

            await Clients.Caller.SendAsync("JoinRejected", rejection);
            return;
        }

        await Apply(result.Effects!);
    }

    public async Task LeaveLobby()
    {
        var session = _sessions.Get(Context);
        var effects = await _lobby.LeaveAsync(session);
        if (effects is not null)
        {
            await Apply(effects);
            await RefundClosedLobbyAsync(effects);
            await RefundLeavingMemberAsync(session, effects);
        }
    }

    public async Task<PrivateLobbyDto?> CreatePrivateLobby(
        string gameType, int capacity, int buyIn = 0)
    {
        var session = _sessions.Get(Context);
        var userId = session.UserId;
        if (userId is null)
        {
            throw new HubException("Unauthorized.");
        }

        // Reject an unaffordable buy-in before the lobby exists; otherwise the
        // failed join leaves an empty private lobby that blocks future creates.
        if (!await _buyIns.HasEnoughGoldAsync(userId.Value, buyIn))
        {
            throw new HubException("Not enough gold for this lobby's buy-in.");
        }

        var result = _lobby.CreatePrivate(userId.Value, gameType, capacity, buyIn);
        if (result.Error is not null)
        {
            throw new HubException(result.Error);
        }

        return result.Value;
    }

    public async Task CancelPrivateLobby(string lobbyId)
    {
        var session = _sessions.Get(Context);
        var userId = session.UserId;
        if (userId is null)
        {
            throw new HubException("Unauthorized.");
        }

        if (!Guid.TryParse(lobbyId, out var id))
        {
            throw new HubException("Lobby not found.");
        }

        var result = await _lobby.CancelAsync(userId.Value, id);
        if (result.Error is not null)
        {
            throw new HubException(result.Error);
        }

        if (result.Value is not null)
        {
            await Apply(result.Value);
            await RefundClosedLobbyAsync(result.Value);
        }
    }

    public Task<LobbyListDto?> GetLobby(string lobbyId)
    {
        if (!Guid.TryParse(lobbyId, out var id))
        {
            return Task.FromResult<LobbyListDto?>(null);
        }

        return _lobby.GetAsync(id);
    }

    public async Task MakeMove(object move)
    {
        var effects = await _match.ForwardMoveAsync(_sessions.Get(Context), move);
        if (effects is not null)
        {
            await Apply(effects);
        }
    }

    public async Task SendChat(string? text)
    {
        var result = await _chat.SendAsync(_sessions.Get(Context), text);
        if (result is null)
        {
            await Clients.Caller.SendAsync("ChatRejected", "Join a lobby or match to chat");
            return;
        }

        if (result.Rejection is { } rejection)
        {
            await Clients.Caller.SendAsync("ChatRejected", rejection);
            return;
        }

        await Clients.Group(result.Group!).SendAsync("ChatMessage", result.Message);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var session = _sessions.TryGet(Context.ConnectionId);
        if (session is not null)
        {
            var effects = await _coordinator.DisconnectAsync(session);

            if (effects is not null)
            {
                await Apply(effects);
                await RefundClosedLobbyAsync(effects);
                await RefundLeavingMemberAsync(session, effects);
            }

            _sessions.Remove(session);
            _chat.Forget(session.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }

    private async Task RefundClosedLobbyAsync(CoordinationEffects effects)
    {
        var closed = effects.Items
            .OfType<LobbyClosedEffect>()
            .FirstOrDefault(effect =>
                effect.Payload.Reason is "cancelled" or "host_left");

        if (closed is not null)
        {
            await _buyIns.RefundAllAsync(closed.Payload.LobbyId);
        }
    }

    private async Task RefundLeavingMemberAsync(Session session, CoordinationEffects effects)
    {
        if (session.UserId is not { } userId)
        {
            return;
        }

        var left = effects.Items
            .OfType<MemberLeftLobbyEffect>()
            .FirstOrDefault(effect => effect.ConnectionId == session.ConnectionId);

        if (left is not null)
        {
            // A no-op when the whole lobby was already refunded (host left).
            await _buyIns.RefundAsync(userId, left.LobbyId);
        }
    }

    private async Task Apply(CoordinationEffects effects)
    {
        foreach (var effect in effects.Items)
        {
            try
            {
                switch (effect)
                {
                    case AddToGroupEffect add:
                        await Groups.AddToGroupAsync(add.ConnectionId, add.Group);
                        break;
                    case RemoveFromGroupEffect remove:
                        await Groups.RemoveFromGroupAsync(remove.ConnectionId, remove.Group);
                        break;
                    case LobbyUpdateEffect update:
                        await Clients.Group(update.LobbyId).SendAsync("LobbyUpdate", update.Update);
                        break;
                    case ResponseEffect response:
                        await SendResponse(response);
                        break;
                    case RecordMatchEffect record:
                        var winner = record.Result.Placements
                            .FirstOrDefault(placement => placement.Placement == 1);
                        var payout = _buyInLedger.Settle(
                            record.LobbyId ?? Guid.Empty, winner?.Player.Username);
                        await _matchHistory.RecordAsync(
                            record.Game, record.Result.Placements, payout);
                        break;
                    case LobbyClosedEffect closed:
                        await Clients.Client(closed.ConnectionId).SendAsync("LobbyClosed", closed.Payload);
                        break;
                }
            }
            catch (Exception ex)
            {
                // Sends happen after state is committed; a failed send must not
                // roll back (or corrupt) coordination state.
                _logger.LogError(ex, "Failed to apply SignalR effect {Effect}.", effect);
            }
        }
    }

    private async Task SendResponse(ResponseEffect effect)
    {
        foreach (var message in effect.Response.Public)
        {
            await Clients.Group(effect.MatchId.ToString()).SendAsync(message.Method, message.Payload);
        }
        foreach (var (connectionId, message) in effect.Response.Private)
        {
            await Clients.Client(connectionId).SendAsync(message.Method, message.Payload);
        }
    }
}
