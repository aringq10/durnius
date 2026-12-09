namespace Durnius.Web.Data;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public int Gold { get; set; }
    public int? CurrentSkinId { get; set; }
    public Skin? CurrentSkin { get; set; }

    public List<UserSkin> OwnedSkins { get; set; } = new();
    public List<MatchParticipant> MatchParticipations { get; set; } = new();
}
