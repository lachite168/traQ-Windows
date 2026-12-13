using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using WinRT;

namespace TraQ.Windows.Views;

internal enum SidebarTab { Home, Channels, Activity, Users, Clips }

[GeneratedBindableCustomProperty]
public sealed partial record ChannelTreeLabel(string Text, string AutomationId, string? DisplayName = null,
    UserIcon? Icon = null, string Detail = "", Guid? UserId = null)
{
    public Visibility IconVisibility => DisplayName is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DetailVisibility => Detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public string AccessibleName => Detail.Length == 0 ? Text : $"{Text}　{Detail}";
    public string ProfileLabel => $"{DisplayName} のプロフィールを表示";
}

public sealed partial class ChannelSidebar : UserControl
{
    private readonly Dictionary<TreeViewNode, Conversation> _conversations = [];
    private readonly Dictionary<TreeViewNode, Message> _messages = [];
    private readonly Dictionary<TreeViewNode, ClipFolder> _folders = [];
    private readonly HashSet<Guid> _expanded = [];
    private readonly HashSet<Guid> _knownRoots = [];
    private readonly Dictionary<SidebarTab, string> _status = [];
    private ChannelDirectory? _directory;
    private IReadOnlyDictionary<Guid, User> _users = new Dictionary<Guid, User>();
    private User? _me;
    private IReadOnlyDictionary<Guid, UnreadChannel> _unread = new Dictionary<Guid, UnreadChannel>();
    private IReadOnlyDictionary<Guid, int> _subscriptions = new Dictionary<Guid, int>();
    private IReadOnlySet<Guid> _stars = new HashSet<Guid>();
    private Message[] _activity = [];
    private ClipFolder[] _clipFolders = [];
    private ClipFolder? _folder;
    private readonly List<Message> _clips = [];
    private int _clipOffset;
    private bool _moreClips;
    private Conversation? _selected;
    private bool _showingHierarchy;
    private bool _settingSelection;

    internal event Action<Conversation>? ConversationInvoked;
    internal event Action<Message>? MessageInvoked;
    internal event Action<SidebarTab, bool>? TabRequested;
    internal event Action<Guid, int>? ClipsRequested;
    internal event Action? CreateFolderRequested;
    internal event Action<Guid>? ProfileRequested;
    internal Func<Guid, UserIcon?>? GetUserIcon { get; set; }

    internal SidebarTab Tab => Navigation?.SelectedItem?.Name switch
    {
        nameof(ChannelsTab) => SidebarTab.Channels,
        nameof(ActivityTab) => SidebarTab.Activity,
        nameof(UsersTab) => SidebarTab.Users,
        nameof(ClipsTab) => SidebarTab.Clips,
        _ => SidebarTab.Home
    };
    internal bool SubscriptionsOnly => SubscribedActivity?.IsChecked == true;
    internal bool PerChannel => LatestPerChannel?.IsChecked == true;
    internal Guid? FolderId => _folder?.Id;

    public ChannelSidebar() => InitializeComponent();

    internal void SetDirectory(ChannelDirectory directory, IReadOnlyDictionary<Guid, User> users, User? me)
    {
        _directory = directory;
        _users = users;
        _me = me;
        Rebuild();
    }

    internal void SetUnread(IReadOnlyDictionary<Guid, UnreadChannel> unread)
    {
        _unread = unread;
        if (Tab is SidebarTab.Home or SidebarTab.Channels or SidebarTab.Users)
        {
            Rebuild();
        }
    }

    internal void SetSubscriptions(IReadOnlyDictionary<Guid, int> subscriptions)
    {
        _subscriptions = subscriptions;
        if (Tab == SidebarTab.Home) Rebuild();
    }

    internal void SetStars(IReadOnlySet<Guid> stars)
    {
        _stars = stars;
        if (Tab == SidebarTab.Channels) Rebuild();
    }

    internal void SetActivity(Message[] activity)
    {
        if (_activity.SequenceEqual(activity)) return;
        _activity = activity;
        if (Tab == SidebarTab.Activity) Rebuild();
    }

    internal void SetFolders(ClipFolder[] folders)
    {
        _clipFolders = folders;
        if (_folder is not null && folders.All(folder => folder.Id != _folder.Id))
        {
            ClearFolder();
        }
        if (Tab == SidebarTab.Clips) Rebuild();
    }

    internal void ShowFolder(ClipFolder folder)
    {
        ClearFolder();
        _folder = folder;
        SetStatus(SidebarTab.Clips, "読み込み中…");
        Rebuild();
        ClipsRequested?.Invoke(folder.Id, 0);
    }

    internal void SetClips(Guid folder, int offset, ClipPage page)
    {
        if (FolderId != folder) return;
        if (offset == 0) _clips.Clear();
        var existing = _clips.Select(message => message.Id).ToHashSet();
        _clips.AddRange(page.Items.Select(item => item.Message).Where(message => existing.Add(message.Id)));
        _clipOffset = offset + page.Items.Length;
        _moreClips = page.HasMore && page.Items.Length > 0;
        if (Tab == SidebarTab.Clips) Rebuild();
    }

    internal void SetStatus(SidebarTab tab, string text)
    {
        _status[tab] = text;
        if (tab == Tab) UpdateStatus();
    }

    private void UpdateStatus()
    {
        Status.Text = _status.GetValueOrDefault(Tab, "");
        Status.Visibility = Status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreClips.IsEnabled = Status.Text != "読み込み中…";
    }

    internal void Select(Conversation? conversation)
    {
        _selected = conversation;
        if (Tab is SidebarTab.Activity or SidebarTab.Clips) return;
        _settingSelection = true;
        try
        {
            ChannelTree.SelectedNode = conversation is null ? null : _conversations.FirstOrDefault(pair =>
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
        _directory = null;
        _me = null;
        _users = new Dictionary<Guid, User>();
        _unread = new Dictionary<Guid, UnreadChannel>();
        _subscriptions = new Dictionary<Guid, int>();
        _stars = new HashSet<Guid>();
        _activity = [];
        _clipFolders = [];
        ClearFolder();
        _expanded.Clear();
        _knownRoots.Clear();
        _status.Clear();
        _showingHierarchy = false;
        ChannelFilter.Text = "";
        FavoritesOnly.IsChecked = false;
        Navigation.SelectedItem = HomeTab;
        Rebuild();
    }

    private void ChannelTree_SelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        if (_settingSelection || args.AddedItems.Count == 0 || sender.SelectedNode is not { } node) return;
        if (_conversations.TryGetValue(node, out var conversation))
        {
            ConversationInvoked?.Invoke(conversation);
        }
        else if (_messages.TryGetValue(node, out var message))
        {
            MessageInvoked?.Invoke(message);
        }
        else if (_folders.TryGetValue(node, out var folder))
        {
            ShowFolder(folder);
        }
    }

    private void Navigation_Changed(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (ChannelFilter is null || ChannelTree is null) return;
        ChannelFilter.Text = "";
        Rebuild();
        if (_directory is not null) TabRequested?.Invoke(Tab, false);
    }

    private void Filter_Changed(object sender, TextChangedEventArgs e) => Rebuild();
    private void Scope_Changed(object sender, RoutedEventArgs e) => Rebuild();
    private void Reload_Click(object sender, RoutedEventArgs e) => TabRequested?.Invoke(Tab, true);
    private void ActivityFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_directory is not null && Tab == SidebarTab.Activity) TabRequested?.Invoke(Tab, true);
    }

    private void ClearFolder()
    {
        _folder = null;
        _clips.Clear();
        _clipOffset = 0;
        _moreClips = false;
    }

    private void ClipBack_Click(object sender, RoutedEventArgs e)
    {
        ClearFolder();
        SetStatus(SidebarTab.Clips, "");
        Rebuild();
    }
    private void CreateFolder_Click(object sender, RoutedEventArgs e) => CreateFolderRequested?.Invoke();
    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id }) ProfileRequested?.Invoke(id);
    }
    private void MoreClips_Click(object sender, RoutedEventArgs e)
    {
        if (FolderId is Guid id && _moreClips) ClipsRequested?.Invoke(id, _clipOffset);
    }
}
