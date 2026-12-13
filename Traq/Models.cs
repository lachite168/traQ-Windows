using System.Text.Json.Serialization;

namespace TraQ.Windows.Traq;

internal sealed record User(Guid Id, string Name, string DisplayName, Guid? HomeChannel = null)
{
    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;
}

internal sealed record UserProfile(Guid Id, string Name, string DisplayName, Guid? HomeChannel,
    string? Bio, UserProfileTag[]? Tags, Guid[]? Groups)
{
    public User AsUser() => new(Id, Name, DisplayName, HomeChannel);
}

internal sealed record UserProfileTag(string Tag);
internal sealed record UserGroup(Guid Id, string Name);

internal sealed record Channel(Guid Id, Guid? ParentId, string Name, string Topic, bool Archived, bool Force = false);
internal sealed record DirectChannel(Guid Id, Guid UserId);
internal sealed record ChannelCatalog([property: JsonPropertyName("public")] Channel[] Public, DirectChannel[]? Dm);
internal sealed record UnreadChannel(Guid ChannelId, int Count, bool Noticeable, DateTimeOffset UpdatedAt = default);
internal sealed record ChannelSubscription(Guid ChannelId, int Level);
internal sealed record ClipFolder(Guid Id, string Name, string Description);
internal sealed record ClippedMessage(Message Message);
internal sealed record ClipPage(ClippedMessage[] Items, bool HasMore);
internal sealed record ChannelViewer(Guid UserId, string State);
internal sealed record QallRoom(Guid RoomId, QallParticipant[]? Participants);
internal sealed record QallParticipant(string Name);
internal sealed record ChannelPin(DateTimeOffset PinnedAt, Message Message);
internal sealed record MessageStamp(Guid UserId, Guid StampId, int Count);
internal sealed record Stamp(Guid Id, string Name);
internal sealed record TraqFile(Guid Id, string Name);
internal sealed record Message(
    Guid Id, Guid UserId, Guid ChannelId, string Content, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, bool Pinned, MessageStamp[]? Stamps, Guid? ThreadId);
internal sealed record MessagePage(Message[] Messages, bool HasMore);
internal sealed record HistoryCursor(DateTimeOffset Until, int Offset);
internal sealed record SearchResults(long TotalHits, Message[] Hits);
internal sealed record TraqEvent(string Type, Guid? Id);
