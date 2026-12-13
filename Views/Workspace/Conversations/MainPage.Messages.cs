using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;
using Windows.ApplicationModel.DataTransfer;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private void ShowMessageMenu(Button button, MessageRow row)
    {
        if (_client is not { } client || _timeline is not { } timeline)
        {
            return;
        }

        var message = row.Data;
        var menu = new MenuFlyout();
        AddAction("本文をコピー", () => CopyText(row.Body));
        AddAction("クリップに保存", async () => await ClipMessageAsync(client, message));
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
        var selected = await _dialogs.PickStampAsync(stamps, GetStampImage);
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
}
