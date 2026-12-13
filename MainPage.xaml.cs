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
    private AttachmentPicker? _attachmentPicker;

    public MainPage()
    {
        InitializeComponent();
        _dialogs = new ChatDialogs(() => XamlRoot);
        _syncTimer.Tick += SyncTimer_Tick;
        _eventTimer.Tick += EventTimer_Tick;
        Sidebar.GetUserIcon = GetUserIcon;
        SignInView.SignInRequested += async () => await SignInAsync();
        Sidebar.ConversationInvoked += async conversation => await OpenConversationAsync(conversation);
        Sidebar.NewDirectRequested += async () => await NewDirectAsync();
        ConversationView.SendRequested += async () => await SendAsync();
        ConversationView.RefreshRequested += async () => await RefreshAsync();
        ConversationView.OlderRequested += async () => await LoadOlderAsync();
        ConversationView.LatestRequested += async () => await GoToLatestAsync();
        ConversationView.OpenWebRequested += async () => await OpenWebAsync();
        ConversationView.AttachRequested += async () => await AttachAsync();
        ConversationView.RemoveAttachmentRequested += RemoveAttachment;
        ConversationView.MessageMenuRequested += ShowMessageMenu;
        ConversationView.AddReactionRequested += async row => await AddReactionAsync(row);
        ConversationView.ReactionRequested += async reaction => await ToggleReactionAsync(reaction);
        ConversationView.DetailsRequested += SetDetailsOpen;
        ChannelDetails.CloseRequested += () => SetDetailsOpen(false);
        ChannelDetails.RefreshRequested += async () => await RefreshChannelDetailsAsync();
        ChannelDetails.ChildRequested += async id => await OpenDetailChildAsync(id);
        ChannelDetails.PinRequested += async message => await OpenDetailPinAsync(message);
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

    private async Task SignInAsync()
    {
        if (_session is not null)
        {
            return;
        }

        var name = SignInView.UserName.Trim().TrimStart('@');
        var password = SignInView.Password;
        if (!TraqClient.TryParseServer(SignInView.ServerAddress, out var server))
        {
            SignInView.ShowError("サーバーの URL を入力してください。例: https://q.trap.jp");
            return;
        }
        if (name.Length == 0 || password.Length == 0)
        {
            SignInView.ShowError("traQ ID とパスワードを入力してください。");
            return;
        }

        var session = new CancellationTokenSource();
        var token = session.Token;
        _session = session;
        SignInView.SetBusy(true);
        var client = new TraqClient(server);
        try
        {
            await client.SignInAsync(name, password, token);
            SignInView.ClearPassword();
            var me = client.GetMeAsync(token);
            var users = client.GetUsersAsync(token);
            var catalog = client.GetChannelsAsync(token);
            await Task.WhenAll(me, users, catalog);
            token.ThrowIfCancellationRequested();

            _me = me.Result;
            _users = users.Result.ToDictionary(user => user.Id);
            _users[_me.Id] = _me;
            _directory = new ChannelDirectory(catalog.Result, _users);
            _client = client;
            _live = client.CreateLiveConnection();
            SignInView.Visibility = Visibility.Collapsed;
            Workspace.Visibility = Visibility.Visible;
            AccountPicture.DisplayName = _me.Label;
            GetUserIcon(_me.Id)?.Bind(AccountPicture);
            ToolTipService.SetToolTip(AccountButton, $"@{_me.Name} · {server.Host}");
            ConnectionText.Text = "接続中";
            Sidebar.SetDirectory(_directory);
            _syncTimer.Start();
            _eventTimer.Start();

            _ = _live.RunAsync(
                update => DispatcherQueue.TryEnqueue(() => OnLiveEvent(client, update)),
                connected => DispatcherQueue.TryEnqueue(() => OnLiveConnection(client, connected)), token);
            _ = LoadStampsAsync(client, token);
            _ = SyncAsync(client, token);
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (!token.IsCancellationRequested)
            {
                SignInView.ShowError(ErrorText(ex, "ログインできませんでした。", signingIn: true));
            }
            client.Dispose();
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                session.Dispose();
            }
        }
        finally
        {
            SignInView.SetBusy(false);
        }
    }

    private async Task LoadStampsAsync(TraqClient client, CancellationToken token)
    {
        try
        {
            var stamps = await client.GetStampsAsync(token);
            if (_client == client)
            {
                _stamps = stamps.ToDictionary(stamp => stamp.Id);
                if (_timeline is { } timeline)
                {
                    foreach (var row in timeline.Rows.ToArray())
                    {
                        timeline.Upsert(Row(row.Data));
                    }
                }
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            // Stamps are optional for the rest of the chat. The picker can retry.
        }
    }

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        var client = EndSession();
        if (client is null)
        {
            return;
        }

        using (client)
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            try
            {
                await client.SignOutAsync(timeout.Token);
            }
            catch (Exception ex) when (IsRequestFailure(ex))
            {
                if (_client is null && _session is null && !_pageClosed)
                {
                    SignInView.ShowError("この端末からはログアウトしました。サーバー上のセッション削除は確認できませんでした。");
                }
            }
        }
    }

    private TraqClient? EndSession()
    {
        var client = _client;
        _client = null;
        _live = null;
        _syncTimer.Stop();
        _eventTimer.Stop();
        _session?.Cancel();
        _session?.Dispose();
        _session = null;
        _timeline?.Dispose();
        _timeline = null;
        _socketConnected = false;
        _syncRunning = false;
        _eventRunning = false;
        _sending = false;
        _searching = false;
        _metadataDirty = false;
        _me = null;
        _directory = null;
        _pendingMessages.Clear();
        _drafts.Clear();
        _attachments.Clear();
        AccountPicture.ClearValue(PersonPicture.ProfilePictureProperty);
        _icons.Clear();
        _stamps.Clear();
        _users.Clear();
        _unread.Clear();
        Sidebar.Reset();
        ConversationView.Reset();
        _detailsPreference = null;
        ApplyDetailsLayout();
        MessageSearch.Text = "";
        WorkspaceNotice.IsOpen = false;
        Workspace.Visibility = Visibility.Collapsed;
        SignInView.Visibility = Visibility.Visible;
        return client;
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _pageClosed = true;
        EndSession()?.Dispose();
    }

    private void Sidebar_Click(object sender, RoutedEventArgs e)
    {
        var shown = SidebarButton.IsChecked == true;
        Sidebar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(shown ? 280 : 0);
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
