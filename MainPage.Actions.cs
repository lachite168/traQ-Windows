using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;
using Windows.ApplicationModel.DataTransfer;
using Launcher = Windows.System.Launcher;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private async Task SendAsync()
    {
        if (_sending || _client is not { } client || _session is not { } session
            || _timeline is not { Ready: true } timeline || timeline.Conversation.Archived)
        {
            return;
        }

        var draft = ConversationView.Draft;
        var attachment = _attachments.GetValueOrDefault(timeline.Conversation.Key);
        if (string.IsNullOrWhiteSpace(draft) && attachment is null)
        {
            return;
        }

        _sending = true;
        ConversationView.UpdateState(true);
        WorkspaceNotice.IsOpen = false;
        try
        {
            var content = draft;
            if (attachment is not null && timeline.ChannelId is Guid channel)
            {
                if (attachment.Uploaded is null)
                {
                    await using var file = File.OpenRead(attachment.Path);
                    attachment.Uploaded = await client.UploadAsync(channel, file, attachment.Label, session.Token);
                }

                content = string.IsNullOrWhiteSpace(draft)
                    ? MessageContent.EmbedFile(attachment.Uploaded)
                    : draft + "\n" + MessageContent.EmbedFile(attachment.Uploaded);
                if (content.Length > 10000)
                {
                    Notice("添付を含むメッセージが上限を超えました。本文を短くしてください。");
                    return;
                }
            }

            // The POST belongs to its original conversation even if the user navigates while it is in flight.
            var message = await client.PostMessageAsync(timeline.Conversation.Key, timeline.Conversation.IsDirect, content, session.Token);
            if (_client != client)
            {
                return;
            }

            if (attachment is not null && _attachments.GetValueOrDefault(timeline.Conversation.Key) == attachment)
            {
                _attachments.Remove(timeline.Conversation.Key);
                if (_timeline?.Conversation.Key == timeline.Conversation.Key)
                {
                    ConversationView.SetAttachment(null);
                }
            }

            if (IsCurrent(client, timeline))
            {
                if (ConversationView.Draft == draft)
                {
                    ConversationView.Draft = "";
                    _drafts.Remove(timeline.Conversation.Key);
                }

                if (timeline.Historical)
                {
                    await OpenConversationAsync(timeline.Conversation, reopen: true);
                }
                else
                {
                    timeline.Upsert(Row(message));
                    ConversationView.ScrollToEnd(timeline);
                }
            }
            else if (_timeline?.Conversation.Key == timeline.Conversation.Key)
            {
                if (ConversationView.Draft == draft)
                {
                    ConversationView.Draft = "";
                    _drafts.Remove(timeline.Conversation.Key);
                }
                if (_timeline is { Historical: false } current)
                {
                    current.Upsert(Row(message));
                }
            }
            else if (_drafts.GetValueOrDefault(timeline.Conversation.Key) == draft)
            {
                _drafts.Remove(timeline.Conversation.Key);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex) || ex is UnauthorizedAccessException)
        {
            if (_client == client)
            {
                var explanation = ex is HttpRequestException or OperationCanceledException
                    ? "送信結果を確認できません。再送する前に履歴を更新してください。"
                    : "メッセージを送信できませんでした。";
                Notice(ErrorText(ex, explanation));
            }
        }
        finally
        {
            if (_client == client)
            {
                _sending = false;
                ConversationView.UpdateState(false);
            }
        }
    }

    private async Task NewDirectAsync()
    {
        if (_client is not { } client || _me is not { } me || _directory is null)
        {
            return;
        }

        var users = _users.Values.Where(user => user.Id != me.Id).OrderBy(user => user.Label, StringComparer.CurrentCultureIgnoreCase);
        var user = await _dialogs.PickUserAsync(users);
        if (user is not null && _client == client && _directory is { } directory)
        {
            await OpenConversationAsync(directory.ForUser(user));
        }
    }

    private async void MessageSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (_client is not { } client || _session is not { } session || _searching)
        {
            return;
        }

        var query = args.QueryText.Trim();
        if (query.Length == 0)
        {
            return;
        }

        _searching = true;
        try
        {
            var results = await client.SearchAsync(query, session.Token);
            if (_client != client)
            {
                return;
            }
            if (results.Hits.Length == 0)
            {
                Notice("一致するメッセージが見つかりませんでした。", Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational);
                return;
            }

            var hit = await _dialogs.PickSearchResultAsync(results, DescribeSearchResult);
            if (hit is null || _client != client)
            {
                return;
            }

            var target = _directory?.Find(hit.ChannelId);
            if (target is null)
            {
                await RefreshDirectoryAsync(client, session.Token);
                target = _directory?.Find(hit.ChannelId);
            }
            if (target is not null && _client == client)
            {
                await OpenConversationAsync(target, hit);
            }
            else if (_client == client)
            {
                Notice("検索結果のチャンネルを開けませんでした。");
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client)
            {
                Notice(ErrorText(ex, "メッセージを検索できませんでした。"));
            }
        }
        finally
        {
            if (_client == client)
            {
                _searching = false;
            }
        }
    }

    private string DescribeSearchResult(Message message)
    {
        var channel = _directory?.Find(message.ChannelId)?.Path ?? "チャンネル";
        var author = _users.GetValueOrDefault(message.UserId)?.Label ?? "不明なユーザー";
        var text = MessageContent.Parse(message.Content).Text.Replace('\r', ' ').Replace('\n', ' ');
        var preview = text.Length > 80 ? text[..80] + "…" : text;
        return $"{channel} · {author} · {message.CreatedAt.ToLocalTime():g}   {preview}";
    }

    private void ShowMessageMenu(Button button, MessageRow row)
    {
        if (_client is not { } client || _timeline is not { } timeline)
        {
            return;
        }

        var message = row.Data;
        var menu = new MenuFlyout();
        AddAction("本文をコピー", () => CopyText(row.Body));
        foreach (var file in row.Files)
        {
            AddAction($"保存: {file.Name}", async () => await SaveAttachmentAsync(client, timeline, file));
        }
        if (!timeline.Conversation.Archived)
        {
            AddAction(message.Pinned ? "ピン留めを解除" : "ピン留め", async () =>
            {
                await ChangeMessageAsync(client, timeline, message.Id,
                    token => client.SetPinnedAsync(message.Id, !message.Pinned, token), "ピン留めを更新できませんでした。");
                if (IsCurrent(client, timeline))
                {
                    await RefreshChannelDetailsAsync();
                }
            });
            AddAction("スタンプを追加", async () => await AddStampAsync(client, timeline, message));
            foreach (var stamp in (message.Stamps ?? []).Where(stamp => stamp.UserId == _me?.Id)
                         .Select(stamp => stamp.StampId).Distinct())
            {
                var name = _stamps.GetValueOrDefault(stamp)?.Name ?? "スタンプ";
                AddAction($":{name}: を外す", async () => await SetStampAsync(client, timeline, message.Id, stamp, add: false));
            }
            if (message.UserId == _me?.Id)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                AddAction("編集", async () => await EditMessageAsync(client, timeline, message));
                AddAction("削除", async () => await DeleteMessageAsync(client, timeline, message));
            }
        }
        menu.ShowAt(button);

        void AddAction(string label, Action action)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private static void CopyText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private async Task AddStampAsync(TraqClient client, Timeline timeline, Message message)
    {
        if (_stamps.Count == 0)
        {
            await LoadStampsAsync(client, timeline.Cancellation);
        }
        if (!IsCurrent(client, timeline))
        {
            return;
        }
        if (_stamps.Count == 0)
        {
            Notice("スタンプ一覧を取得できませんでした。");
            return;
        }

        var stamps = _stamps.Values.OrderBy(stamp => stamp.Name, StringComparer.OrdinalIgnoreCase);
        var selected = await _dialogs.PickStampAsync(stamps);
        if (selected is not null)
        {
            await SetStampAsync(client, timeline, message.Id, selected.Id, add: true);
        }
    }

    private async Task AddReactionAsync(MessageRow row)
    {
        if (_client is { } client && _timeline is { Conversation.Archived: false } timeline
            && timeline.ChannelId == row.Data.ChannelId)
        {
            await AddStampAsync(client, timeline, row.Data);
        }
    }

    private async Task ToggleReactionAsync(MessageReaction reaction)
    {
        if (_client is { } client && _timeline is { Conversation.Archived: false } timeline
            && timeline.Rows.FirstOrDefault(row => row.Data.Id == reaction.MessageId) is { } current)
        {
            var isOwn = (current.Data.Stamps ?? []).Any(stamp => stamp.StampId == reaction.StampId && stamp.UserId == _me?.Id);
            await SetStampAsync(client, timeline, reaction.MessageId, reaction.StampId, add: !isOwn);
        }
    }

    private Task SetStampAsync(TraqClient client, Timeline timeline, Guid messageId, Guid stampId, bool add) =>
        ChangeMessageAsync(client, timeline, messageId,
            token => client.SetStampAsync(messageId, stampId, add, token), "スタンプを更新できませんでした。");

    private async Task EditMessageAsync(TraqClient client, Timeline timeline, Message message)
    {
        var text = await _dialogs.EditMessageAsync(message.Content);
        if (text is not null && text != message.Content)
        {
            await ChangeMessageAsync(client, timeline, message.Id,
                token => client.EditMessageAsync(message.Id, text, token), "メッセージを編集できませんでした。");
        }
    }

    private async Task DeleteMessageAsync(TraqClient client, Timeline timeline, Message message)
    {
        if (!await _dialogs.ConfirmDeleteAsync())
        {
            return;
        }

        await ChangeMessageAsync(client, timeline, message.Id,
            token => client.DeleteMessageAsync(message.Id, token), "メッセージを削除できませんでした。", deleted: true);
    }

    private async Task ChangeMessageAsync(TraqClient client, Timeline timeline, Guid id,
        Func<CancellationToken, Task> mutation, string error, bool deleted = false)
    {
        if (!IsCurrent(client, timeline) || _session is not { } session)
        {
            return;
        }

        try
        {
            await mutation(session.Token);
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client)
            {
                Notice(ErrorText(ex, error));
            }
            return;
        }

        if (!IsCurrent(client, timeline))
        {
            return;
        }
        if (deleted)
        {
            timeline.Remove(id, deleted: true);
        }
        else if (await TryGetEventMessageAsync(client, timeline, id) is { } updated && IsCurrent(client, timeline))
        {
            var follow = ConversationView.IsAtEnd();
            timeline.Upsert(Row(updated));
            if (follow)
            {
                ConversationView.ScrollToEnd(timeline);
            }
        }
        else if (IsCurrent(client, timeline))
        {
            Notice("変更は送信されました。表示を更新してください。", Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational);
        }
        if (IsCurrent(client, timeline))
        {
            ConversationView.UpdateState(_sending);
        }
    }

    private async Task OpenWebAsync()
    {
        if (_client is { } client && _timeline is { } timeline && !timeline.Conversation.IsDirect)
        {
            var parts = timeline.Conversation.Path.TrimStart('#').Split('/').Select(Uri.EscapeDataString);
            var url = new Uri(client.Server, "/channels/" + string.Join("/", parts));
            if (!await Launcher.LaunchUriAsync(url))
            {
                Notice("Web ブラウザーを開けませんでした。");
            }
        }
    }
}
