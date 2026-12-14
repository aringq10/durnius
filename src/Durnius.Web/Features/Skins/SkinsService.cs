using Durnius.Web.Common;
using Durnius.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Durnius.Web.Features.Skins;

public interface ISkinService
{
    Task<IReadOnlyList<SkinDto>> GetSkinsAsync(
        int userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<SkinDto, SkinError>> BuyAsync(
        int userId, int skinId, CancellationToken cancellationToken = default);
    Task<ServiceResult<SkinDto, SkinError>> EquipAsync(
        int userId, int skinId, CancellationToken cancellationToken = default);
    Task<ServiceResult<bool, SkinError>> UnequipAsync(
        int userId, CancellationToken cancellationToken = default);
}

public enum SkinError
{
    SkinNotFound,
    AlreadyOwned,
    InsufficientGold,
    NotOwned,
    UserNotFound
}

public sealed record SkinDto(int Id, string Name, int Price, bool Owned, bool Equipped);

public class SkinService(AppDbContext db) : ISkinService
{
    private readonly AppDbContext _db = db;

    public async Task<IReadOnlyList<SkinDto>> GetSkinsAsync(
        int userId, CancellationToken cancellationToken = default)
    {
        return await _db.Skins
            .AsNoTracking()
            .OrderBy(skin => skin.Id)
            .Select(skin => new SkinDto(
                skin.Id,
                skin.Name,
                skin.Price,
                _db.UserSkins.Any(us =>
                    us.UserId == userId && us.SkinId == skin.Id),
                _db.Users.Any(user =>
                    user.Id == userId && user.CurrentSkinId == skin.Id)))
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResult<SkinDto, SkinError>> BuyAsync(
        int userId, int skinId, CancellationToken cancellationToken = default)
    {
        var skin = await _db.Skins
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == skinId, cancellationToken);

        if (skin is null)
        {
            return Failure<SkinDto>(SkinError.SkinNotFound, "That skin does not exist.");
        }

        if (await _db.Users.AnyAsync(u => u.Id == userId, cancellationToken) == false)
        {
            return Failure<SkinDto>(SkinError.UserNotFound, "The account could not be found.");
        }

        if (await _db.UserSkins.AnyAsync(
                us => us.UserId == userId && us.SkinId == skinId, cancellationToken))
        {
            return Failure<SkinDto>(SkinError.AlreadyOwned, "You already own this skin.");
        }

        // The row count doubles as the balance check: the gold can only drop
        // while it covers the price, so a concurrent spend cannot overdraw.
        await using var transaction =
            await _db.Database.BeginTransactionAsync(cancellationToken);

        var deducted = await _db.Users
            .Where(user => user.Id == userId && user.Gold >= skin.Price)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    user => user.Gold, user => user.Gold - skin.Price),
                cancellationToken);

        if (deducted == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure<SkinDto>(
                SkinError.InsufficientGold, "Not enough gold for this skin.");
        }

        _db.UserSkins.Add(new UserSkin { UserId = userId, SkinId = skinId });

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The composite primary key rejected a duplicate: another request
            // bought the same skin between our check and the insert. The gold
            // deduction above is part of the same transaction, so rolling back
            // also returns the gold.
            await transaction.RollbackAsync(cancellationToken);
            return Failure<SkinDto>(SkinError.AlreadyOwned, "You already own this skin.");
        }

        await transaction.CommitAsync(cancellationToken);

        var owned = await _db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.Gold, user.CurrentSkinId })
            .SingleAsync(cancellationToken);

        return ServiceResult<SkinDto, SkinError>.Success(
            ToDto(skin, owned: true, equipped: owned.CurrentSkinId == skin.Id));
    }

    public async Task<ServiceResult<SkinDto, SkinError>> EquipAsync(
        int userId, int skinId, CancellationToken cancellationToken = default)
    {
        var skin = await _db.Skins
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == skinId, cancellationToken);

        if (skin is null)
        {
            return Failure<SkinDto>(SkinError.SkinNotFound, "That skin does not exist.");
        }

        var ownsSkin = await _db.UserSkins.AnyAsync(
            us => us.UserId == userId && us.SkinId == skinId, cancellationToken);

        if (!ownsSkin)
        {
            return Failure<SkinDto>(SkinError.NotOwned, "You do not own this skin.");
        }

        var updated = await _db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    user => user.CurrentSkinId, user => skinId),
                cancellationToken);

        if (updated == 0)
        {
            return Failure<SkinDto>(SkinError.UserNotFound, "The account could not be found.");
        }

        return ServiceResult<SkinDto, SkinError>.Success(
            ToDto(skin, owned: true, equipped: true));
    }

    public async Task<ServiceResult<bool, SkinError>> UnequipAsync(
        int userId, CancellationToken cancellationToken = default)
    {
        var updated = await _db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    user => user.CurrentSkinId, user => (int?)null),
                cancellationToken);

        if (updated == 0)
        {
            return Failure<bool>(SkinError.UserNotFound, "The account could not be found.");
        }

        return ServiceResult<bool, SkinError>.Success(true);
    }

    private static SkinDto ToDto(Skin skin, bool owned, bool equipped) =>
        new(skin.Id, skin.Name, skin.Price, owned, equipped);

    private static ServiceResult<TValue, SkinError> Failure<TValue>(
        SkinError error, string message) =>
        ServiceResult<TValue, SkinError>.Failure(error, [message]);
}
