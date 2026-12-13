using System.Net;
using Microsoft.UI.Xaml.Controls;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private readonly HashSet<Guid> _loadingClips = [];

    private async Task LoadClipsAsync(Guid folder, int offset)
    {
        if (_client is not { } client || _session is not { } session || !_loadingClips.Add(folder)) return;
        Sidebar.SetStatus(SidebarTab.Clips, "読み込み中…");
        try
        {
            var page = await client.GetClipsAsync(folder, offset, session.Token);
            if (_client == client && Sidebar.FolderId == folder)
            {
                Sidebar.SetStatus(SidebarTab.Clips, "");
                Sidebar.SetClips(folder, offset, page);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client && Sidebar.FolderId == folder)
            {
                Sidebar.SetStatus(SidebarTab.Clips, ErrorText(ex, "クリップを取得できませんでした。"));
            }
        }
        finally
        {
            if (_client == client) _loadingClips.Remove(folder);
        }
    }

    private async Task CreateClipFolderAsync()
    {
        if (_client is not { } client || _session is not { } session) return;
        try
        {
            var name = await _dialogs.NameClipFolderAsync();
            if (name is null || _client != client) return;
            var folder = await client.CreateClipFolderAsync(name, session.Token);
            if (_client != client) return;
            Sidebar.ShowFolder(folder);
            await RefreshSidebarTabAsync(SidebarTab.Clips, false);
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client) Notice(ErrorText(ex, "クリップフォルダを作成できませんでした。"));
        }
    }

    private async Task ClipMessageAsync(TraqClient client, Message message)
    {
        if (_client != client || _session is not { } session) return;
        try
        {
            var folders = await client.GetClipFoldersAsync(session.Token);
            if (_client != client) return;
            if (folders.Length == 0)
            {
                var name = await _dialogs.NameClipFolderAsync();
                if (name is null || _client != client) return;
                folders = [await client.CreateClipFolderAsync(name, session.Token)];
            }
            var folder = folders.Length == 1 ? folders[0] : await _dialogs.PickClipFolderAsync(folders);
            if (folder is null || _client != client) return;
            await client.AddClipAsync(folder.Id, message.Id, session.Token);
            if (_client == client)
            {
                Sidebar.SetFolders(folders);
                Notice($"「{folder.Name}」にクリップしました。", InfoBarSeverity.Success);
                if (Sidebar.FolderId == folder.Id) await LoadClipsAsync(folder.Id, 0);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client)
            {
                Notice(ex is TraqApiException { Status: HttpStatusCode.Conflict }
                    ? "そのフォルダにはすでにクリップされています。" : ErrorText(ex, "クリップを保存できませんでした。"));
            }
        }
    }
}
