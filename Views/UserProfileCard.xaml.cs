using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

public sealed partial class UserProfileCard : UserControl
{
    public UserProfileCard() => InitializeComponent();

    internal void Show(UserProfile profile, UserIcon? icon, string? homePath, string groupNames)
    {
        DisplayName.Text = profile.AsUser().Label;
        Handle.Text = "@" + profile.Name;
        Avatar.DisplayName = DisplayName.Text;
        icon?.Bind(Avatar);
        Bio.Text = string.IsNullOrWhiteSpace(profile.Bio) ? "自己紹介はありません。" : profile.Bio;
        SetSection(HomeSection, HomePath, homePath ?? "");
        SetSection(TagSection, Tags, string.Join("　", (profile.Tags ?? [])
            .Select(tag => tag.Tag).Where(tag => !string.IsNullOrWhiteSpace(tag))));
        SetSection(GroupSection, Groups, groupNames);
    }

    private static void SetSection(StackPanel section, TextBlock label, string text)
    {
        label.Text = text;
        section.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
