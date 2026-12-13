using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private readonly HashSet<SidebarTab> _loadingTabs = [];

    private async Task RefreshSidebarTabAsync(SidebarTab tab, bool refresh)
    {
        if (_client is not { } client || _session is not { } session || !_loadingTabs.Add(tab)) return;
        var token = session.Token;
        var revision = _preferenceRevision;
        try
        {
            switch (tab)
            {
                case SidebarTab.Home:
                    if (_changingPreferences) return;
                    var subscriptions = client.GetSubscriptionsAsync(token);
                    var profile = refresh ? client.GetMeAsync(token) : Task.FromResult(_me!);
                    await Task.WhenAll(subscriptions, profile);
                    if (_client != client || revision != _preferenceRevision) return;
                    _subscriptions = subscriptions.Result.ToDictionary(item => item.ChannelId, item => item.Level);
                    _subscriptionsLoaded = true;
                    Sidebar.SetSubscriptions(_subscriptions);
                    if (_directory is { } directory && _me != profile.Result)
                    {
                        _me = profile.Result;
                        Sidebar.SetDirectory(directory, _users, _me);
                    }
                    UpdateChannelPreferences();
                    break;
                case SidebarTab.Channels:
                    if (_changingPreferences) return;
                    var stars = await client.GetStarsAsync(token);
                    if (_client != client || revision != _preferenceRevision) return;
                    _stars = stars.ToHashSet();
                    _starsLoaded = true;
                    Sidebar.SetStars(_stars);
                    UpdateChannelPreferences();
                    break;
                case SidebarTab.Activity:
                    // A changed checkbox can supersede a request that is already in flight.
                    while (_client == client && Sidebar.Tab == SidebarTab.Activity)
                    {
                        var subscribed = Sidebar.SubscriptionsOnly;
                        var perChannel = Sidebar.PerChannel;
                        var activity = await client.GetActivityAsync(subscribed, perChannel, token);
                        if (_client == client && subscribed == Sidebar.SubscriptionsOnly && perChannel == Sidebar.PerChannel)
                        {
                            Sidebar.SetStatus(tab, "");
                            Sidebar.SetActivity(activity);
                            break;
                        }
                    }
                    break;
                case SidebarTab.Users:
                    if (refresh) await RefreshDirectoryAsync(client, token);
                    break;
                case SidebarTab.Clips:
                    var folders = await client.GetClipFoldersAsync(token);
                    if (_client != client) return;
                    Sidebar.SetFolders(folders);
                    if (refresh && Sidebar.FolderId is Guid folder)
                    {
                        await LoadClipsAsync(folder, 0);
                        return;
                    }
                    break;
            }
            if (_client == client) Sidebar.SetStatus(tab, "");
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client) Sidebar.SetStatus(tab, ErrorText(ex, "一覧を更新できませんでした。"));
        }
        finally
        {
            if (_client == client) _loadingTabs.Remove(tab);
        }
    }

    private void ResetSidebarNavigation()
    {
        _loadingTabs.Clear();
        _loadingClips.Clear();
        _subscriptions = new Dictionary<Guid, int>();
        _stars = [];
        _subscriptionsLoaded = false;
        _starsLoaded = false;
        _changingPreferences = false;
        _messageNavigation++;
    }
}
