using System.Collections.Concurrent;

namespace Durnius.Web.Features.Multiplayer;

public sealed record ChatMessageDto(string Username, string Text, DateTimeOffset SentAt);

public sealed record ChatResult(string? Rejection, string? Group, ChatMessageDto? Message)
{
    public static ChatResult Rejected(string reason) => new(reason, null, null);
    public static ChatResult Accepted(string group, ChatMessageDto message) => new(null, group, message);
}

public sealed class ChatManager(TimeProvider? timeProvider = null)
{
    public const int MaxMessageLength = 200;
    public const int MaxMessagesPerWindow = 5;

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _recent = new();

    public Task<ChatResult?> SendAsync(Session session, string? text) =>
        session.RunInRoomAsync<Room, ChatResult>(room => Task.FromResult(Send(session, room, text)));

    public void Forget(string connectionId) => _recent.TryRemove(connectionId, out _);

    private ChatResult Send(Session session, Room room, string? text)
    {
        var group = room switch
        {
            LobbyRoom lobby => lobby.Id.ToString(),
            MatchRoom match => match.Id.ToString(),
            _ => null
        };
        if (group is null)
        {
            return ChatResult.Rejected("Chat is not available here");
        }

        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return ChatResult.Rejected("Message is empty");
        }

        if (trimmed.Length > MaxMessageLength)
        {
            return ChatResult.Rejected("Message is too long");
        }

        var now = _time.GetUtcNow();
        var recent = _recent.GetOrAdd(session.ConnectionId, _ => new Queue<DateTimeOffset>());
        while (recent.Count > 0 && now - recent.Peek() >= Window)
        {
            recent.Dequeue();
        }

        if (recent.Count >= MaxMessagesPerWindow)
        {
            return ChatResult.Rejected("You are sending messages too fast");
        }

        recent.Enqueue(now);
        return ChatResult.Accepted(group, new ChatMessageDto(session.Username, trimmed, now));
    }
}
