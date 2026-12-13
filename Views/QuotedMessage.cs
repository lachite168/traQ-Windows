using System.ComponentModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using TraQ.Windows.Traq;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial class QuotedMessage : INotifyPropertyChanged
{
    private static readonly SemaphoreSlim Concurrency = new(4, 4);
    private readonly TraqClient _client;
    private readonly CancellationToken _session;
    private readonly Func<Guid, User?> _getUser;
    private readonly Func<Guid, UserIcon?> _getUserIcon;
    private readonly Func<Guid, string> _getChannelPath;
    private readonly Func<string, IReadOnlyList<MessageBodyPart>> _buildBodyParts;
    private Message? _message;
    private bool _requested;

    internal QuotedMessage(Guid messageId, TraqClient client, CancellationToken session,
        Func<Guid, User?> getUser, Func<Guid, UserIcon?> getUserIcon,
        Func<Guid, string> getChannelPath, Func<string, IReadOnlyList<MessageBodyPart>> buildBodyParts)
    {
        MessageId = messageId;
        _client = client;
        _session = session;
        _getUser = getUser;
        _getUserIcon = getUserIcon;
        _getChannelPath = getChannelPath;
        _buildBodyParts = buildBodyParts;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid MessageId { get; }
    public string Author { get; private set; } = "";
    public UserIcon? Icon { get; private set; }
    public string ChannelAndTime { get; private set; } = "";
    public IReadOnlyList<MessageBodyPart> BodyParts { get; private set; } = [];
    public Visibility ContentVisibility { get; private set; } = Visibility.Collapsed;
    public Visibility StatusVisibility { get; private set; } = Visibility.Visible;

    private string _statusText = "引用メッセージを読み込み中…";
    public string StatusText
    {
        get
        {
            EnsureLoaded();
            return _statusText;
        }
        private set => _statusText = value;
    }

    internal void RefreshStamps()
    {
        if (_message is not { } message)
        {
            return;
        }

        var next = _buildBodyParts(MessageContent.Parse(message.Content).Text);
        if (!BodyParts.SequenceEqual(next))
        {
            BodyParts = next;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BodyParts)));
        }
    }

    private void EnsureLoaded()
    {
        if (_requested || _session.IsCancellationRequested)
        {
            return;
        }

        _requested = true;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var entered = false;
        try
        {
            await Concurrency.WaitAsync(_session);
            entered = true;
            var message = await _client.GetMessageAsync(MessageId, _session);
            _session.ThrowIfCancellationRequested();

            _message = message;
            Author = _getUser(message.UserId)?.Label ?? "不明なユーザー";
            Icon = _getUserIcon(message.UserId);
            ChannelAndTime = $"{_getChannelPath(message.ChannelId)} · {message.CreatedAt.ToLocalTime():g}";
            BodyParts = _buildBodyParts(MessageContent.Parse(message.Content).Text);
            ContentVisibility = Visibility.Visible;
            StatusVisibility = Visibility.Collapsed;
            NotifyAll();
        }
        catch (Exception ex) when (ex is TraqApiException or HttpRequestException or IOException
            or JsonException or OperationCanceledException or ObjectDisposedException)
        {
            if (!_session.IsCancellationRequested)
            {
                StatusText = "引用メッセージを取得できませんでした。";
                NotifyAll();
            }
        }
        finally
        {
            if (entered)
            {
                Concurrency.Release();
            }
        }
    }

    private void NotifyAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
