using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

public sealed partial class ChannelSidebar
{
    private void Rebuild()
    {
        if (ChannelTree is null || Navigation is null || MoreClips is null) return;
        if (_showingHierarchy)
        {
            _expanded.Clear();
            _expanded.UnionWith(_conversations.Where(pair => pair.Key.IsExpanded).Select(pair => pair.Value.Key));
        }
        _showingHierarchy = false;
        _conversations.Clear();
        _messages.Clear();
        _folders.Clear();
        ChannelTree.RootNodes.Clear();

        var tab = Tab;
        Heading.Text = tab switch
        {
            SidebarTab.Channels => "チャンネル",
            SidebarTab.Activity => "アクティビティ",
            SidebarTab.Users => "ユーザー",
            SidebarTab.Clips => _folder?.Name ?? "クリップ",
            _ => "ホーム"
        };
        ClipBack.Visibility = Show(tab == SidebarTab.Clips && _folder is not null);
        CreateFolder.Visibility = Show(tab == SidebarTab.Clips && _folder is null);
        ChannelFilter.Visibility = Show(tab is SidebarTab.Channels or SidebarTab.Users);
        ChannelFilter.PlaceholderText = tab == SidebarTab.Users ? "表示名や traQ ID で検索" : "チャンネルを検索";
        FavoritesOnly.Visibility = Show(tab == SidebarTab.Channels);
        ActivityOptions.Visibility = Show(tab == SidebarTab.Activity);
        MoreClips.Visibility = Show(tab == SidebarTab.Clips && _moreClips);
        UpdateStatus();
        if (_directory is not { } directory) return;

        switch (tab)
        {
            case SidebarTab.Home: BuildHome(directory); break;
            case SidebarTab.Channels: BuildChannels(directory); break;
            case SidebarTab.Activity: AddMessages(_activity, "アクティビティはありません。"); break;
            case SidebarTab.Users: BuildUsers(directory); break;
            case SidebarTab.Clips: BuildClips(); break;
        }
        Select(_selected);
    }

    private void BuildHome(ChannelDirectory directory)
    {
        var unread = _unread.Values.OrderByDescending(item => item.UpdatedAt)
            .Select(item => (Unread: item, Conversation: directory.Find(item.ChannelId)))
            .Where(item => item.Conversation is { Archived: false })
            .Select(item => (item.Unread, Conversation: item.Conversation!))
            .ToArray();
        var home = _me?.HomeChannel is Guid id && directory.Find(id) is { Archived: false } channel ? channel : null;
        AddSection("ホームチャンネル", home is null ? [] : [ConversationNode(home, home.Path)], "未設定です。");
        AddSection("メンション", unread.Where(item => item.Unread.Noticeable || item.Conversation.IsDirect)
            .Select(item => ConversationNode(item.Conversation, item.Conversation.Path)), "新しいメンションはありません。");
        AddSection("未読", unread.Where(item => !item.Unread.Noticeable && !item.Conversation.IsDirect)
            .Select(item => ConversationNode(item.Conversation, item.Conversation.Path)), "未読のチャンネルはありません。");
        AddSection("購読中のチャンネル", directory.Public.Where(item => !item.Archived
                && (item.Forced || _subscriptions.GetValueOrDefault(item.Key) > 0))
            .OrderBy(item => item.Path).Select(item => ConversationNode(item, item.Path,
                item.Forced ? "強制通知" : _subscriptions.GetValueOrDefault(item.Key) == 2 ? "通知あり" : "未読を管理")),
            "購読中のチャンネルはありません。");
    }

    private void BuildChannels(ChannelDirectory directory)
    {
        var query = ChannelFilter.Text.Trim().TrimStart('#');
        var favorites = FavoritesOnly.IsChecked == true;
        var channels = directory.Public.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (favorites || query.Length > 0)
        {
            var nodes = channels.Where(item => (!favorites || _stars.Contains(item.Key))
                    && item.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .Select(item => ConversationNode(item, item.Path));
            AddRows(nodes, favorites ? "表示できるお気に入りがありません。" : "一致するチャンネルがありません。");
            return;
        }

        _showingHierarchy = true;
        var byId = channels.ToDictionary(item => item.Key);
        var tree = channels.ToDictionary(item => item.Key, item => ConversationNode(item, item.Name));
        foreach (var item in channels)
        {
            var node = tree[item.Key];
            node.IsExpanded = _expanded.Contains(item.Key);
            if (item.ParentId is Guid parent && tree.TryGetValue(parent, out var parentNode)
                && HasValidAncestry(byId, item.Key, parent))
            {
                parentNode.Children.Add(node);
            }
            else
            {
                node.IsExpanded |= _knownRoots.Add(item.Key);
                ChannelTree.RootNodes.Add(node);
            }
        }
        if (channels.Length == 0) AddRows([], "表示できるチャンネルがありません。");
    }

    private static bool HasValidAncestry(Dictionary<Guid, Conversation> channels, Guid child, Guid parent)
    {
        for (var depth = 0; depth < 6; depth++)
        {
            if (parent == child) return false;
            if (channels.GetValueOrDefault(parent)?.ParentId is not Guid next) return true;
            parent = next;
        }
        return false;
    }

    private void BuildUsers(ChannelDirectory directory)
    {
        var query = ChannelFilter.Text.Trim().TrimStart('@');
        var users = _users.Values.Where(user => user.Id != _me?.Id
                && (user.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || user.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(user => user.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(user => (User: user, Conversation: directory.ForUser(user)))
            .ToArray();
        TreeViewNode MakeUser((User User, Conversation Conversation) row) =>
            ConversationNode(row.Conversation, row.User.Label, "@" + row.User.Name);
        AddSection("DM", users.Where(row => row.Conversation.ChannelId is not null).Select(MakeUser),
            "一致する DM はありません。");
        AddSection("ユーザー", users.Where(row => row.Conversation.ChannelId is null).Select(MakeUser),
            "一致するユーザーはいません。");
    }

    private void BuildClips()
    {
        if (_folder is not null)
        {
            AddMessages(_clips, "このフォルダにクリップはありません。");
            return;
        }
        AddRows(_clipFolders.OrderBy(folder => folder.Name, StringComparer.CurrentCultureIgnoreCase).Select(folder =>
        {
            var node = Node(folder.Name, $"ClipFolder-{folder.Id}", folder.Description);
            _folders.Add(node, folder);
            return node;
        }), "クリップフォルダはありません。");
    }

    private void AddMessages(IEnumerable<Message> messages, string empty)
    {
        AddRows(messages.Select(message =>
        {
            var channel = _directory?.Find(message.ChannelId)?.Path ?? "チャンネル";
            var author = _users.GetValueOrDefault(message.UserId)?.Label ?? "不明なユーザー";
            var preview = MessageContent.Parse(message.Content).Text.Replace('\r', ' ').Replace('\n', ' ');
            var node = Node($"{channel} · {author}", $"Message-{message.Id}", preview);
            _messages.Add(node, message);
            return node;
        }), empty);
    }

    private void AddSection(string title, IEnumerable<TreeViewNode> rows, string empty)
    {
        var group = Node(title, title);
        group.IsExpanded = true;
        foreach (var row in rows) group.Children.Add(row);
        if (group.Children.Count == 0) group.Children.Add(Node(empty, ""));
        ChannelTree.RootNodes.Add(group);
    }

    private void AddRows(IEnumerable<TreeViewNode> rows, string empty)
    {
        foreach (var row in rows) ChannelTree.RootNodes.Add(row);
        if (ChannelTree.RootNodes.Count == 0 && string.IsNullOrEmpty(_status.GetValueOrDefault(Tab)))
        {
            ChannelTree.RootNodes.Add(Node(empty, ""));
        }
    }

    private TreeViewNode ConversationNode(Conversation conversation, string text, string detail = "")
    {
        if (conversation.ChannelId is Guid id && _unread.TryGetValue(id, out var unread))
        {
            text += unread.Noticeable ? $" · @{unread.Count}" : $" · {unread.Count}";
        }
        if (conversation.Archived) text += " · アーカイブ";
        var label = conversation.IsDirect
            ? new ChannelTreeLabel(text, $"Direct-{conversation.Key}", conversation.Name,
                GetUserIcon?.Invoke(conversation.Key), detail, conversation.Key)
            : new ChannelTreeLabel(text, $"Channel-{conversation.Key}", Detail: detail);
        var node = new TreeViewNode { Content = label };
        _conversations.Add(node, conversation);
        return node;
    }

    private static TreeViewNode Node(string text, string id, string detail = "") =>
        new() { Content = new ChannelTreeLabel(text, id, Detail: detail) };

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
