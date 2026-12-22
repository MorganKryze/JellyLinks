using Jellyfin.Plugin.JellyLinks.Configuration;
using Jellyfin.Plugin.JellyLinks.Data;
using Jellyfin.Plugin.JellyLinks.I18n;
using Jellyfin.Plugin.JellyLinks.Notify;
using JellyLinks.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace JellyLinks.Tests;

public class CompletionNoticeTests
{
    private const long Now = 1_800_000_000;
    private static readonly Guid User = Guid.NewGuid();

    private static (CompletionNotice Notice, FakeActivitySink Sink) Make(TempStore t)
    {
        var sink = new FakeActivitySink();
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(Now));
        var notifier = new Notifier(sink, new NoHttp(), () => new PluginConfiguration(), NullLogger<Notifier>.Instance, t.Store, clock);
        return (new CompletionNotice(t.Store, notifier, new FakeLibraryGateway(), new ServerLanguage(() => "en-US"), clock), sink);
    }

    /// <summary>A batch of two files; the first <paramref name="done"/> are fully received, their last byte at <paramref name="at"/>.</summary>
    private static long Batch(TempStore t, int done, long at)
    {
        var id = t.Store.CreateBatch(User, Now - 86_400, Now + 86_400, "Dune", TempStore.AnySelection(Guid.NewGuid()),
            new[] { TempStore.Video(Guid.NewGuid(), "a.mkv", 10), TempStore.Video(Guid.NewGuid(), "b.mkv", 10) });
        foreach (var link in t.Store.GetLinks(id).Take(done))
        {
            var sid = t.Store.InsertSession(new SessionRecord(0, link.Id, "1.1.1.1", "jd", at, at, 0, "", SessionStatuses.InProgress, true));
            t.Store.RecordProgress(t.Store.GetSession(sid)! with { LastAt = at, BytesSent = 10, Ranges = "0-9" }, 10, User, at / 86_400, 10);
        }

        return id;
    }

    private static int Completed(FakeActivitySink s) => s.Events.Count(e => e.Kind == EventKind.BatchCompleted);

    [Fact]
    public async Task A_fully_received_batch_is_announced_once()
    {
        using var t = new TempStore();
        var (notice, sink) = Make(t);
        var id = Batch(t, 2, Now);

        await notice.SendIfDueAsync(id);
        await notice.SendIfDueAsync(id);

        Assert.Equal(1, Completed(sink));
        Assert.True(t.Store.GetBatch(id)!.CompletedNotified);
    }

    [Fact]
    public async Task An_unreadable_server_language_still_announces_the_batch()
    {
        using var t = new TempStore();
        var sink = new FakeActivitySink();
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(Now));
        var broken = new ServerLanguage(() => throw new InvalidOperationException("config not ready"));
        var notifier = new Notifier(sink, new NoHttp(), () => new PluginConfiguration(), NullLogger<Notifier>.Instance, t.Store, clock, broken);
        var notice = new CompletionNotice(t.Store, notifier, new FakeLibraryGateway(), broken, clock);
        var id = Batch(t, 2, Now);

        await notice.SendIfDueAsync(id);

        Assert.Equal(1, Completed(sink));
        Assert.True(t.Store.GetBatch(id)!.CompletedNotified);
    }

    [Fact]
    public async Task A_partly_received_batch_is_not_announced()
    {
        using var t = new TempStore();
        var (notice, sink) = Make(t);
        await notice.SendIfDueAsync(Batch(t, 1, Now));
        Assert.Equal(0, Completed(sink));
    }

    [Fact]
    public async Task Maintenance_catches_up_a_missed_notice_but_not_old_batches()
    {
        using var t = new TempStore();
        var (notice, sink) = Make(t);
        var missed = Batch(t, 2, Now - 3_600);          // finished an hour ago, the notice was lost
        var old = Batch(t, 2, Now - (5 * 86_400));       // finished long before this version existed
        var partial = Batch(t, 1, Now - 3_600);

        Assert.Equal(1, await notice.CatchUpAsync());

        Assert.True(t.Store.GetBatch(missed)!.CompletedNotified);
        Assert.False(t.Store.GetBatch(old)!.CompletedNotified);
        Assert.False(t.Store.GetBatch(partial)!.CompletedNotified);
        Assert.Equal(1, Completed(sink));
    }

    private sealed class NoHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("no webhook in tests");
    }
}
