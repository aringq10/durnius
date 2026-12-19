namespace Durnius.Web.Features.Multiplayer;

public sealed record MatchDefinition(string GameType, int MinPlayers, int MaxPlayers);

public class MatchRegistry
{
    private record Entry(Func<MatchOptions, (IMatch, Response)> Create, int MinPlayers, int MaxPlayers);

    private readonly Dictionary<string, Entry> _entries = [];

    public MatchRegistry Register<T>(string name) where T : ICreatableMatch<T>
    {
        _entries[name] = new Entry(o => T.Create(o), T.MinPlayers, T.MaxPlayers);
        return this;
    }

    private Entry Get(string name) =>
        _entries.TryGetValue(name, out var entry)
            ? entry
            : throw new ArgumentException($"Unknown match type '{name}'.", nameof(name));

    public (IMatch Match, Response Response) Create(string name, MatchOptions options) =>
        Get(name).Create(options);

    public MatchDefinition GetDefinition(string name)
    {
        var entry = Get(name);
        return new MatchDefinition(name, entry.MinPlayers, entry.MaxPlayers);
    }

    public bool TryGetDefinition(string name, out MatchDefinition definition)
    {
        if (_entries.TryGetValue(name, out var entry))
        {
            definition = new MatchDefinition(name, entry.MinPlayers, entry.MaxPlayers);
            return true;
        }

        definition = default!;
        return false;
    }
}
