using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private bool _openingProfile;

    private async void AccountProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_me is { } me) await ShowUserProfileAsync(me.Id);
    }

    private async Task ShowUserProfileAsync(Guid id)
    {
        if (id == Guid.Empty || _openingProfile || _client is not { } client || _session is not { } session)
        {
            return;
        }

        _openingProfile = true;
        var token = session.Token;
        try
        {
            var profile = await client.GetUserProfileAsync(id, token);
            var groups = await LoadProfileGroupsAsync(client, profile.Groups ?? [], token);
            if (_client != client || _directory is not { } directory)
            {
                return;
            }

            var home = profile.HomeChannel is Guid homeId ? directory.Find(homeId) : null;
            var result = await _dialogs.ShowProfileAsync(profile, GetUserIcon(id), home?.Path, groups, id != _me?.Id);
            if (_client != client)
            {
                return;
            }

            if (result == ContentDialogResult.Primary && id != _me?.Id)
            {
                await OpenConversationAsync((_directory ?? directory).ForUser(profile.AsUser()));
            }
            else if (result == ContentDialogResult.Secondary && home is not null)
            {
                await OpenConversationAsync(home);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client) Notice(ErrorText(ex, "プロフィールを取得できませんでした。"));
        }
        finally
        {
            if (_client == client) _openingProfile = false;
        }
    }

    private static async Task<string> LoadProfileGroupsAsync(TraqClient client, Guid[] ids, CancellationToken token)
    {
        if (ids.Length == 0) return "";
        try
        {
            var groups = await client.GetUserGroupsAsync(token);
            return string.Join("　", groups.Where(group => ids.Contains(group.Id))
                .Select(group => group.Name).Order(StringComparer.CurrentCultureIgnoreCase));
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            return "所属グループを取得できませんでした。";
        }
    }
}
