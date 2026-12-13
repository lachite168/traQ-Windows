using Microsoft.UI.Xaml;
using TraQ.Windows.Traq;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial record MessageReaction(Guid MessageId, Guid StampId, string Name, int Count, bool IsOwn, bool CanReact, StampImage? Image = null)
{
    public string FallbackName => $":{Name}:";
    public string CountText => Count.ToString();
    public string ActionLabel => IsOwn ? $":{Name}: を外す ({Count})" : $":{Name}: を押す ({Count})";
    public Visibility ImageVisibility => Image is not null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FallbackVisibility => Image is null ? Visibility.Visible : Visibility.Collapsed;
}

[GeneratedBindableCustomProperty]
public sealed partial class MessageRow
{
    internal Message Data { get; }
    internal IReadOnlyList<FileReference> Files { get; }
    public string Author { get; }
    public Guid AuthorId => Data.UserId;
    public string ProfileLabel => $"{Author} のプロフィールを表示";
    public UserIcon? Icon { get; }
    public string Time { get; }
    public string Body { get; }
    public IReadOnlyList<MessageBodyPart> BodyParts { get; }
    public QuotedMessage[] Quotes { get; }
    public Visibility BodyVisibility => string.IsNullOrWhiteSpace(Body) && Quotes.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility QuoteVisibility => Quotes.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public bool CanReact { get; }
    public MessageReaction[] Reactions { get; }
    public Visibility ReactionVisibility => Reactions.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PinVisibility => Data.Pinned ? Visibility.Visible : Visibility.Collapsed;

    internal MessageRow(Message message, Uri? server, IReadOnlyDictionary<Guid, User> users,
        IReadOnlyDictionary<Guid, Stamp> stamps, Func<string, IReadOnlyList<MessageBodyPart>> buildBodyParts,
        UserIcon? icon, Func<Guid, StampImage?> getStampImage, Func<Guid, QuotedMessage?> getQuotedMessage,
        Guid? me, bool canReact)
    {
        Data = message;
        Icon = icon;
        CanReact = canReact;
        Author = users.GetValueOrDefault(message.UserId)?.Label ?? "不明なユーザー";
        Time = message.CreatedAt.ToLocalTime().ToString("g")
            + (message.UpdatedAt > message.CreatedAt ? " · 編集済み" : "");
        var parsed = MessageContent.Parse(message.Content, server, stripQuoteEmbeds: true);
        Body = parsed.Text;
        Files = parsed.Files;
        BodyParts = buildBodyParts(Body);
        Quotes = parsed.QuotedMessageIds.Select(getQuotedMessage).OfType<QuotedMessage>().ToArray();
        Reactions = (message.Stamps ?? []).GroupBy(stamp => stamp.StampId)
            .Select(group => new MessageReaction(message.Id, group.Key,
                stamps.GetValueOrDefault(group.Key)?.Name ?? "スタンプ", group.Sum(stamp => stamp.Count),
                group.Any(stamp => stamp.UserId == me), canReact, getStampImage(group.Key)))
            .ToArray();
    }
}
