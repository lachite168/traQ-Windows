using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;

namespace TraQ.Windows.Views;

internal sealed class AttachmentPicker(WindowId windowId)
{
    public async Task<string?> PickUploadAsync()
    {
        var picker = new FileOpenPicker(windowId)
        {
            CommitButtonText = "選択"
        };
        picker.FileTypeFilter.Add("*");
        return (await picker.PickSingleFileAsync())?.Path;
    }

    public async Task<string?> PickDestinationAsync(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var suggested = string.Concat(name.Select(character => invalid.Contains(character) ? '_' : character));
        var picker = new FileSavePicker(windowId)
        {
            CommitButtonText = "保存",
            SuggestedFileName = string.IsNullOrWhiteSpace(suggested) ? "traQ-file" : suggested
        };
        return (await picker.PickSaveFileAsync())?.Path;
    }
}
