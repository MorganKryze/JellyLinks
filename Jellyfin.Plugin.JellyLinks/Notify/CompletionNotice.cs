using Jellyfin.Plugin.JellyLinks.Data;
using Jellyfin.Plugin.JellyLinks.I18n;
using Jellyfin.Plugin.JellyLinks.Library;

namespace Jellyfin.Plugin.JellyLinks.Notify;

/// <summary>The "batch downloaded" alert: sent once, when the last file of a batch is fully received.</summary>
public sealed class CompletionNotice
{
    /// <summary>How far back maintenance looks for a missed alert: a batch finished earlier is left alone.</summary>
    public const long CatchUpSeconds = 2 * 86_400;

    private readonly LinkStore _store;
    private readonly Notifier _notifier;
    private readonly ILibraryGateway _library;
    private readonly ServerLanguage _language;
    private readonly TimeProvider _clock;

    public CompletionNotice(LinkStore store, Notifier notifier, ILibraryGateway library, ServerLanguage language, TimeProvider clock)
    {
        _store = store;
        _notifier = notifier;
        _library = library;
        _language = language;
        _clock = clock;
    }

    public async Task SendIfDueAsync(long batchId)
    {
        var batch = _store.GetBatch(batchId);
        if (batch is null || batch.CompletedNotified || !_store.AllLinksComplete(batchId))
        {
            return;
        }

        // Built before the flag flips: if building fails, the batch stays pending and maintenance retries it.
        var e = new LinkEvent(EventKind.BatchCompleted, batch.UserId, _library.UserName(batch.UserId),
            BatchScope.Now(batch, _language.Current), batch.Id, Msg.Of("completed", ("n", _store.GetLinks(batchId).Count)));
        if (_store.MarkCompletedNotified(batchId))
        {
            await _notifier.PublishAsync(e).ConfigureAwait(false);
        }
    }

    /// <summary>Sends the alerts a broken download left behind (the copy failed after the last byte). Returns how many.</summary>
    public async Task<int> CatchUpAsync()
    {
        var pending = _store.PendingCompletionNotices(_clock.GetUtcNow().ToUnixTimeSeconds() - CatchUpSeconds);
        foreach (var id in pending)
        {
            await SendIfDueAsync(id).ConfigureAwait(false);
        }

        return pending.Count;
    }
}
