namespace Durnius.Web.Features.Skins;

public static class SkinsServiceExtensions
{
    public static IServiceCollection AddSkins(this IServiceCollection services)
    {
        services.AddScoped<ISkinService, SkinService>();

        return services;
    }
}
