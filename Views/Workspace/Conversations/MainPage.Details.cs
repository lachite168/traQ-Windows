using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private bool? _detailsPreference;
    private Timeline? _loadingDetails;

    private bool WantsChannelDetails => _timeline is { Conversation.IsDirect: false }
        && (_detailsPreference ?? ConversationLayout.ActualWidth >= 780);

    private void SetDetailsOpen(bool open)
    {
        _detailsPreference = open;
        ApplyDetailsLayout();
    }

    private void ApplyDetailsLayout()
    {
        var wasOpen = ConversationLayout.IsPaneOpen;
        var open = WantsChannelDetails;
        ConversationLayout.DisplayMode = ConversationLayout.ActualWidth >= 780
            ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
        ConversationLayout.IsPaneOpen = open;
        ConversationView.SetDetailsOpen(open);
        if (open && !wasOpen)
        {
            _ = RefreshChannelDetailsAsync();
        }
    }

    private void ConversationLayout_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyDetailsLayout();

    private void ConversationLayout_PaneClosed(SplitView sender, object args)
    {
        if (!sender.IsPaneOpen && WantsChannelDetails)
        {
            SetDetailsOpen(false);
        }
    }

    private void ShowChannelDetails()
    {
        if (_timeline is not { Conversation.IsDirect: false } timeline)
        {
            ApplyDetailsLayout();
            return;
        }

        UpdateChannelDetailsHeader(timeline.Conversation);
        UpdateChannelPreferences();
        ChannelDetails.ResetActivity();
        var wasOpen = ConversationLayout.IsPaneOpen;
        ApplyDetailsLayout();
        if (wasOpen && ConversationLayout.IsPaneOpen)
        {
            _ = RefreshChannelDetailsAsync();
        }
    }

    private void UpdateChannelDetailsHeader(Conversation conversation)
    {
        var current = _directory?.Find(conversation.Key) ?? conversation;
        var children = _directory?.Public.Where(channel => channel.ParentId == current.Key)
            .OrderBy(channel => channel.Name, StringComparer.OrdinalIgnoreCase)
            .Select(channel => new ChannelChildRow(channel.Key, $"#{channel.Name}"))
            .ToArray() ?? [];
        ChannelDetails.ShowChannel(current, children);
    }

    private async Task RefreshChannelDetailsAsync()
    {
        if (!ConversationLayout.IsPaneOpen || _client is not { } client
            || _timeline is not { Conversation.IsDirect: false, ChannelId: { } id } timeline
            || _loadingDetails == timeline)
        {
            return;
        }

        _loadingDetails = timeline;
        try
        {
            await Task.WhenAll(LoadViewersAsync(), LoadPinsAsync());
        }
        finally
        {
            if (_loadingDetails == timeline)
            {
                _loadingDetails = null;
            }
        }

        async Task LoadViewersAsync()
        {
            try
            {
                var viewers = await client.GetChannelViewersAsync(id, timeline.Cancellation);
                if (IsCurrent(client, timeline))
                {
                    var rows = viewers.Where(viewer => viewer.State != "none").DistinctBy(viewer => viewer.UserId)
                        .Select(viewer => new ChannelViewerRow(
                            _users.GetValueOrDefault(viewer.UserId)?.Label ?? "不明なユーザー",
                            viewer.State == "editing" ? "入力中" : "",
                            GetUserIcon(viewer.UserId)))
                        .OrderBy(viewer => viewer.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToArray();
                    ChannelDetails.SetViewers(rows);
                }
            }
            catch (Exception ex) when (IsRequestFailure(ex))
            {
                if (IsCurrent(client, timeline))
                {
                    ChannelDetails.SetViewers([], ErrorText(ex, "閲覧者を取得できませんでした。"));
                }
            }
        }

        async Task LoadPinsAsync()
        {
            try
            {
                var pins = await client.GetChannelPinsAsync(id, timeline.Cancellation);
                if (IsCurrent(client, timeline))
                {
                    var rows = pins.OrderByDescending(pin => pin.PinnedAt)
                        .Select(pin => new ChannelPinRow(pin,
                            _users.GetValueOrDefault(pin.Message.UserId)?.Label ?? "不明なユーザー"))
                        .ToArray();
                    ChannelDetails.SetPins(rows);
                }
            }
            catch (Exception ex) when (IsRequestFailure(ex))
            {
                if (IsCurrent(client, timeline))
                {
                    ChannelDetails.SetPins([], ErrorText(ex, "ピン留めを取得できませんでした。"));
                }
            }
        }
    }

    private async Task OpenDetailChildAsync(Guid id)
    {
        if (_directory?.Find(id) is { } channel)
        {
            CloseOverlayDetails();
            await OpenConversationAsync(channel);
        }
    }

    private async Task OpenDetailPinAsync(Message message)
    {
        if (_timeline is { } timeline && message.ChannelId == timeline.ChannelId)
        {
            CloseOverlayDetails();
            await OpenConversationAsync(timeline.Conversation, message);
        }
    }

    private void CloseOverlayDetails()
    {
        if (ConversationLayout.DisplayMode == SplitViewDisplayMode.Overlay)
        {
            SetDetailsOpen(false);
        }
    }
}
