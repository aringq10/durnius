namespace Durnius.Web.Data;

public class UserSkin
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public int SkinId { get; set; }
    public Skin Skin { get; set; } = null!;
    
    public DateTime BoughtTime { get; set; } = DateTime.UtcNow;
}
