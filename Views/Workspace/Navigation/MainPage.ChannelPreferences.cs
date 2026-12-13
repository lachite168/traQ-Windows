using TraQ.Windows.Traq;
using TraQ.Windows.Views;

namespace TraQ.Windows;

public sealed partial class MainPage
{
    private IReadOnlyDictionary<Guid, int> _subscriptions = new Dictionary<Guid, int>();
    private HashSet<Guid> _stars = [];
    private bool _subscriptionsLoaded;
    private bool _starsLoaded;
    private bool _changingPreferences;
    private int _preferenceRevision;

    private void UpdateChannelPreferences()
    {
        var id = _timeline?.Conversation.Key ?? Guid.Empty;
        var canStar = _starsLoaded && !_changingPreferences;
        var canSubscribe = _subscriptionsLoaded && !_changingPreferences;
        var starred = _stars.Contains(id);
        var level = _subscriptions.GetValueOrDefault(id);
        ChannelDetails.SetPreferences(canStar, starred, canSubscribe, level);
        ConversationView.SetChannelPreferences(canStar, starred, canSubscribe, level);
    }

    private async Task SetChannelPreferenceAsync(bool? starred, int? level)
    {
        if (_client is not { } client || _session is not { } session || _changingPreferences
            || _timeline is not { Conversation.IsDirect: false } timeline) return;

        var channel = timeline.Conversation.Key;
        _preferenceRevision++;
        _changingPreferences = true;
        UpdateChannelPreferences();
        try
        {
            if (starred is bool star)
            {
                await client.SetStarAsync(channel, star, session.Token);
                if (_client != client) return;
                if (star) _stars.Add(channel);
                else _stars.Remove(channel);
                Sidebar.SetStars(_stars);
            }
            else if (level is int subscription)
            {
                await client.SetSubscriptionAsync(channel, subscription, session.Token);
                if (_client != client) return;
                var updated = new Dictionary<Guid, int>(_subscriptions) { [channel] = subscription };
                _subscriptions = updated;
                Sidebar.SetSubscriptions(updated);
            }
        }
        catch (Exception ex) when (IsRequestFailure(ex))
        {
            if (_client == client) Notice(ErrorText(ex, "チャンネルの設定を変更できませんでした。"));
        }
        finally
        {
            if (_client == client)
            {
                _changingPreferences = false;
                UpdateChannelPreferences();
            }
        }
    }
}
