using System.Text.Json;
using System.Text.RegularExpressions;

namespace TraQ.Windows.Traq;

internal sealed record FileReference(Guid Id, string Name);
internal sealed record FileEmbed(string Type, Guid Id, string Raw);
internal sealed record MessageToken(string Text, Guid? StampId = null, string? StampName = null, double StampSize = 0);

internal sealed record MessageContent(string Text, IReadOnlyList<FileReference> Files, IReadOnlyList<Guid> QuotedMessageIds)
{
    private static readonly Regex Embeds = new(
        """!\{(?:[^"{}]|"(?:\\.|[^"\\])*")*\}""",
        RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    private static readonly Regex StampPattern = new(
        @":([a-zA-Z0-9_-]+)((?:\.[a-zA-Z0-9_-]+)*):",
        RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    private static readonly Regex MessageUrlPattern = new(
        @"https?://[^\s<>""']+/messages/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})",
        RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    public static MessageContent Parse(string source, Uri? server = null, bool stripQuoteEmbeds = false)
    {
        var files = new Dictionary<Guid, FileReference>();
        var quotes = new List<Guid>();
        var seenQuotes = new HashSet<Guid>();
        try
        {
            var text = Embeds.Replace(source, match => ParseEmbed(match.Value, files, quotes, seenQuotes, stripQuoteEmbeds));
            if (server is not null && text.Contains("/messages/", StringComparison.OrdinalIgnoreCase))
            {
                var authority = server.GetLeftPart(UriPartial.Authority);
                foreach (Match match in MessageUrlPattern.Matches(text))
                {
                    var end = match.Index + match.Length;
                    var validBoundary = end == text.Length || text[end] is '/' or '?' or '#' or ')' or ' ' or '\t' or '\r' or '\n';
                    if (validBoundary
                        && match.Value.StartsWith(authority, StringComparison.OrdinalIgnoreCase)
                        && Guid.TryParse(match.Groups[1].Value, out var messageId)
                        && seenQuotes.Add(messageId))
                    {
                        quotes.Add(messageId);
                    }
                }
            }
            if (stripQuoteEmbeds)
            {
                text = text.Trim();
            }
            return new MessageContent(text, files.Values.ToArray(), quotes);
        }
        catch (RegexMatchTimeoutException)
        {
            return new MessageContent(source, [], quotes);
        }
    }

    public static IReadOnlyList<MessageToken> TokenizeStamps(string text, Func<string, Stamp?> findStamp)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains(':'))
        {
            return [new MessageToken(text)];
        }

        try
        {
            var matches = StampPattern.Matches(text);
            if (matches.Count == 0)
            {
                return [new MessageToken(text)];
            }

            var resolved = new List<(int Index, int Length, Stamp Stamp, string Raw, double? ExplicitSize)>(matches.Count);
            foreach (Match match in matches)
            {
                var name = match.Groups[1].Value;
                if (findStamp(name) is { } stamp)
                {
                    resolved.Add((match.Index, match.Length, stamp, match.Value, ParseStampSize(match.Groups[2].Value)));
                }
            }

            if (resolved.Count == 0)
            {
                return [new MessageToken(text)];
            }

            var onlyStamps = true;
            var cursor = 0;
            foreach (var item in resolved)
            {
                if (!string.IsNullOrWhiteSpace(text[cursor..item.Index]))
                {
                    onlyStamps = false;
                    break;
                }
                cursor = item.Index + item.Length;
            }
            if (onlyStamps && !string.IsNullOrWhiteSpace(text[cursor..]))
            {
                onlyStamps = false;
            }

            var defaultSize = onlyStamps ? 32.0 : 24.0;
            var tokens = new List<MessageToken>(resolved.Count * 2 + 1);
            cursor = 0;
            foreach (var item in resolved)
            {
                if (item.Index > cursor)
                {
                    tokens.Add(new MessageToken(text[cursor..item.Index]));
                }
                tokens.Add(new MessageToken(item.Raw, item.Stamp.Id, item.Stamp.Name, item.ExplicitSize ?? defaultSize));
                cursor = item.Index + item.Length;
            }
            if (cursor < text.Length)
            {
                tokens.Add(new MessageToken(text[cursor..]));
            }
            return tokens;
        }
        catch (RegexMatchTimeoutException)
        {
            return [new MessageToken(text)];
        }
    }

    private static double? ParseStampSize(string effects)
    {
        if (effects.Length == 0)
        {
            return null;
        }

        double? size = null;
        foreach (var effect in effects.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            size = effect switch
            {
                "ex-large" => 48.0,
                "large" => 32.0,
                "small" => 16.0,
                _ => size
            };
        }
        return size;
    }

    public static string EmbedFile(TraqFile file) =>
        "!" + JsonSerializer.Serialize(new FileEmbed("file", file.Id, file.Name), TraqJsonContext.Default.FileEmbed);

    private static string ParseEmbed(string source, Dictionary<Guid, FileReference> files,
        List<Guid> quotes, HashSet<Guid> seenQuotes, bool stripQuoteEmbeds)
    {
        try
        {
            using var parsed = JsonDocument.Parse(source[1..]);
            var embed = parsed.RootElement;
            if (!embed.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String
                || !embed.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                || string.IsNullOrEmpty(id.GetString()))
            {
                return source;
            }

            var raw = embed.TryGetProperty("raw", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            if (type.GetString() == "file" && id.TryGetGuid(out var fileId))
            {
                var name = string.IsNullOrWhiteSpace(raw) ? "添付ファイル" : raw;
                files.TryAdd(fileId, new FileReference(fileId, name));
                return $"[添付: {name}]";
            }

            if (type.GetString() == "message")
            {
                if (id.TryGetGuid(out var messageId) && seenQuotes.Add(messageId))
                {
                    quotes.Add(messageId);
                }
                return stripQuoteEmbeds ? "" : "[引用メッセージ]";
            }

            return raw ?? source;
        }
        catch (JsonException)
        {
            return source;
        }
    }
}
