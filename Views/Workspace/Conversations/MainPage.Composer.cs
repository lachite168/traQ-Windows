using TraQ.Windows.Traq;
using TraQ.Windows.Views;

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
}
