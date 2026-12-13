using System.Collections.ObjectModel;
using TraQ.Windows.Traq;

namespace TraQ.Windows.Views;

internal sealed class Timeline : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();

    public Timeline(Conversation conversation)
    {
        Conversation = conversation;
        ChannelId = conversation.ChannelId;
        Cancellation = _lifetime.Token;
    }

    public Conversation Conversation { get; }
    public Guid? ChannelId { get; set; }
    public ObservableCollection<MessageRow> Rows { get; } = [];
    public HashSet<Guid> Deleted { get; } = [];
    public HistoryCursor? Cursor { get; private set; }
    public bool HasMore { get; set; }
    public bool IsLoading { get; set; }
    public bool MarkingRead { get; set; }
    public bool Ready { get; set; }
    public bool Historical { get; set; }

    public CancellationToken Cancellation { get; }

    public void AppendHistory(MessagePage page, Func<Message, MessageRow> rowFactory)
    {
        var cursor = Cursor;
        if (page.Messages.Length > 0)
        {
            var oldest = page.Messages.Min(message => message.CreatedAt);
            var offset = page.Messages.Count(message => message.CreatedAt == oldest);
            if (cursor?.Until == oldest)
            {
                offset += cursor.Offset;
            }
            Cursor = new HistoryCursor(oldest, offset);
        }
        HasMore = page.HasMore && Cursor is not null && Cursor != cursor;
        foreach (var message in page.Messages)
        {
            Upsert(rowFactory(message));
        }
    }

    public void MergeRecent(MessagePage page, HashSet<Guid> loaded, Func<Message, MessageRow> rowFactory)
    {
        var recent = page.Messages.Select(message => message.Id).ToHashSet();
        var earliest = page.Messages.Length == 0 ? (DateTimeOffset?)null : page.Messages.Min(message => message.CreatedAt);
        var latest = page.Messages.Length == 0 ? (DateTimeOffset?)null : page.Messages.Max(message => message.CreatedAt);
        var beforeRefresh = Rows.Where(row => loaded.Contains(row.Data.Id)).ToArray();
        if (page.HasMore && beforeRefresh.Length > 0 && earliest > beforeRefresh[^1].Data.CreatedAt)
        {
            // A reconnect missed more than one page. Keep a continuous, pageable range.
            foreach (var row in beforeRefresh)
            {
                Remove(row.Data.Id, deleted: false);
            }
            Cursor = null;
        }

        foreach (var existing in beforeRefresh.Where(row => (!page.HasMore || row.Data.CreatedAt > earliest)
                     && !recent.Contains(row.Data.Id) && (latest is null || row.Data.CreatedAt <= latest)).ToArray())
        {
            Remove(existing.Data.Id, deleted: false);
        }

        if (Cursor is null)
        {
            AppendHistory(page, rowFactory);
            return;
        }

        foreach (var message in page.Messages)
        {
            Upsert(rowFactory(message));
        }
    }

    public void Upsert(MessageRow row)
    {
        if (Deleted.Contains(row.Data.Id))
        {
            return;
        }

        var existing = Rows.FirstOrDefault(item => item.Data.Id == row.Data.Id);
        if (existing is not null)
        {
            if (existing.Data.UpdatedAt > row.Data.UpdatedAt)
            {
                return;
            }
            if (existing.Body != row.Body || existing.Time != row.Time || existing.Author != row.Author
                || !existing.BodyParts.SequenceEqual(row.BodyParts)
                || !existing.Reactions.SequenceEqual(row.Reactions) || existing.Data.Content != row.Data.Content
                || existing.Data.Pinned != row.Data.Pinned
                || !(existing.Data.Stamps ?? []).SequenceEqual(row.Data.Stamps ?? []))
            {
                Rows[Rows.IndexOf(existing)] = row;
            }
            return;
        }

        var lower = 0;
        var upper = Rows.Count;
        while (lower < upper)
        {
            var middle = lower + (upper - lower) / 2;
            var item = Rows[middle].Data;
            var order = item.CreatedAt.CompareTo(row.Data.CreatedAt);
            if (order == 0)
            {
                order = item.Id.CompareTo(row.Data.Id);
            }

            if (order < 0) lower = middle + 1;
            else upper = middle;
        }

        Rows.Insert(lower, row);
    }

    public void Remove(Guid id, bool deleted)
    {
        if (deleted)
        {
            Deleted.Add(id);
        }

        var row = Rows.FirstOrDefault(item => item.Data.Id == id);
        if (row is not null)
        {
            Rows.Remove(row);
        }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
