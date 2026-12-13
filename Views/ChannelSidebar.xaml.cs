using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

public sealed record ChannelTreeLabel(string Text, string? DisplayName = null, UserIcon? Icon = null)
{
    public Visibility IconVisibility => DisplayName is null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed partial class ChannelSidebar : UserControl
{
    private readonly Dictionary<TreeViewNode, Conversation> _nodes = [];
    private ChannelDirectory? _directory;
    private IReadOnlyDictionary<Guid, UnreadChannel> _unread = new Dictionary<Guid, UnreadChannel>();
    private Conversation? _selected;
    private TreeViewNode? _directRoot;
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
        ChannelFilter.Text = "";
        UnreadOnly.IsChecked = false;
    }

    private string Filter => ChannelFilter.Text.Trim().TrimStart('#', '@');

    private void Rebuild()
    {
        if (ChannelTree is null || ChannelFilter is null || UnreadOnly is null)
        {
            return;
        }

        var expanded = _nodes.Where(pair => pair.Key.IsExpanded).Select(pair => pair.Value.Key).ToHashSet();
        var initial = _nodes.Count == 0;
        var directExpanded = _directRoot?.IsExpanded ?? true;
        _nodes.Clear();
        ChannelTree.RootNodes.Clear();
        _directRoot = null;
        if (_directory is null)
        {
            return;
        }

        var filter = Filter;
        var filtered = filter.Length > 0 || UnreadOnly.IsChecked == true;
        _directRoot = new TreeViewNode
        {
            Content = new ChannelTreeLabel("ダイレクトメッセージ"),
            IsExpanded = directExpanded
        };
        foreach (var conversation in _directory.Direct.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (Matches(conversation, filter))
            {
                _directRoot.Children.Add(MakeNode(conversation, conversation.Name, expanded));
            }
        }
        ChannelTree.RootNodes.Add(_directRoot);

        var channels = _directory.Public.OrderBy(channel => channel.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (filtered)
        {
            foreach (var conversation in channels.Where(item => Matches(item, filter))
                         .OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
            {
                ChannelTree.RootNodes.Add(MakeNode(conversation, conversation.Path, expanded));
            }
        }
        else
        {
            var nodes = channels.ToDictionary(item => item.Key, item => MakeNode(item, item.Name, expanded));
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
                    node.IsExpanded |= initial;
                    ChannelTree.RootNodes.Add(node);
                }
            }
        }

        Select(_selected);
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

    private bool Matches(Conversation item, string filter) =>
        (UnreadOnly.IsChecked != true || (item.ChannelId is Guid id && _unread.ContainsKey(id)))
        && (filter.Length == 0 || item.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || item.Path.Contains(filter, StringComparison.CurrentCultureIgnoreCase));

    private TreeViewNode MakeNode(Conversation conversation, string label, HashSet<Guid> expanded)
    {
        var text = Label(conversation, label);
        var node = new TreeViewNode
        {
            Content = conversation.IsDirect
                ? new ChannelTreeLabel(text, conversation.Name, GetUserIcon?.Invoke(conversation.Key))
                : new ChannelTreeLabel(text),
            IsExpanded = expanded.Contains(conversation.Key)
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
    private void UnreadFilter_Changed(object sender, RoutedEventArgs e) => Rebuild();
    private void NewDm_Click(object sender, RoutedEventArgs e) => NewDirectRequested?.Invoke();
}
