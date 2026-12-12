using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using TraQ.Windows.Traq;
using VirtualKey = Windows.System.VirtualKey;

namespace TraQ.Windows.Views;

internal sealed class ChatDialogs(Func<XamlRoot?> root)
{
    private bool _open;

    public Task<User?> PickUserAsync(IEnumerable<User> users) => PickAsync(
        "新しい DM", "表示名または traQ ID", "会話を開く", users,
        user => $"{user.Label}  (@{user.Name})");

    public Task<Stamp?> PickStampAsync(IEnumerable<Stamp> stamps) => PickAsync(
        "スタンプを選ぶ", "スタンプ名", "押す", stamps, stamp => $":{stamp.Name}:");

    public Task<Message?> PickSearchResultAsync(SearchResults results, Func<Message, string> describe) => PickAsync(
        $"検索結果 · {results.TotalHits:N0} 件", null, "会話を開く", results.Hits, describe);

    public async Task<string?> EditMessageAsync(string previous)
    {
        var editor = new TextBox
        {
            Text = previous,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLength = 10000,
            MinHeight = 120,
            MaxHeight = 320,
            Header = "メッセージ"
        };
        var dialog = new ContentDialog
        {
            Title = "メッセージを編集",
            Content = editor,
            PrimaryButtonText = "保存",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(previous)
        };
        editor.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(editor.Text);
        return await ShowAsync(dialog) == ContentDialogResult.Primary ? editor.Text : null;
    }

    public async Task<bool> ConfirmDeleteAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "メッセージを削除しますか？",
            PrimaryButtonText = "削除",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Close
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    private async Task<T?> PickAsync<T>(
        string title, string? searchLabel, string action, IEnumerable<T> options, Func<T, string> label)
        where T : class
    {
        var items = options.Select(item => new PickerItem<T>(item, label(item))).ToArray();
        var list = new ListView { MaxHeight = 380, SelectionMode = ListViewSelectionMode.Single };
        var panel = new StackPanel { Spacing = 10 };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = action,
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };

        if (searchLabel is not null)
        {
            var search = new TextBox { Header = searchLabel };
            search.TextChanged += (_, _) =>
            {
                var query = search.Text.Trim();
                list.ItemsSource = items.Where(item => item.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                    .Take(100).ToArray();
            };
            search.KeyDown += (_, eventArgs) =>
            {
                if (eventArgs.Key == VirtualKey.Down && list.Items.Count != 0)
                {
                    list.SelectedIndex = 0;
                    list.Focus(FocusState.Keyboard);
                    eventArgs.Handled = true;
                }
            };
            panel.Children.Add(search);
        }

        panel.Children.Add(list);
        list.ItemsSource = items.Take(100).ToArray();
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem is not null;
        return await ShowAsync(dialog) == ContentDialogResult.Primary
            && list.SelectedItem is PickerItem<T> selected ? selected.Value : null;
    }

    private async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (_open || root() is not { } xamlRoot)
        {
            return ContentDialogResult.None;
        }

        _open = true;
        try
        {
            dialog.XamlRoot = xamlRoot;
            return await dialog.ShowAsync();
        }
        finally
        {
            _open = false;
        }
    }

    private sealed record PickerItem<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }
}
