using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

public sealed class UserIcon : INotifyPropertyChanged
{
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

    internal void Bind(PersonPicture picture) =>
        picture.SetBinding(PersonPicture.ProfilePictureProperty, new Binding
        {
            Source = this,
            Path = new PropertyPath(nameof(Image)),
            Mode = BindingMode.OneWay
        });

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
