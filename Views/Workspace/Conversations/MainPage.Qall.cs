using TraQ.Windows.Traq;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private async Task RefreshQallAsync()
    {
        if (_client is not { } client || _timeline is not { Conversation.IsDirect: false, ChannelId: { } channel } timeline)
        {
            return;
        }

        ConversationView.SetQallStatus("参加者を読み込み中…");
        try
        {
            var rooms = await client.GetQallRoomsAsync(timeline.Cancellation);
            if (!IsCurrent(client, timeline)) return;
            var participants = rooms.Where(room => room.RoomId == channel)
                .SelectMany(room => room.Participants ?? []).ToArray();
            ConversationView.SetQallStatus(participants.Length == 0 ? "現在の参加者はいません。"
                : $"参加者 {participants.Length} 人", string.Join("、", participants
                .Select(participant => participant.Name).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct()));
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (IsCurrent(client, timeline)) ConversationView.SetQallStatus("参加状況を取得できませんでした。");
        }
    }
}
