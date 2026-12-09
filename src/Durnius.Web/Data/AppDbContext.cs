using Microsoft.EntityFrameworkCore;

namespace Durnius.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<MatchHistory> MatchHistories => Set<MatchHistory>();
    public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
    public DbSet<Skin> Skins => Set<Skin>();
    public DbSet<UserSkin> UserSkins => Set<UserSkin>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(user => user.Username)
                .HasMaxLength(32)
                .IsRequired();

            entity.Property(user => user.PasswordHash)
                .HasMaxLength(256)
                .IsRequired();

            entity.HasIndex(user => user.Username)
                .IsUnique();

            entity.HasOne(user => user.CurrentSkin)
                .WithMany()
                .HasForeignKey(user => user.CurrentSkinId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Skin>(entity =>
        {
            entity.Property(s => s.Name).HasMaxLength(64).IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_Skins_Price", "\"Price\" >= 0"));
        });

        modelBuilder.Entity<UserSkin>(entity =>
        {
            entity.HasKey(us => new { us.UserId, us.SkinId }); // prevents double-buying

            entity.HasOne(us => us.User)
                .WithMany(u => u.OwnedSkins)
                .HasForeignKey(us => us.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(us => us.Skin)
                .WithMany()
                .HasForeignKey(us => us.SkinId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(us => us.SkinId);
            entity.Property(us => us.BoughtTime).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });

        modelBuilder.Entity<MatchParticipant>(entity =>
        {
            entity.HasKey(mp => new { mp.MatchHistoryId, mp.UserId });

            entity.HasOne(mp => mp.MatchHistory)
                .WithMany(mh => mh.Participants)
                .HasForeignKey(mp => mp.MatchHistoryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(mp => mp.User)
                .WithMany(u => u.MatchParticipations)
                .HasForeignKey(mp => mp.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(mp => mp.UserId);
        });

        modelBuilder.Entity<MatchHistory>(entity =>
        {
            entity.Property(mh => mh.GameType).HasMaxLength(32);
            entity.Property(mh => mh.MatchDate).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });
    }
}
