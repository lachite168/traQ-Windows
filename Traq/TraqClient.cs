using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace TraQ.Windows.Traq;

internal sealed class TraqClient : IDisposable
{
    private const int PageSize = 50;
    private readonly HttpClient _http;
    private readonly CookieContainer _cookies = new();

    public Uri Server { get; }

    public TraqClient(Uri server)
    {
        Server = server;
        _http = new HttpClient(new HttpClientHandler
        {
            CookieContainer = _cookies,
            AllowAutoRedirect = false
        })
        {
            BaseAddress = new Uri(server, "/api/v3/"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public static bool TryParseServer(string input, out Uri server)
    {
        if (Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/"
            && uri.Query.Length == 0 && uri.Fragment.Length == 0)
        {
            server = uri;
            return true;
        }

        server = null!;
        return false;
    }

    public Task SignInAsync(string name, string password, CancellationToken token) =>
        SendAsync(HttpMethod.Post, "login", Json(new SignInRequest(name, password)), token);

    public Task SignOutAsync(CancellationToken token) =>
        SendAsync(HttpMethod.Post, "logout", body: null, token);

    public Task<User> GetMeAsync(CancellationToken token) => GetAsync<User>("users/me", token);
    public Task<User[]> GetUsersAsync(CancellationToken token) => GetAsync<User[]>("users", token);
    public Task<UserProfile> GetUserProfileAsync(Guid id, CancellationToken token) =>
        GetAsync<UserProfile>($"users/{id}", token);
    public Task<UserGroup[]> GetUserGroupsAsync(CancellationToken token) => GetAsync<UserGroup[]>("groups", token);
    public Task<ChannelCatalog> GetChannelsAsync(CancellationToken token) =>
        GetAsync<ChannelCatalog>("channels?include-dm=true", token);
    public Task<DirectChannel> GetDirectChannelAsync(Guid user, CancellationToken token) =>
        GetAsync<DirectChannel>($"users/{user}/dm-channel", token);
    public Task<UnreadChannel[]> GetUnreadAsync(CancellationToken token) =>
        GetAsync<UnreadChannel[]>("users/me/unread", token);
    public Task<Guid[]> GetStarsAsync(CancellationToken token) => GetAsync<Guid[]>("users/me/stars", token);
    public Task SetStarAsync(Guid channel, bool starred, CancellationToken token) => starred
        ? SendAsync(HttpMethod.Post, "users/me/stars", Json(new StarRequest(channel)), token)
        : SendAsync(HttpMethod.Delete, $"users/me/stars/{channel}", body: null, token);
    public Task<ChannelSubscription[]> GetSubscriptionsAsync(CancellationToken token) =>
        GetAsync<ChannelSubscription[]>("users/me/subscriptions", token);
    public Task SetSubscriptionAsync(Guid channel, int level, CancellationToken token) =>
        SendAsync(HttpMethod.Put, $"users/me/subscriptions/{channel}", Json(new SubscriptionRequest(level)), token);
    public Task<Message[]> GetActivityAsync(bool subscriptionsOnly, bool perChannel, CancellationToken token) =>
        GetAsync<Message[]>($"activity/timeline?limit=50&all={(subscriptionsOnly ? "false" : "true")}&per_channel={(perChannel ? "true" : "false")}", token);
    public Task<ClipFolder[]> GetClipFoldersAsync(CancellationToken token) => GetAsync<ClipFolder[]>("clip-folders", token);
    public async Task<ClipFolder> CreateClipFolderAsync(string name, CancellationToken token)
    {
        using var response = await SendRequestAsync(HttpMethod.Post, "clip-folders",
            Json(new ClipFolderRequest(name, "")), token);
        return await ReadAsync<ClipFolder>(response, token);
    }
    public Task AddClipAsync(Guid folder, Guid message, CancellationToken token) =>
        SendAsync(HttpMethod.Post, $"clip-folders/{folder}/messages", Json(new ClipMessageRequest(message)), token);
    public async Task<ClipPage> GetClipsAsync(Guid folder, int offset, CancellationToken token)
    {
        var path = FormattableString.Invariant($"clip-folders/{folder}/messages?limit={PageSize}&offset={offset}&order=desc");
        using var response = await SendRequestAsync(HttpMethod.Get, path, body: null, token);
        var clips = await ReadAsync<ClippedMessage[]>(response, token);
        return new ClipPage(clips, HasMore(response, clips.Length));
    }
    public Task<ChannelViewer[]> GetChannelViewersAsync(Guid id, CancellationToken token) =>
        GetAsync<ChannelViewer[]>($"channels/{id}/viewers", token);
    public Task<QallRoom[]> GetQallRoomsAsync(CancellationToken token) => GetAsync<QallRoom[]>("qall/rooms", token);
    public Task<ChannelPin[]> GetChannelPinsAsync(Guid id, CancellationToken token) =>
        GetAsync<ChannelPin[]>($"channels/{id}/pins", token);
    public Task<Stamp[]> GetStampsAsync(CancellationToken token) =>
        GetAsync<Stamp[]>("stamps?include-unicode=true", token);
    public Task<TraqFile> GetFileAsync(Guid id, CancellationToken token) => GetAsync<TraqFile>($"files/{id}/meta", token);
    public Task<Message> GetMessageAsync(Guid id, CancellationToken token) =>
        GetAsync<Message>($"messages/{id}", token);

    public async Task<byte[]> GetUserIconAsync(Guid id, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await SendRequestAsync(HttpMethod.Get, $"users/{id}/icon", body: null,
            timeout.Token, HttpCompletionOption.ResponseHeadersRead);
        await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, timeout.Token);
        return await response.Content.ReadAsByteArrayAsync(timeout.Token);
    }

    public async Task<byte[]> GetStampImageAsync(Guid id, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await SendRequestAsync(HttpMethod.Get, $"stamps/{id}/image", body: null,
            timeout.Token, HttpCompletionOption.ResponseHeadersRead);
        await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, timeout.Token);
        return await response.Content.ReadAsByteArrayAsync(timeout.Token);
    }

    public async Task<MessagePage> GetMessagesAsync(
        Guid conversationId, bool direct, HistoryCursor? cursor, CancellationToken token)
    {
        var target = direct ? $"users/{conversationId}/messages" : $"channels/{conversationId}/messages";
        var path = $"{target}?limit={PageSize}&order=desc";
        if (cursor is not null)
        {
            var until = Uri.EscapeDataString(cursor.Until.ToString("O", CultureInfo.InvariantCulture));
            path += FormattableString.Invariant($"&inclusive=true&until={until}&offset={cursor.Offset}");
        }

        using var response = await SendRequestAsync(HttpMethod.Get, path, body: null, token);
        var messages = await ReadAsync<Message[]>(response, token);
        return new MessagePage(messages, HasMore(response, messages.Length));
    }

    private static bool HasMore(HttpResponseMessage response, int count) =>
        response.Headers.TryGetValues("X-TRAQ-MORE", out var values)
            ? string.Equals(values.FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase)
            : count == PageSize;

    public async Task<Message> PostMessageAsync(Guid id, bool direct, string content, CancellationToken token)
    {
        var path = direct ? $"users/{id}/messages" : $"channels/{id}/messages";
        using var response = await SendRequestAsync(HttpMethod.Post, path,
            Json(new WriteMessageRequest(content, true, Guid.NewGuid().ToString("N"))), token);
        return await ReadAsync<Message>(response, token);
    }

    public Task EditMessageAsync(Guid id, string content, CancellationToken token) =>
        SendAsync(HttpMethod.Put, $"messages/{id}", Json(new WriteMessageRequest(content, true)), token);

    public Task DeleteMessageAsync(Guid id, CancellationToken token) =>
        SendAsync(HttpMethod.Delete, $"messages/{id}", body: null, token);

    public Task SetPinnedAsync(Guid id, bool pinned, CancellationToken token) =>
        SendAsync(pinned ? HttpMethod.Post : HttpMethod.Delete, $"messages/{id}/pin", body: null, token);

    public Task SetReadAsync(Guid id, CancellationToken token) =>
        SendAsync(HttpMethod.Delete, $"users/me/unread/{id}", body: null, token);

    public Task SetStampAsync(Guid messageId, Guid stampId, bool add, CancellationToken token) =>
        add
            ? SendAsync(HttpMethod.Post, $"messages/{messageId}/stamps/{stampId}", Json(new AddStampRequest(1)), token)
            : SendAsync(HttpMethod.Delete, $"messages/{messageId}/stamps/{stampId}", body: null, token);

    public Task<SearchResults> SearchAsync(string query, CancellationToken token) =>
        GetAsync<SearchResults>("messages?limit=50&sort=createdAt&word=" + Uri.EscapeDataString(query), token);

    public async Task<TraqFile> UploadAsync(Guid channel, Stream file, string name, CancellationToken token)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent(channel.ToString()), "channelId");
        body.Add(new StreamContent(file), "file", name);
        using var response = await SendRequestAsync(HttpMethod.Post, "files", body, token);
        return await ReadAsync<TraqFile>(response, token);
    }

    public async Task DownloadAsync(Guid id, Stream target, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(3));
        using var response = await SendRequestAsync(
            HttpMethod.Get, $"files/{id}", body: null, lifetime.Token, HttpCompletionOption.ResponseHeadersRead);
        await response.Content.CopyToAsync(target, lifetime.Token);
    }

    public TraqLiveConnection CreateLiveConnection() =>
        new(new UriBuilder(new Uri(Server, "/api/v3/ws"))
        {
            Scheme = Server.Scheme == Uri.UriSchemeHttps ? "wss" : "ws"
        }.Uri, Server, _cookies);

    public void Dispose() => _http.Dispose();

    private async Task<T> GetAsync<T>(string path, CancellationToken token)
    {
        using var response = await SendRequestAsync(HttpMethod.Get, path, body: null, token);
        return await ReadAsync<T>(response, token);
    }

    private async Task SendAsync(HttpMethod method, string path, HttpContent? body, CancellationToken token)
    {
        using var response = await SendRequestAsync(method, path, body, token);
    }

    private async Task<HttpResponseMessage> SendRequestAsync(
        HttpMethod method, string path, HttpContent? body, CancellationToken token,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body };

        var response = await _http.SendAsync(request, completion, token);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var status = response.StatusCode;
        response.Dispose();
        throw new TraqApiException(status);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken token) =>
        await response.Content.ReadFromJsonAsync(JsonType<T>(), token)
        ?? throw new JsonException("traQ response is empty.");

    private static ByteArrayContent Json<T>(T value)
    {
        // traQ requires Content-Length on message writes. JsonContent streams with an unknown length.
        var body = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(value, JsonType<T>()));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return body;
    }

    private static JsonTypeInfo<T> JsonType<T>() =>
        (JsonTypeInfo<T>)(TraqJsonContext.Default.GetTypeInfo(typeof(T))
            ?? throw new InvalidOperationException($"No traQ JSON metadata for {typeof(T).Name}."));
}

internal sealed class TraqApiException(HttpStatusCode status) : Exception($"traQ HTTP {(int)status}")
{
    public HttpStatusCode Status { get; } = status;
}
