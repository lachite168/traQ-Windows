namespace TraQ.Windows.Traq;

internal sealed record Conversation(
    Guid Key, Guid? ChannelId, Guid? ParentId, string Name, string Path, string Topic,
    bool IsDirect, bool Archived, bool Forced = false);

internal sealed class ChannelDirectory
{
    private readonly Dictionary<Guid, Conversation> _public;
    private readonly Dictionary<Guid, Conversation> _direct;

    public IEnumerable<Conversation> Public => _public.Values;
    public IEnumerable<Conversation> Direct => _direct.Values;

    public ChannelDirectory(ChannelCatalog catalog, IReadOnlyDictionary<Guid, User> users)
    {
        var channels = catalog.Public.ToDictionary(channel => channel.Id);
        _public = channels.Values.ToDictionary(channel => channel.Id, channel => new Conversation(
            channel.Id, channel.Id, channel.ParentId, channel.Name, GetPath(channel, channels),
            channel.Topic, false, channel.Archived, channel.Force));
        _direct = (catalog.Dm ?? []).ToDictionary(channel => channel.UserId, channel =>
            CreateDirect(channel.UserId, channel.Id, users.GetValueOrDefault(channel.UserId)));
    }

    public Conversation ForUser(User user) =>
        _direct.GetValueOrDefault(user.Id) ?? CreateDirect(user.Id, null, user);

    public Conversation? Find(Guid id) => _public.GetValueOrDefault(id)
        ?? _direct.Values.FirstOrDefault(conversation => conversation.ChannelId == id);

    public IReadOnlyList<Conversation> GetAncestry(Conversation conversation)
    {
        if (conversation.IsDirect)
        {
            return [];
        }

        var chain = new Stack<Conversation>();
        var visited = new HashSet<Guid>();
        Conversation? current = conversation;
        while (current is not null && visited.Add(current.Key))
        {
            chain.Push(current);
            current = current.ParentId is Guid parent ? _public.GetValueOrDefault(parent) : null;
        }

        return chain.ToArray();
    }

    private static Conversation CreateDirect(Guid id, Guid? channelId, User? user)
    {
        var name = user?.Label ?? "ユーザー";
        var path = user is null ? name : $"@{user.Name}";
        return new Conversation(id, channelId, null, name, path, user is null ? "" : path, true, false);
    }

    private static string GetPath(Channel channel, IReadOnlyDictionary<Guid, Channel> channels)
    {
        var names = new Stack<string>();
        var visited = new HashSet<Guid>();
        Channel? current = channel;
        while (current is not null && visited.Add(current.Id))
        {
            names.Push(current.Name);
            current = current.ParentId is Guid parent ? channels.GetValueOrDefault(parent) : null;
        }

        return "#" + string.Join("/", names);
    }
}
