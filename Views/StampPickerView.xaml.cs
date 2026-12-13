using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TraQ.Windows.Traq;
using VirtualKey = Windows.System.VirtualKey;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial class StampPickerItem
{
    internal Stamp Stamp { get; }
    public string Name => Stamp.Name;
    public string Label => $":{Stamp.Name}:";
    public StampImage? Image { get; }

    internal StampPickerItem(Stamp stamp, StampImage? image)
    {
        Stamp = stamp;
        Image = image;
    }
}

public sealed partial class StampPickerView : UserControl
{
    private readonly StampPickerItem[] _all;

    internal event Action<Stamp?>? SelectionChanged;
    internal event Action<Stamp>? StampActivated;
    internal Stamp? SelectedStamp => (StampGrid.SelectedItem as StampPickerItem)?.Stamp;

    internal StampPickerView(IEnumerable<Stamp> stamps, Func<Guid, StampImage?> getStampImage)
    {
        InitializeComponent();
        _all = stamps.Select(stamp => new StampPickerItem(stamp, getStampImage(stamp.Id))).ToArray();
        StampGrid.ItemsSource = _all;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim().Trim(':');
        StampGrid.ItemsSource = query.Length == 0
            ? _all
            : _all.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down && StampGrid.Items.Count > 0)
        {
            StampGrid.SelectedIndex = 0;
            StampGrid.Focus(FocusState.Keyboard);
            e.Handled = true;
        }
    }

    private void StampGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var stamp = SelectedStamp;
        SelectedLabel.Text = stamp is null ? "スタンプを選択してください" : $":{stamp.Name}:";
        SelectionChanged?.Invoke(stamp);
    }

    private void StampGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (SelectedStamp is { } stamp)
        {
            StampActivated?.Invoke(stamp);
        }
    }
}
