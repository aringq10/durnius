using System.Security.Claims;
using Durnius.Web.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Durnius.Web.Features.Skins;

[ApiController]
[Authorize]
public class SkinsController(ISkinService skinService) : ControllerBase
{
    private readonly ISkinService _skinService = skinService;

    [HttpGet("/api/skins")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var skins = await _skinService.GetSkinsAsync(userId, cancellationToken);
        return Ok(skins);
    }

    [HttpPost("/api/skins/{id:int}/buy")]
    public async Task<IActionResult> Buy(int id, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await _skinService.BuyAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("/api/skins/{id:int}/equip")]
    public async Task<IActionResult> Equip(int id, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await _skinService.EquipAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("/api/skins/unequip")]
    public async Task<IActionResult> Unequip(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await _skinService.UnequipAsync(userId, cancellationToken);

        return result.Match<IActionResult>(
            _ => NoContent(),
            (error, messages) => ToErrorResult(error, messages));
    }

    private bool TryGetUserId(out int userId)
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(claim, out userId);
    }

    private IActionResult ToActionResult(ServiceResult<SkinDto, SkinError> result)
    {
        return result.Match<IActionResult>(
            skin => Ok(skin),
            (error, messages) => ToErrorResult(error, messages));
    }

    private IActionResult ToErrorResult(SkinError error, IReadOnlyList<string> messages)
    {
        var body = new { errors = messages };

        return error switch
        {
            // 404 for a skin the catalogue does not have, 409 for ownership
            // conflicts, 402-style rejection for a too-small balance.
            SkinError.SkinNotFound => NotFound(body),
            SkinError.UserNotFound => NotFound(body),
            SkinError.AlreadyOwned => Conflict(body),
            SkinError.NotOwned => Conflict(body),
            SkinError.InsufficientGold => StatusCode(
                StatusCodes.Status402PaymentRequired, body),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }
}
