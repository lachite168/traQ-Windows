using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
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
            Sidebar.SetDirectory(_directory, _users, _me);
            _ = RefreshSidebarTabAsync(SidebarTab.Home, false);
            _ = RefreshSidebarTabAsync(SidebarTab.Channels, false);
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
                _stampsByName = stamps.GroupBy(stamp => stamp.Name, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
                foreach (var quote in _quotedMessages.Values)
                {
                    quote.RefreshStamps();
                }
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
        UserIcon.Unbind(AccountPicture);
        _icons.Clear();
        _stampImages.Clear();
        _quotedMessages.Clear();
        _stamps.Clear();
        _stampsByName.Clear();
        _users.Clear();
        _unread.Clear();
        Sidebar.Reset();
        ResetSidebarNavigation();
        ConversationView.Reset();
        _detailsOpen = false;
        _openingProfile = false;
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
}
