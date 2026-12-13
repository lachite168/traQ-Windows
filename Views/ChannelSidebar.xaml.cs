using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

public sealed record ChannelTreeLabel(string Text, string AutomationId, string? DisplayName = null, UserIcon? Icon = null)
{
    public Visibility IconVisibility => DisplayName is null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed partial class ChannelSidebar : UserControl
{
    private readonly Dictionary<TreeViewNode, Conversation> _nodes = [];
    private readonly HashSet<Guid> _expandedChannels = [];
    private readonly HashSet<Guid> _knownRootChannels = [];
    private ChannelDirectory? _directory;
    private IReadOnlyDictionary<Guid, UnreadChannel> _unread = new Dictionary<Guid, UnreadChannel>();
    private Conversation? _selected;
    private TreeViewNode? _directRoot;
    private bool _directExpanded = true;
    private bool _showingHierarchy;
    private bool _settingSelection;

    internal event Action<Conversation>? ConversationInvoked;
    internal event Action? NewDirectRequested;
    internal Func<Guid, UserIcon?>? GetUserIcon { get; set; }

    public ChannelSidebar() => InitializeComponent();

    internal void SetDirectory(ChannelDirectory? directory)
    {
        _directory = directory;
        Rebuild();
    }

    internal void SetUnread(IReadOnlyDictionary<Guid, UnreadChannel> unread)
    {
        _unread = unread;
        // Realized TreeView items cache the node's display content. Rebuild the labels
        // while retaining the expanded branches and selected conversation.
        Rebuild();
    }

    internal void Select(Conversation? conversation)
    {
        _selected = conversation;
        _settingSelection = true;
        try
        {
            ChannelTree.SelectedNode = conversation is null ? null : _nodes.FirstOrDefault(pair =>
                pair.Value.Key == conversation.Key && pair.Value.IsDirect == conversation.IsDirect).Key;
        }
        finally
        {
            _settingSelection = false;
        }
    }

    internal void Reset()
    {
        _selected = null;
        _unread = new Dictionary<Guid, UnreadChannel>();
        SetDirectory(null);
        _expandedChannels.Clear();
        _knownRootChannels.Clear();
        _directExpanded = true;
        ChannelFilter.Text = "";
        ChannelMode.SelectedItem = AllTab;
    }

    private string Filter => ChannelFilter.Text.Trim().TrimStart('#', '@');

    private void Rebuild()
    {
        if (ChannelTree is null || ChannelFilter is null || ChannelMode is null || EmptyLabel is null)
        {
            return;
        }

        if (_showingHierarchy)
        {
            _expandedChannels.Clear();
            _expandedChannels.UnionWith(_nodes.Where(pair => !pair.Value.IsDirect && pair.Key.IsExpanded)
                .Select(pair => pair.Value.Key));
        }
        _directExpanded = _directRoot?.IsExpanded ?? _directExpanded;
        _nodes.Clear();
        ChannelTree.RootNodes.Clear();
        _directRoot = null;
        _showingHierarchy = false;
        EmptyLabel.Visibility = Visibility.Collapsed;
        UnreadTab.Text = _unread.Count == 0 ? "未読" : $"未読 {_unread.Count}";
        if (_directory is not { } directory)
        {
            return;
        }

        var filter = Filter;
        var mode = ChannelMode.SelectedItem;
        var unreadOnly = mode == UnreadTab;
        var filtered = filter.Length > 0 || unreadOnly;
        if (mode != PublicTab)
        {
            var direct = directory.Direct.Where(item => Matches(item, filter, unreadOnly))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase);
            if (mode == DirectTab)
            {
                foreach (var conversation in direct)
                {
                    ChannelTree.RootNodes.Add(MakeNode(conversation, conversation.Name));
                }
            }
            else
            {
                _directRoot = new TreeViewNode
                {
                    Content = new ChannelTreeLabel("ダイレクトメッセージ", "DirectChannelGroup"),
                    IsExpanded = filtered || _directExpanded
                };
                foreach (var conversation in direct)
                {
                    _directRoot.Children.Add(MakeNode(conversation, conversation.Name));
                }
                if (_directRoot.Children.Count > 0)
                {
                    ChannelTree.RootNodes.Add(_directRoot);
                }
                if (filtered)
                {
                    _directRoot = null;
                }
            }
        }

        if (mode != DirectTab)
        {
            AddPublicChannels(directory.Public, filter, filtered, unreadOnly);
        }
        if (_nodes.Count == 0)
        {
            EmptyLabel.Text = filter.Length > 0 ? "一致する会話がありません。"
                : unreadOnly ? "未読の会話はありません。" : "表示する会話はありません。";
            EmptyLabel.Visibility = Visibility.Visible;
        }
        Select(_selected);
    }

    private void AddPublicChannels(IEnumerable<Conversation> publicChannels, string filter, bool filtered, bool unreadOnly)
    {
        var channels = publicChannels.OrderBy(channel => channel.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (filtered)
        {
            foreach (var conversation in channels.Where(item => Matches(item, filter, unreadOnly))
                         .OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
            {
                ChannelTree.RootNodes.Add(MakeNode(conversation, conversation.Path));
            }
            return;
        }

        _showingHierarchy = true;
        var nodes = channels.ToDictionary(item => item.Key, item => MakeNode(item, item.Name));
        var byId = channels.ToDictionary(item => item.Key);
        foreach (var conversation in channels)
        {
            var node = nodes[conversation.Key];
            if (conversation.ParentId is Guid parent && nodes.TryGetValue(parent, out var parentNode)
                && !ParentChainContains(byId, conversation.Key, parent))
            {
                parentNode.Children.Add(node);
            }
            else
            {
                node.IsExpanded |= _knownRootChannels.Add(conversation.Key);
                ChannelTree.RootNodes.Add(node);
            }
        }
    }

    private static bool ParentChainContains(Dictionary<Guid, Conversation> channels, Guid id, Guid parent)
    {
        for (var depth = 0; depth < 6; depth++)
        {
            if (parent == id)
            {
                return true;
            }
            if (channels.GetValueOrDefault(parent)?.ParentId is not Guid grandparent)
            {
                return false;
            }
            parent = grandparent;
        }

        // The server supports at most five levels. Treat an invalid ancestry as a root.
        return true;
    }

    private bool Matches(Conversation item, string filter, bool unreadOnly) =>
        (!unreadOnly || (item.ChannelId is Guid id && _unread.ContainsKey(id)))
        && (filter.Length == 0 || item.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || item.Path.Contains(filter, StringComparison.CurrentCultureIgnoreCase));

    private TreeViewNode MakeNode(Conversation conversation, string label)
    {
        var text = Label(conversation, label);
        var node = new TreeViewNode
        {
            Content = conversation.IsDirect
                ? new ChannelTreeLabel(text, $"Direct-{conversation.Key}", conversation.Name, GetUserIcon?.Invoke(conversation.Key))
                : new ChannelTreeLabel(text, $"Channel-{conversation.Key}"),
            IsExpanded = !conversation.IsDirect && _expandedChannels.Contains(conversation.Key)
        };
        _nodes.Add(node, conversation);
        return node;
    }

    private string Label(Conversation conversation, string label)
    {
        if (conversation.ChannelId is Guid id && _unread.TryGetValue(id, out var unread))
        {
            label += unread.Noticeable ? $"  ·  @{unread.Count}" : $"  ·  {unread.Count}";
        }
        return conversation.Archived ? $"{label}  ·  アーカイブ" : label;
    }

    private void ChannelTree_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (!_settingSelection && sender.SelectedNode is { } node && _nodes.TryGetValue(node, out var conversation))
        {
            ConversationInvoked?.Invoke(conversation);
        }
    }

    private void ChannelFilter_TextChanged(object sender, TextChangedEventArgs e) => Rebuild();
    private void ChannelMode_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => Rebuild();
    private void NewDm_Click(object sender, RoutedEventArgs e) => NewDirectRequested?.Invoke();
}
