using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using TraQ.Windows.Traq;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial class StampImage : INotifyPropertyChanged
{
    private static readonly SemaphoreSlim Concurrency = new(8, 8);
    private static readonly ConditionalWeakTable<Image, Action> Unbinders = [];
    private readonly TraqClient _client;
    private readonly Guid _id;
    private readonly CancellationToken _session;
    private BitmapImage? _image;
    private bool _requested;

    internal StampImage(TraqClient client, Guid id, CancellationToken session)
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

    internal void Bind(Image target)
    {
        Unbind(target);
        var current = Image;
        if (current is not null)
        {
            target.Source = current;
            return;
        }

        var weakTarget = new WeakReference<Image>(target);
        PropertyChangedEventHandler? handler = null;
        handler = (_, _) =>
        {
            PropertyChanged -= handler;
            if (weakTarget.TryGetTarget(out var image))
            {
                Unbinders.Remove(image);
                image.Source = _image;
            }
        };
        PropertyChanged += handler;
        Unbinders.Add(target, () => PropertyChanged -= handler);
    }

    internal static void Unbind(Image target)
    {
        if (Unbinders.TryGetValue(target, out var unbind))
        {
            Unbinders.Remove(target);
            unbind();
        }
        target.Source = null;
    }

    private async Task LoadAsync()
    {
        var entered = false;
        try
        {
            await Concurrency.WaitAsync(_session);
            entered = true;
            var bytes = await _client.GetStampImageAsync(_id, _session);
            _session.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            var image = new BitmapImage { DecodePixelHeight = 64 };
            await image.SetSourceAsync(stream);
            _session.ThrowIfCancellationRequested();
            _image = image;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }
        catch (Exception ex) when (ex is TraqApiException or HttpRequestException or OperationCanceledException
            or IOException or ObjectDisposedException or COMException or ArgumentException)
        {
            // Keep placeholder when a stamp image cannot be loaded.
        }
        finally
        {
            if (entered)
            {
                Concurrency.Release();
            }
        }
    }
}
