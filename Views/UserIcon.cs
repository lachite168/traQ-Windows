using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using TraQ.Windows.Traq;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial class UserIcon : INotifyPropertyChanged
{
    private static readonly ConditionalWeakTable<PersonPicture, Action> Unbinders = [];
    private readonly TraqClient _client;
    private readonly Guid _id;
    private readonly CancellationToken _session;
    private BitmapImage? _image;
    private bool _requested;

    internal UserIcon(TraqClient client, Guid id, CancellationToken session)
    {
        _client = client;
        _id = id;
        _session = session;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public BitmapImage? Image
    {
        get
        {
            if (!_requested && !_session.IsCancellationRequested)
            {
                _requested = true;
                _ = LoadAsync();
            }
            return _image;
        }
    }

    internal void Bind(PersonPicture picture)
    {
        Unbind(picture);
        var current = Image;
        if (current is not null)
        {
            picture.ProfilePicture = current;
            return;
        }

        var weakPicture = new WeakReference<PersonPicture>(picture);
        PropertyChangedEventHandler? handler = null;
        handler = (_, _) =>
        {
            PropertyChanged -= handler;
            if (weakPicture.TryGetTarget(out var target))
            {
                Unbinders.Remove(target);
                target.ProfilePicture = _image;
            }
        };
        PropertyChanged += handler;
        Unbinders.Add(picture, () => PropertyChanged -= handler);
    }

    internal static void Unbind(PersonPicture picture)
    {
        if (Unbinders.TryGetValue(picture, out var unbind))
        {
            Unbinders.Remove(picture);
            unbind();
        }
        picture.ClearValue(PersonPicture.ProfilePictureProperty);
    }

    private async Task LoadAsync()
    {
        try
        {
            var bytes = await _client.GetUserIconAsync(_id, _session);
            _session.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            var image = new BitmapImage { DecodePixelWidth = 96 };
            await image.SetSourceAsync(stream);
            _session.ThrowIfCancellationRequested();
            _image = image;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }
        catch (Exception ex) when (ex is TraqApiException or HttpRequestException or OperationCanceledException
            or IOException or ObjectDisposedException or COMException or ArgumentException)
        {
            // PersonPicture keeps its initials when an icon cannot be loaded.
        }
    }
}
