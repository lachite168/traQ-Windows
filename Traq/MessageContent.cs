using System.Text.Json;
using System.Text.RegularExpressions;

namespace TraQ.Windows.Traq;

internal sealed record FileReference(Guid Id, string Name);
internal sealed record FileEmbed(string Type, Guid Id, string Raw);

internal sealed record MessageContent(string Text, IReadOnlyList<FileReference> Files)
{
    private static readonly Regex Embeds = new(
        """!\{(?:[^"{}]|"(?:\\.|[^"\\])*")*\}""",
        RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));

    public static MessageContent Parse(string source)
    {
        var files = new Dictionary<Guid, FileReference>();
        try
        {
            var text = Embeds.Replace(source, match => ParseEmbed(match.Value, files));
            return new MessageContent(text, files.Values.ToArray());
        }
        catch (RegexMatchTimeoutException)
        {
            return new MessageContent(source, []);
        }
    }

    public static string EmbedFile(TraqFile file) =>
        "!" + JsonSerializer.Serialize(new FileEmbed("file", file.Id, file.Name), TraqJsonContext.Default.FileEmbed);

    private static string ParseEmbed(string source, Dictionary<Guid, FileReference> files)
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

            return type.GetString() == "message" ? "[引用メッセージ]" : raw ?? source;
        }
        catch (JsonException)
        {
            return source;
        }
    }
}
