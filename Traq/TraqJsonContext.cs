using System.Text.Json;
using System.Text.Json.Serialization;

namespace TraQ.Windows.Traq;

internal sealed record SignInRequest(string Name, string Password);
internal sealed record WriteMessageRequest(
    string Content, bool Embed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Nonce = null);
internal sealed record AddStampRequest(int Count);
internal sealed record StarRequest(Guid ChannelId);
internal sealed record SubscriptionRequest(int Level);
internal sealed record ClipFolderRequest(string Name, string Description);
internal sealed record ClipMessageRequest(Guid MessageId);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SignInRequest))]
[JsonSerializable(typeof(WriteMessageRequest))]
[JsonSerializable(typeof(AddStampRequest))]
[JsonSerializable(typeof(User))]
[JsonSerializable(typeof(User[]))]
[JsonSerializable(typeof(UserProfile))]
[JsonSerializable(typeof(UserGroup[]))]
[JsonSerializable(typeof(ChannelCatalog))]
[JsonSerializable(typeof(DirectChannel))]
[JsonSerializable(typeof(UnreadChannel[]))]
[JsonSerializable(typeof(Guid[]))]
[JsonSerializable(typeof(ChannelSubscription[]))]
[JsonSerializable(typeof(StarRequest))]
[JsonSerializable(typeof(SubscriptionRequest))]
[JsonSerializable(typeof(ClipFolder))]
[JsonSerializable(typeof(ClipFolder[]))]
[JsonSerializable(typeof(ClippedMessage[]))]
[JsonSerializable(typeof(ClipFolderRequest))]
[JsonSerializable(typeof(ClipMessageRequest))]
[JsonSerializable(typeof(ChannelViewer[]))]
[JsonSerializable(typeof(QallRoom[]))]
[JsonSerializable(typeof(ChannelPin[]))]
[JsonSerializable(typeof(Stamp[]))]
[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(Message[]))]
[JsonSerializable(typeof(SearchResults))]
[JsonSerializable(typeof(TraqFile))]
[JsonSerializable(typeof(FileEmbed))]
internal partial class TraqJsonContext : JsonSerializerContext;
