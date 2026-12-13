using System.Net;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private async Task OpenConversationAsync(Conversation conversation, Message? focus = null, bool reopen = false)
    {
        if (_client is not { } client)
        {
            return;
        }
        _messageNavigation++;

        var previous = _timeline;
        if (previous is not null && !reopen && focus is null && previous.Ready && !previous.Historical
            && previous.Conversation.Key == conversation.Key && previous.Conversation.IsDirect == conversation.IsDirect)
        {
            return;
        }

        if (previous is not null)
        {
            _drafts[previous.Conversation.Key] = ConversationView.Draft;
            previous.Dispose();
        }

        var timeline = new Timeline(conversation) { Historical = focus is not null, IsLoading = true };
        _timeline = timeline;
        _pendingMessages.Clear();
        Sidebar.Select(conversation);
        ConversationView.Show(timeline, _drafts.GetValueOrDefault(conversation.Key) ?? "",
            conversation.IsDirect ? GetUserIcon(conversation.Key) : null);
        ConversationView.SetAttachment(_attachments.GetValueOrDefault(conversation.Key)?.Label);
        WorkspaceNotice.IsOpen = false;
        ConversationView.UpdateState(_sending);
        UpdateWatchedChannel();
        ShowChannelDetails();

        try
        {
            if (conversation.IsDirect && timeline.ChannelId is null)
            {
                var dm = await client.GetDirectChannelAsync(conversation.Key, timeline.Cancellation);
                if (!IsCurrent(client, timeline))
                {
                    return;
                }
                timeline.ChannelId = dm.Id;
                _metadataDirty = true;
                UpdateWatchedChannel();
            }

            var page = await client.GetMessagesAsync(
                conversation.Key, conversation.IsDirect,
                focus is null ? null : new HistoryCursor(focus.CreatedAt, 0), timeline.Cancellation);
            if (!IsCurrent(client, timeline))
            {
                return;
            }

            timeline.AppendHistory(page, Row);
            if (focus is not null)
            {
                timeline.Upsert(Row(focus));
            }

            timeline.Ready = true;
            ConversationView.ScrollToEnd(timeline);
            if (!timeline.Historical)
            {
                _ = MarkReadAsync(client, timeline);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (IsCurrent(client, timeline))
            {
                ConversationView.SetLoadingError();
                Notice(ErrorText(ex, "メッセージの読み込みに失敗しました。"));
            }
        }
        finally
        {
            if (IsCurrent(client, timeline))
            {
                timeline.IsLoading = false;
                ConversationView.UpdateState(_sending);
            }
        }
    }

    private bool IsCurrent(TraqClient client, Timeline timeline) => _client == client && _timeline == timeline;

    private async Task CatchUpAsync(TraqClient client, Timeline timeline)
    {
        await RefreshTimelineAsync(client, timeline, manual: false);
        if (IsCurrent(client, timeline))
        {
            await MarkReadAsync(client, timeline);
        }
    }

    private async Task LoadOlderAsync()
    {
        if (_client is not { } client || _timeline is not { IsLoading: false, HasMore: true, Cursor: { } cursor } timeline)
        {
            return;
        }

        timeline.IsLoading = true;
        ConversationView.UpdateState(_sending);
        try
        {
            var page = await client.GetMessagesAsync(timeline.Conversation.Key, timeline.Conversation.IsDirect,
                cursor, timeline.Cancellation);
            if (IsCurrent(client, timeline))
            {
                timeline.AppendHistory(page, Row);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (IsCurrent(client, timeline))
            {
                Notice(ErrorText(ex, "過去のメッセージを読み込めませんでした。"));
            }
        }
        finally
        {
            timeline.IsLoading = false;
            if (IsCurrent(client, timeline))
            {
                ConversationView.UpdateState(_sending);
            }
        }
    }

    private async Task GoToLatestAsync()
    {
        if (_timeline is { Historical: true } timeline)
        {
            await OpenConversationAsync(timeline.Conversation, reopen: true);
        }
        else if (_timeline is { } current)
        {
            ConversationView.ScrollToEnd(current);
        }
    }

    private async Task RefreshAsync()
    {
        if (_client is { } client && _timeline is { } timeline)
        {
            if (!timeline.Ready || timeline.Historical)
            {
                await OpenConversationAsync(timeline.Conversation, reopen: true);
            }
            else
            {
                await RefreshTimelineAsync(client, timeline, manual: true);
            }
        }
    }

    private async Task RefreshTimelineAsync(TraqClient client, Timeline timeline, bool manual)
    {
        if (timeline.IsLoading || timeline.Historical)
        {
            return;
        }

        timeline.IsLoading = true;
        ConversationView.UpdateState(_sending);
        try
        {
            var loaded = timeline.Rows.Select(row => row.Data.Id).ToHashSet();
            var page = await client.GetMessagesAsync(timeline.Conversation.Key, timeline.Conversation.IsDirect,
                cursor: null, timeline.Cancellation);
            if (!IsCurrent(client, timeline))
            {
                return;
            }

            var follow = ConversationView.IsAtEnd();
            timeline.MergeRecent(page, loaded, Row);

            if (follow)
            {
                ConversationView.ScrollToEnd(timeline);
            }
            if (manual)
            {
                WorkspaceNotice.IsOpen = false;
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (IsCurrent(client, timeline) && (manual || ex is TraqApiException { Status: HttpStatusCode.Unauthorized }))
            {
                Notice(ErrorText(ex, "履歴を更新できませんでした。"));
            }
        }
        finally
        {
            timeline.IsLoading = false;
            if (IsCurrent(client, timeline))
            {
                ConversationView.UpdateState(_sending);
            }
        }
    }
}
