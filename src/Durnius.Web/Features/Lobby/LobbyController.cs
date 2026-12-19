using Durnius.Web.Features.Multiplayer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Durnius.Web.Features.Lobby;

[ApiController]
public class LobbyController(LobbyManager lobbyManager) : ControllerBase
{
    [HttpGet("/api/lobbies")]
    [Authorize]
    public async Task<IActionResult> Get([FromQuery] string? gameType)
    {
        var lobbies = await lobbyManager.ListPublicAsync();

        if (!string.IsNullOrWhiteSpace(gameType))
        {
            lobbies = lobbies.Where(l => l.GameType == gameType).ToList();
        }

        return Ok(lobbies);
    }
}
