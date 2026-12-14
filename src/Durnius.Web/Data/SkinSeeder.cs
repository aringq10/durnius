using Microsoft.EntityFrameworkCore;

namespace Durnius.Web.Data;

/// <summary>
/// Inserts the fixed catalogue of card skins. The table ships empty with the
/// AddSkins migration, and IDs are fixed so the client can map a skin to its
/// CSS theme without extra metadata.
/// </summary>
public static class SkinSeeder
{
    public const int SkinOneId = 1;
    public const int SkinTwoId = 2;
    public const int SkinThreeId = 3;

    public static async Task SeedAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Skins.AnyAsync(cancellationToken))
        {
            return;
        }

        db.Skins.AddRange(
            new Skin { Id = SkinOneId, Name = "skin1", Price = 1 },
            new Skin { Id = SkinTwoId, Name = "skin2", Price = 2 },
            new Skin { Id = SkinThreeId, Name = "skin3", Price = 3 });

        await db.SaveChangesAsync(cancellationToken);
    }
}
