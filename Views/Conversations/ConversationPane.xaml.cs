using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TraQ.Windows.Traq;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI.Core;

namespace TraQ.Windows.Views;

public sealed partial class ConversationPane : UserControl
{
    private Timeline? _timeline;
    private ScrollViewer? _scrollViewer;
    private bool _awaitingInitialScroll;
    private bool _sending;
    private string? _attachment;

    internal event Action? SendRequested;
    internal event Action? OlderRequested;
    internal event Action? LatestRequested;
    internal event Action? OpenWebRequested;
    internal event Action? AttachRequested;
    internal event Action? RemoveAttachmentRequested;
    internal event Action<bool>? DetailsRequested;
    internal event Action<Guid>? ProfileRequested;
    internal event Action<bool>? FavoriteRequested;
    internal event Action<int>? SubscriptionRequested;
    internal event Action<Button, MessageRow>? MessageMenuRequested;
    internal event Action<MessageRow>? AddReactionRequested;
    internal event Action<MessageReaction>? ReactionRequested;

    public ConversationPane()
    {
        InitializeComponent();
        MessageList.Loaded += MessageList_Loaded;
    }

    internal string Draft
    {
        get => Composer.Text;
        set => Composer.Text = value;
    }

    internal void Show(Timeline timeline, string draft, UserIcon? peerIcon)
    {
        _timeline = timeline;
        _awaitingInitialScroll = !timeline.Historical;
        AttachScrollViewer();
        var conversation = timeline.Conversation;
        MessageList.ItemsSource = timeline.Rows;
        Draft = draft;
        ConversationTitle.Text = conversation.IsDirect ? conversation.Name : conversation.Path;
        ConversationTopic.Text = conversation.Topic;
        ConversationTopic.Visibility = string.IsNullOrWhiteSpace(conversation.Topic) ? Visibility.Collapsed : Visibility.Visible;
        UserIcon.Unbind(PeerPicture);
        PeerProfile.Visibility = conversation.IsDirect ? Visibility.Visible : Visibility.Collapsed;
        PeerProfile.Tag = conversation.IsDirect ? conversation.Key : null;
        if (conversation.IsDirect)
        {
            PeerPicture.DisplayName = conversation.Name;
            peerIcon?.Bind(PeerPicture);
        }
        ChannelActions.Visibility = conversation.IsDirect ? Visibility.Collapsed : Visibility.Visible;
        ConversationView.Visibility = Visibility.Visible;
        NoConversation.Visibility = Visibility.Collapsed;
        TimelineProgress.IsActive = true;
        TimelineHint.Text = "";
    }

    internal void Reset()
    {
        _timeline = null;
        _awaitingInitialScroll = false;
        _attachment = null;
        MessageList.ItemsSource = null;
        UserIcon.Unbind(PeerPicture);
        Draft = "";
        ConversationView.Visibility = Visibility.Collapsed;
        NoConversation.Visibility = Visibility.Visible;
        OlderProgress.IsActive = false;
        OlderProgress.Visibility = Visibility.Collapsed;
        TimelineProgress.IsActive = false;
    }

    internal void SetLoadingError() => TimelineHint.Text = "履歴を読み込めませんでした。";

    internal void SetDetailsOpen(bool open) => ChannelDetailsButton.IsChecked = open;

    internal void SetChannelPreferences(bool canStar, bool starred, bool canSubscribe, int level)
    {
        FavoriteButton.IsEnabled = canStar;
        FavoriteButton.IsChecked = starred;
        FavoriteIcon.Glyph = starred ? "\uE735" : "\uE734";
        NotificationButton.IsEnabled = canSubscribe;
        NotificationIcon.Glyph = level == 2 ? "\uE7ED" : "\uEA8F";
        NoSubscription.IsChecked = level == 0;
        UnreadSubscription.IsChecked = level == 1;
        NotifySubscription.IsChecked = level == 2;
    }

    internal void SetAttachment(string? label)
    {
        _attachment = label;
        UpdateState(_sending);
    }

    internal void UpdateState(bool sending)
    {
        _sending = sending;
        if (_timeline is not { } timeline)
        {
            return;
        }

        UpdateComposer();
        ComposerState.Text = timeline.Conversation.Archived
            ? "このチャンネルはアーカイブされています。"
            : _attachment is not null ? $"添付予定: {_attachment}" : "";
        ComposerState.Visibility = ComposerState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RemoveAttachmentButton.Visibility = _attachment is null ? Visibility.Collapsed : Visibility.Visible;
        RemoveAttachmentButton.IsEnabled = !_sending;
        var loadingOlder = timeline.Ready && timeline.IsLoading;
        OlderProgress.IsActive = loadingOlder;
        OlderProgress.Visibility = loadingOlder ? Visibility.Visible : Visibility.Collapsed;
        LatestButton.Visibility = timeline.Historical ? Visibility.Visible : Visibility.Collapsed;
        TimelineProgress.IsActive = !timeline.Ready && timeline.IsLoading;
        if (timeline.Ready)
        {
            if (timeline.Rows.Count == 0)
            {
                _awaitingInitialScroll = false;
            }
            TimelineHint.Text = timeline.Rows.Count == 0 ? "この会話にメッセージはありません。" : "";
        }
    }

    internal void ScrollToEnd(Timeline timeline)
    {
        if (timeline.Rows.Count == 0)
        {
            if (_timeline == timeline)
            {
                _awaitingInitialScroll = false;
            }
            return;
        }

        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_timeline == timeline)
            {
                if (timeline.Rows.Count > 0)
                {
                    MessageList.ScrollIntoView(timeline.Rows[^1]);
                }
                _awaitingInitialScroll = false;
            }
        });
    }

    internal bool IsAtEnd()
    {
        var scroll = _scrollViewer ?? FindScrollViewer(MessageList);
        return scroll is null || scroll.ScrollableHeight - scroll.VerticalOffset < 40;
    }

    private void MessageList_Loaded(object sender, RoutedEventArgs e) => AttachScrollViewer();

    private void AttachScrollViewer()
    {
        if (_scrollViewer is not null)
        {
            return;
        }

        if (FindScrollViewer(MessageList) is { } scroll)
        {
            _scrollViewer = scroll;
            _scrollViewer.ViewChanged += ScrollViewer_ViewChanged;
        }
    }

    private void ScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_awaitingInitialScroll || _scrollViewer is not { } scroll
            || _timeline is not { Ready: true, IsLoading: false, HasMore: true })
        {
            return;
        }

        if (scroll.ScrollableHeight > 0 && scroll.VerticalOffset <= 48)
        {
            OlderRequested?.Invoke();
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollViewer scroll) return scroll;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }

    private void UpdateComposer()
    {
        var canWrite = !_sending && _timeline is { Ready: true } timeline && !timeline.Conversation.Archived;
        Composer.IsEnabled = canWrite;
        AttachButton.IsEnabled = canWrite && _timeline?.ChannelId is not null;
        SendButton.IsEnabled = canWrite && (!string.IsNullOrWhiteSpace(Draft) || _attachment is not null);
    }

    private void Composer_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Composer is not null && SendButton is not null && AttachButton is not null)
        {
            UpdateComposer();
        }
    }

    private void Composer_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            SendRequested?.Invoke();
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e) => SendRequested?.Invoke();
    private void Latest_Click(object sender, RoutedEventArgs e) => LatestRequested?.Invoke();
    private void OpenWeb_Click(object sender, RoutedEventArgs e) => OpenWebRequested?.Invoke();
    private void Attach_Click(object sender, RoutedEventArgs e) => AttachRequested?.Invoke();
    private void RemoveAttachment_Click(object sender, RoutedEventArgs e) => RemoveAttachmentRequested?.Invoke();
    private void Details_Click(object sender, RoutedEventArgs e) => DetailsRequested?.Invoke(ChannelDetailsButton.IsChecked == true);
    private void Favorite_Click(object sender, RoutedEventArgs e) => FavoriteRequested?.Invoke(FavoriteButton.IsChecked == true);

    private void Notification_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string value } && int.TryParse(value, out var level))
        {
            SubscriptionRequested?.Invoke(level);
        }
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id }) ProfileRequested?.Invoke(id);
    }

    private void AddReaction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: MessageRow row })
        {
            AddReactionRequested?.Invoke(row);
        }
    }

    private void Reaction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: MessageReaction reaction })
        {
            ReactionRequested?.Invoke(reaction);
        }
    }

    private void MessageMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: MessageRow row } button)
        {
            MessageMenuRequested?.Invoke(button, row);
        }
    }
}
