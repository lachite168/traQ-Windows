using System.Net;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private async Task MarkReadAsync(TraqClient client, Timeline timeline)
    {
        if (!_windowActive || timeline.Historical || timeline.MarkingRead || timeline.ChannelId is not Guid id
            || !_unread.TryGetValue(id, out var previous))
        {
            return;
        }

        timeline.MarkingRead = true;
        try
        {
            await client.SetReadAsync(id, timeline.Cancellation);
            if (IsCurrent(client, timeline) && _unread.TryGetValue(id, out var current) && current == previous)
            {
                _unread.Remove(id);
                Sidebar.SetUnread(_unread);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            // The server remains authoritative. The next unread refresh can retry.
        }
        finally
        {
            timeline.MarkingRead = false;
        }
    }

    private void OnLiveConnection(TraqClient client, bool connected)
    {
        if (_client != client)
        {
            return;
        }

        _socketConnected = connected;
        ConnectionText.Text = connected ? "接続済み" : "再接続中";
        if (connected && _timeline is { Ready: true } timeline)
        {
            _ = RefreshTimelineAsync(client, timeline, manual: false);
        }
    }

    private void OnLiveEvent(TraqClient client, TraqEvent update)
    {
        if (_client != client)
        {
            return;
        }

        if (update.Type is "CHANNEL_CREATED" or "CHANNEL_UPDATED" or "CHANNEL_DELETED")
        {
            _metadataDirty = true;
        }
        if (_timeline is not { Historical: false } timeline || update.Id is not Guid id)
        {
            return;
        }

        if (update.Type == "MESSAGE_DELETED")
        {
            timeline.Remove(id, deleted: true);
            ConversationView.UpdateState(_sending);
        }
        else if (update.Type is "MESSAGE_CREATED" or "MESSAGE_UPDATED" or "MESSAGE_STAMPED" or "MESSAGE_UNSTAMPED"
            or "MESSAGE_PINNED" or "MESSAGE_UNPINNED")
        {
            _pendingMessages.Add(id);
        }
    }

    private async void EventTimer_Tick(object? sender, object e)
    {
        if (_eventRunning || _pendingMessages.Count == 0 || _client is not { } client
            || _timeline is not { Ready: true, Historical: false, IsLoading: false } timeline)
        {
            return;
        }

        _eventRunning = true;
        try
        {
            if (_pendingMessages.Count > 30)
            {
                _pendingMessages.Clear();
                await RefreshTimelineAsync(client, timeline, manual: false);
                return;
            }

            var ids = _pendingMessages.Take(6).ToArray();
            _pendingMessages.ExceptWith(ids);
            var follow = ConversationView.IsAtEnd();
            var messages = await Task.WhenAll(ids.Select(id => TryGetEventMessageAsync(client, timeline, id)));
            if (!IsCurrent(client, timeline))
            {
                return;
            }

            foreach (var message in messages.OfType<Message>().Where(message => message.ChannelId == timeline.ChannelId))
            {
                timeline.Upsert(Row(message));
            }
            ConversationView.UpdateState(_sending);
            if (follow)
            {
                ConversationView.ScrollToEnd(timeline);
            }
        }
        finally
        {
            if (_client == client)
            {
                _eventRunning = false;
            }
        }
    }

    private static async Task<Message?> TryGetEventMessageAsync(TraqClient client, Timeline timeline, Guid id)
    {
        try
        {
            return await client.GetMessageAsync(id, timeline.Cancellation);
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            return null;
        }
    }

    private async void SyncTimer_Tick(object? sender, object e)
    {
        if (_client is { } client && _session is { } session)
        {
            await Task.WhenAll(SyncAsync(client, session.Token), RefreshChannelDetailsAsync(),
                Sidebar.Tab == SidebarTab.Activity ? RefreshSidebarTabAsync(SidebarTab.Activity, false) : Task.CompletedTask);
        }
    }

    private async Task SyncAsync(TraqClient client, CancellationToken token)
    {
        if (_syncRunning)
        {
            return;
        }

        _syncRunning = true;
        try
        {
            var unread = client.GetUnreadAsync(token);
            var refresh = !_socketConnected && _timeline is { Ready: true } timeline
                ? RefreshTimelineAsync(client, timeline, manual: false)
                : Task.CompletedTask;
            await Task.WhenAll(unread, refresh);
            if (_client != client)
            {
                return;
            }

            var next = unread.Result.ToDictionary(item => item.ChannelId);
            var unreadChanged = _unread.Count != next.Count || _unread.Any(pair => next.GetValueOrDefault(pair.Key) != pair.Value);
            _unread = next;
            if (unreadChanged)
            {
                Sidebar.SetUnread(_unread);
            }
            if (_metadataDirty)
            {
                await RefreshDirectoryAsync(client, token);
            }
            if (_timeline is { Ready: true } open)
            {
                await MarkReadAsync(client, open);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client && ex is TraqApiException { Status: HttpStatusCode.Unauthorized })
            {
                Notice(ErrorText(ex, "接続を更新できませんでした。"));
            }
        }
        finally
        {
            if (_client == client)
            {
                _syncRunning = false;
            }
        }
    }

    private async Task RefreshDirectoryAsync(TraqClient client, CancellationToken token)
    {
        _metadataDirty = false;
        try
        {
            var channels = client.GetChannelsAsync(token);
            var users = client.GetUsersAsync(token);
            await Task.WhenAll(channels, users);
            if (_client == client)
            {
                _users = users.Result.ToDictionary(user => user.Id);
                if (_me is { } me)
                {
                    _users[me.Id] = me;
                }
                _directory = new ChannelDirectory(channels.Result, _users);
                Sidebar.SetDirectory(_directory, _users, _me);
                if (_timeline is { Conversation.IsDirect: false } open)
                {
                    UpdateChannelDetailsHeader(open.Conversation);
                }
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client)
            {
                _metadataDirty = true;
            }
            throw;
        }
    }
}
