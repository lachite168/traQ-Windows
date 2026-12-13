using System.Runtime.InteropServices;
using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    internal void ConfigureAttachmentPicker(Microsoft.UI.WindowId windowId) =>
        _attachmentPicker = new AttachmentPicker(windowId);

    private async Task AttachAsync()
    {
        if (_timeline is not { Ready: true } timeline || timeline.Conversation.Archived
            || _attachmentPicker is not { } picker || _pickingFile)
        {
            return;
        }

        _pickingFile = true;
        try
        {
            var path = await picker.PickUploadAsync();
            if (path is not null && _timeline == timeline)
            {
                var attachment = new PendingAttachment(path);
                _attachments[timeline.Conversation.Key] = attachment;
                ConversationView.SetAttachment(attachment.Label);
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException)
        {
            Notice("ファイルを選択できませんでした。");
        }
        finally
        {
            _pickingFile = false;
        }
    }

    private void RemoveAttachment()
    {
        if (_timeline is { } timeline && !_sending)
        {
            _attachments.Remove(timeline.Conversation.Key);
            ConversationView.SetAttachment(null);
        }
    }

    private async Task SaveAttachmentAsync(TraqClient client, Timeline timeline, FileReference file)
    {
        if (!IsCurrent(client, timeline) || _session is not { } session
            || _attachmentPicker is not { } picker || _pickingFile)
        {
            return;
        }

        _pickingFile = true;
        try
        {
            var metadata = await client.GetFileAsync(file.Id, session.Token);
            if (!IsCurrent(client, timeline))
            {
                return;
            }

            var destination = await picker.PickDestinationAsync(metadata.Name);
            if (destination is not null && _client == client)
            {
                await DownloadToPathAsync(client, file.Id, destination, session.Token);
                if (_client == client)
                {
                    Notice("添付ファイルを保存しました。", Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success);
                }
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex) || ex is COMException or UnauthorizedAccessException)
        {
            if (_client == client)
            {
                Notice(ErrorText(ex, "添付ファイルを保存できませんでした。"));
            }
        }
        finally
        {
            _pickingFile = false;
        }
    }

    private static async Task DownloadToPathAsync(TraqClient client, Guid id, string path, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(path) ?? throw new IOException("The save location has no parent folder.");
        var temporary = Path.Combine(directory, $".traq-download-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await client.DownloadAsync(id, target, token);
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Preserve the original download result if a different process holds the scratch file.
            }
        }
    }

    private sealed class PendingAttachment(string path)
    {
        public string Path { get; } = path;
        public string Label => System.IO.Path.GetFileName(Path);
        public TraqFile? Uploaded { get; set; }
    }
}
