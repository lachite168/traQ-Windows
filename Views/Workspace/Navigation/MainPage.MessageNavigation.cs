using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;
using Launcher = Windows.System.Launcher;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private int _messageNavigation;

    private Task OpenSidebarMessageAsync(Message preview) => OpenMessageByIdAsync(preview.Id);

    private async Task OpenMessageByIdAsync(Guid messageId)
    {
        if (_client is not { } client || _session is not { } session) return;
        var request = ++_messageNavigation;
        try
        {
            var message = await client.GetMessageAsync(messageId, session.Token);
            if (_client != client || request != _messageNavigation) return;
            var conversation = await FindConversationAsync(client, message.ChannelId, session.Token);
            if (_client != client || request != _messageNavigation) return;
            if (conversation is not null) await OpenConversationAsync(conversation, message);
            else Notice("メッセージのチャンネルを開けませんでした。");
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client && request == _messageNavigation)
            {
                Notice(ErrorText(ex, "メッセージを開けませんでした。"));
            }
        }
    }

    private async Task<Conversation?> FindConversationAsync(TraqClient client, Guid id, CancellationToken token)
    {
        if (_directory?.Find(id) is { } conversation) return conversation;
        await RefreshDirectoryAsync(client, token);
        return _client == client ? _directory?.Find(id) : null;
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

            var target = await FindConversationAsync(client, hit.ChannelId, session.Token);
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
