using System.Net;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage : Page
{
    private readonly DispatcherTimer _syncTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly DispatcherTimer _eventTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dictionary<Guid, string> _drafts = [];
    private readonly Dictionary<Guid, PendingAttachment> _attachments = [];
    private readonly Dictionary<Guid, UserIcon> _icons = [];
    private readonly HashSet<Guid> _pendingMessages = [];
    private readonly ChatDialogs _dialogs;

    private TraqClient? _client;
    private TraqLiveConnection? _live;
    private CancellationTokenSource? _session;
    private User? _me;
    private Dictionary<Guid, User> _users = [];
    private Dictionary<Guid, Stamp> _stamps = [];
    private Dictionary<Guid, UnreadChannel> _unread = [];
    private ChannelDirectory? _directory;
    private Timeline? _timeline;
    private bool _syncRunning;
    private bool _eventRunning;
    private bool _socketConnected;
    private bool _windowActive = true;
    private bool _metadataDirty;
    private bool _sending;
    private bool _searching;
    private bool _pickingFile;
    private bool _pageClosed;
    private const double MinSidebarWidth = 260;
    private const double MaxSidebarWidth = 560;
    private const double MinConversationWidth = 320;
    private double _sidebarWidth = 280;
    private AttachmentPicker? _attachmentPicker;

    public MainPage()
    {
        InitializeComponent();
        _dialogs = new ChatDialogs(() => XamlRoot);
        _syncTimer.Tick += SyncTimer_Tick;
        _eventTimer.Tick += EventTimer_Tick;
        Sidebar.GetUserIcon = GetUserIcon;
        SidebarResizeHandle.DragDelta += SidebarResizeHandle_DragDelta;
        SignInView.SignInRequested += async () => await SignInAsync();
        Sidebar.ConversationInvoked += async conversation => await OpenConversationAsync(conversation);
        Sidebar.MessageInvoked += async message => await OpenSidebarMessageAsync(message);
        Sidebar.TabRequested += async (tab, refresh) => await RefreshSidebarTabAsync(tab, refresh);
        Sidebar.ClipsRequested += async (folder, offset) => await LoadClipsAsync(folder, offset);
        Sidebar.CreateFolderRequested += async () => await CreateClipFolderAsync();
        Sidebar.ProfileRequested += async id => await ShowUserProfileAsync(id);
        ConversationView.SendRequested += async () => await SendAsync();
        ConversationView.OlderRequested += async () => await LoadOlderAsync();
        ConversationView.LatestRequested += async () => await GoToLatestAsync();
        ConversationView.OpenWebRequested += async () => await OpenWebAsync();
        ConversationView.AttachRequested += async () => await AttachAsync();
        ConversationView.RemoveAttachmentRequested += RemoveAttachment;
        ConversationView.MessageMenuRequested += ShowMessageMenu;
        ConversationView.AddReactionRequested += async row => await AddReactionAsync(row);
        ConversationView.ReactionRequested += async reaction => await ToggleReactionAsync(reaction);
        ConversationView.DetailsRequested += SetDetailsOpen;
        ConversationView.ProfileRequested += async id => await ShowUserProfileAsync(id);
        ConversationView.FavoriteRequested += async starred => await SetChannelPreferenceAsync(starred, null);
        ConversationView.SubscriptionRequested += async level => await SetChannelPreferenceAsync(null, level);
        ChannelDetails.CloseRequested += () => SetDetailsOpen(false);
        ChannelDetails.RefreshRequested += async () => await RefreshChannelDetailsAsync();
        ChannelDetails.ChildRequested += async id => await OpenDetailChildAsync(id);
        ChannelDetails.PinRequested += async message => await OpenDetailPinAsync(message);
        ChannelDetails.StarRequested += async starred => await SetChannelPreferenceAsync(starred, null);
        ChannelDetails.SubscriptionRequested += async level => await SetChannelPreferenceAsync(null, level);
        ChannelDetails.ProfileRequested += async id => await ShowUserProfileAsync(id);
    }

    internal void SetWindowActive(bool active)
    {
        var reactivated = active && !_windowActive;
        _windowActive = active;
        UpdateWatchedChannel();
        if (reactivated && _timeline is { Ready: true, Historical: false } timeline && _client is { } client)
        {
            _ = CatchUpAsync(client, timeline);
        }
    }

    private void Sidebar_Click(object sender, RoutedEventArgs e)
    {
        var shown = SidebarButton.IsChecked == true;
        Sidebar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        SidebarResizeHandle.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(shown ? ClampSidebarWidth(_sidebarWidth) : 0);
        SplitterColumn.Width = new GridLength(shown ? 10 : 0);
    }

    private void SidebarResizeHandle_DragDelta(double delta)
    {
        if (SidebarButton.IsChecked != true)
        {
            return;
        }

        _sidebarWidth = ClampSidebarWidth(_sidebarWidth + delta);
        SidebarColumn.Width = new GridLength(_sidebarWidth);
    }

    private void WorkspaceBody_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SidebarButton.IsChecked == true)
        {
            SidebarColumn.Width = new GridLength(ClampSidebarWidth(_sidebarWidth));
        }
    }

    private double ClampSidebarWidth(double width)
    {
        var availableMax = WorkspaceBody.ActualWidth > 0
            ? Math.Max(MinSidebarWidth, Math.Min(MaxSidebarWidth, WorkspaceBody.ActualWidth - MinConversationWidth))
            : MaxSidebarWidth;
        return Math.Clamp(width, MinSidebarWidth, availableMax);
    }

    private void UpdateWatchedChannel() =>
        _live?.Watch(_windowActive && _timeline is { Historical: false } view ? view.ChannelId : null);

    private UserIcon? GetUserIcon(Guid id)
    {
        if (id == Guid.Empty || _client is not { } client || _session is not { } session)
        {
            return null;
        }
        if (!_icons.TryGetValue(id, out var icon))
        {
            icon = new UserIcon(client, id, session.Token);
            _icons.Add(id, icon);
        }
        return icon;
    }

    private MessageRow Row(Message message) => new(message, _users, _stamps, GetUserIcon(message.UserId), _me?.Id,
        _timeline is { Conversation.Archived: false });
    private void Notice(string message, InfoBarSeverity severity = InfoBarSeverity.Error)
    {
        WorkspaceNotice.Severity = severity;
        WorkspaceNotice.Message = message;
        WorkspaceNotice.IsOpen = true;
    }

    private static bool IsRequestFailure(Exception ex) =>
        ex is TraqApiException or HttpRequestException or IOException or JsonException
            or OperationCanceledException or ObjectDisposedException;

    private static string ErrorText(Exception ex, string fallback, bool signingIn = false) => ex switch
    {
        TraqApiException { Status: HttpStatusCode.Unauthorized } when signingIn => "traQ ID またはパスワードを確認してください。",
        TraqApiException { Status: HttpStatusCode.Unauthorized } => "セッションが切れました。ログアウトして再度ログインしてください。",
        TraqApiException { Status: HttpStatusCode.Forbidden } => fallback + " 操作する権限がありません。",
        TraqApiException { Status: HttpStatusCode.TooManyRequests } => fallback + " 少し待ってから再試行してください。",
        TraqApiException api => $"{fallback} (HTTP {(int)api.Status})",
        HttpRequestException => fallback + " サーバーへの接続を確認してください。",
        OperationCanceledException => fallback + " 応答がタイムアウトしました。",
        _ => fallback
    };
}
