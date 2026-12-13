using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial record ChannelViewerRow(Guid Id, string Name, string State, UserIcon? Icon)
{
    public string ProfileLabel => $"{Name} のプロフィールを表示";
}

[GeneratedBindableCustomProperty]
public sealed partial record ChannelChildRow(Guid Id, string Label);

[GeneratedBindableCustomProperty]
public sealed partial class ChannelPinRow
{
    internal Message Message { get; }
    public string Author { get; }
    public string Preview { get; }
    public string Date { get; }
    public string ActionLabel => $"メッセージへ移動: {Author}";

    internal ChannelPinRow(ChannelPin pin, string author)
    {
        Message = pin.Message;
        Author = author;
        Preview = MessageContent.Parse(Message.Content).Text;
        Date = Message.CreatedAt.ToLocalTime().ToString("g");
    }
}

public sealed partial class ChannelDetailsPane : UserControl
{
    private bool _settingPreferences;
    internal event Action? RefreshRequested;
    internal event Action? CloseRequested;
    internal event Action<Guid>? ChildRequested;
    internal event Action<Message>? PinRequested;
    internal event Action<bool>? StarRequested;
    internal event Action<int>? SubscriptionRequested;
    internal event Action<Guid>? ProfileRequested;

    public ChannelDetailsPane() => InitializeComponent();

    internal void ShowChannel(Conversation channel, ChannelChildRow[] children)
    {
        ChannelPath.Text = channel.Path;
        Topic.Text = string.IsNullOrWhiteSpace(channel.Topic) ? "トピックは設定されていません。" : channel.Topic;
        ChildrenSection.Visibility = children.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ChildList.ItemsSource = children;
    }

    internal void ResetActivity()
    {
        SetViewers([], "読み込み中…");
        SetPins([], "読み込み中…");
    }

    internal void SetPreferences(bool canStar, bool starred, bool canSubscribe, int level)
    {
        _settingPreferences = true;
        StarButton.IsEnabled = canStar;
        StarButton.IsChecked = starred;
        Subscription.IsEnabled = canSubscribe;
        Subscription.SelectedIndex = level is >= 0 and <= 2 ? level : 0;
        _settingPreferences = false;
    }

    internal void SetViewers(ChannelViewerRow[] viewers, string? status = null)
    {
        ViewersHeading.Text = status is null ? $"閲覧中 ({viewers.Length})" : "閲覧中";
        ViewerList.ItemsSource = viewers;
        SetStatus(ViewersStatus, status ?? (viewers.Length == 0 ? "現在の閲覧者はいません。" : ""));
    }

    internal void SetPins(ChannelPinRow[] pins, string? status = null)
    {
        PinsHeading.Text = status is null ? $"ピン留め ({pins.Length})" : "ピン留め";
        PinList.ItemsSource = pins;
        SetStatus(PinsStatus, status ?? (pins.Length == 0 ? "ピン留めされたメッセージはありません。" : ""));
    }

    private static void SetStatus(TextBlock label, string status)
    {
        label.Text = status;
        label.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    private void Star_Click(object sender, RoutedEventArgs e) => StarRequested?.Invoke(StarButton.IsChecked == true);
    private void ViewerProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ChannelViewerRow viewer }) ProfileRequested?.Invoke(viewer.Id);
    }
    private void Subscription_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingPreferences && Subscription is { SelectedIndex: >= 0 } combo)
        {
            SubscriptionRequested?.Invoke(combo.SelectedIndex);
        }
    }

    private void Child_Click(object sender, RoutedEventArgs e)
    {
        if (sender is HyperlinkButton { DataContext: ChannelChildRow child })
        {
            ChildRequested?.Invoke(child.Id);
        }
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ChannelPinRow pin })
        {
            PinRequested?.Invoke(pin.Message);
        }
    }
}
