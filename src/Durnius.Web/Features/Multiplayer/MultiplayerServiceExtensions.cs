using Durnius.Web.Engines.Durnius;
using Durnius.Web.Engines.Karas;

namespace Durnius.Web.Features.Multiplayer;

public static class MultiplayerServiceExtensions
{
    public static IServiceCollection AddMultiplayer(this IServiceCollection services)
    {
        var registry = new MatchRegistry()
            .Register<KarasMatch>("karas")
            .Register<DurniusMatch>("durnius");

        var lobbies = new[]
        {
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000001"), "karas", "Karas (2 players)", 2, false),
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000002"), "durnius", "Durnius (2 players)", 2, false),
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000003"), "durnius", "Durnius (3 players)", 3, false),
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-000000000004"), "durnius", "Durnius (4 players)", 4, false),
            new LobbyInstanceConfig(Guid.Parse("00000000-0000-0000-0000-0000000000a1"), "durnius", "Durnius private (4 players)", 4, true),
        };

        services.AddSingleton<SessionStore>();
        services.AddSingleton<BuyInLedger>();
        services.AddSingleton<LobbyManager>();
        services.AddSingleton<MatchManager>();
        services.AddSingleton<MultiplayerCoordinator>();
        services.AddSingleton<ChatManager>();
        services.AddSingleton(registry);
        services.AddSingleton<IEnumerable<LobbyInstanceConfig>>(lobbies);
        services.AddScoped<BuyInService>();
        services.AddScoped<MatchHistoryRecorder>();
        services.AddSignalR();

        return services;
    }
}
