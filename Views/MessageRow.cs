using Microsoft.UI.Xaml;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

public sealed class MessageRow
{
    internal Message Data { get; }
    internal IReadOnlyList<FileReference> Files { get; }
    public string Author { get; }
    public UserIcon? Icon { get; }
    public string Time { get; }
    public string Body { get; }
    public string Reactions { get; }
    public Visibility ReactionVisibility => Reactions.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    internal MessageRow(Message message, IReadOnlyDictionary<Guid, User> users, IReadOnlyDictionary<Guid, Stamp> stamps,
        UserIcon? icon)
    {
        Data = message;
        Icon = icon;
        Author = users.GetValueOrDefault(message.UserId)?.Label ?? "不明なユーザー";
        Time = message.CreatedAt.ToLocalTime().ToString("g")
            + (message.UpdatedAt > message.CreatedAt ? " · 編集済み" : "")
            + (message.Pinned ? " · ピン留め" : "");
        var parsed = MessageContent.Parse(message.Content);
        Body = parsed.Text;
        Files = parsed.Files;
        Reactions = string.Join("   ", (message.Stamps ?? []).GroupBy(stamp => stamp.StampId)
            .Select(group => $":{stamps.GetValueOrDefault(group.Key)?.Name ?? "スタンプ"}: {group.Sum(stamp => stamp.Count)}"));
    }
}
