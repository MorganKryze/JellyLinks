using Jellyfin.Plugin.JellyLinks.Data;
using JellyLinks.Tests.Fakes;
using Xunit;

namespace JellyLinks.Tests;

public class LinkStoreTests
{
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Item = Guid.NewGuid();

    [Fact]
    public void Migrate_is_idempotent()
    {
        using var t = new TempStore();
        t.Store.Migrate();
        t.Store.Migrate();
    }

    [Fact]
    public void Batch_and_links_round_trip_with_selection()
    {
        using var t = new TempStore();
        var sel = new Selection(new[] { Item }, true, false, new[] { Guid.NewGuid() }, new[] { "abc" });
        var id = t.Store.CreateBatch(User, 100, 200, "Film", sel,
            new[] { TempStore.Video(Item, "Film (2020).mkv", 1000) });

        var b = t.Store.GetBatch(id)!;
        Assert.Equal(User, b.UserId);
        Assert.Equal(BatchStates.Active, b.State);
        Assert.Equal(sel.RootItemIds, b.Selection.RootItemIds);
        Assert.Equal(sel.ExcludedMediaSourceIds, b.Selection.ExcludedMediaSourceIds);
        Assert.True(b.Selection.AllVersions);

        var link = Assert.Single(t.Store.GetLinks(id));
        Assert.Equal("Film (2020).mkv", link.FileName);
        Assert.Equal(id, link.BatchId);
    }

    [Fact]
    public void Addresses_are_admitted_once_per_batch_up_to_the_limit()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item),
            new[] { TempStore.Video(Item, "a.mkv", 10) });

        Assert.Equal(new IpAdmission(true, 1, false), t.Store.AdmitIp(id, "1.1.1.1", 2, 100));
        Assert.Equal(new IpAdmission(false, 1, false), t.Store.AdmitIp(id, "1.1.1.1", 2, 101));
        Assert.Equal(new IpAdmission(true, 2, false), t.Store.AdmitIp(id, "2.2.2.2", 2, 102));
        Assert.Equal(new IpAdmission(false, 3, true), t.Store.AdmitIp(id, "3.3.3.3", 2, 103));
        Assert.Equal(new IpAdmission(false, 2, false), t.Store.AdmitIp(id, "2.2.2.2", 2, 104));
        Assert.Equal(new IpAdmission(true, 3, false), t.Store.AdmitIp(id, "3.3.3.3", 0, 105));
    }

    [Fact]
    public void Completion_is_claimed_only_once()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item),
            new[] { TempStore.Video(Item, "a.mkv", 10) });

        Assert.True(t.Store.MarkCompletedNotified(id));
        Assert.False(t.Store.MarkCompletedNotified(id));
        Assert.True(t.Store.GetBatch(id)!.CompletedNotified);
    }

    [Fact]
    public void Relink_restarts_the_coverage_and_the_session_ranges_of_an_incomplete_link()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item),
            new[] { TempStore.Video(Item, "a.mkv", 1000) });
        var link = t.Store.GetLinks(id)[0];
        var session = t.Store.InsertSession(new SessionRecord(0, link.Id, "1.1.1.1", "jd", 100, 100, 900, "0-899", SessionStatuses.InProgress, true));
        t.Store.AddCoverage(link.Id, 0, 899, 1000);

        var moved = Guid.NewGuid();
        t.Store.Relink(link.Id, moved, moved.ToString("N"), null, 2000);

        var after = t.Store.GetLink(link.Id)!;
        Assert.Equal(moved, after.ItemId);
        Assert.Equal(2000, after.Size);
        Assert.Equal("", after.Covered);
        Assert.Equal("", t.Store.GetSession(session)!.Ranges);
    }

    [Fact]
    public void Relink_keeps_the_coverage_of_a_complete_link()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item),
            new[] { TempStore.Video(Item, "a.mkv", 1000) });
        var link = t.Store.GetLinks(id)[0];
        var session = t.Store.InsertSession(new SessionRecord(0, link.Id, "1.1.1.1", "jd", 100, 100, 1000, "0-999", SessionStatuses.Complete, true));
        t.Store.AddCoverage(link.Id, 0, 999, 1000);

        t.Store.Relink(link.Id, Guid.NewGuid(), "x", null, 2000);

        Assert.True(t.Store.GetLink(link.Id)!.Complete);
        Assert.Equal("0-999", t.Store.GetLink(link.Id)!.Covered);
        Assert.Equal("0-999", t.Store.GetSession(session)!.Ranges);
    }

    [Fact]
    public void Usage_sums_from_a_day()
    {
        using var t = new TempStore();
        t.Store.AddUsage(User, 10, 100);
        t.Store.AddUsage(User, 10, 50);
        t.Store.AddUsage(User, 12, 7);
        Assert.Equal(157, t.Store.GetUsageSince(User, 10));
        Assert.Equal(7, t.Store.GetUsageSince(User, 11));
        Assert.Equal(0, t.Store.GetUsageSince(Guid.NewGuid(), 0));
    }

    [Fact]
    public void Active_batches_exclude_expired_revoked_and_blocked()
    {
        using var t = new TempStore();
        var sel = TempStore.AnySelection(Item);
        var links = new[] { TempStore.Video(Item, "a.mkv", 10) };
        t.Store.CreateBatch(User, 0, 1000, "live", sel, links);
        t.Store.CreateBatch(User, 0, 50, "old", sel, links);
        var revoked = t.Store.CreateBatch(User, 0, 1000, "revoked", sel, links);
        t.Store.SetBatchState(revoked, BatchStates.Revoked, null);

        Assert.Equal(1, t.Store.CountActiveBatches(User, 100));
    }

    [Fact]
    public void Latest_session_for_link_prefers_a_complete_one()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item),
            new[] { TempStore.Video(Item, "a.mkv", 10) });
        var link = t.Store.GetLinks(id)[0];
        t.Store.InsertSession(new SessionRecord(0, link.Id, "1.1.1.1", "jd", 100, 100, 10, "0-9", SessionStatuses.Complete, true));
        t.Store.InsertSession(new SessionRecord(0, link.Id, "2.2.2.2", "jd", 200, 200, 1, "0-0", SessionStatuses.InProgress, true));

        Assert.Equal(SessionStatuses.Complete, t.Store.GetLatestSessionForLink(link.Id)!.Status);
    }

    [Fact]
    public void All_links_complete_needs_every_link_covered()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item),
            new[] { TempStore.Video(Item, "a.mkv", 10), TempStore.Video(Guid.NewGuid(), "b.mkv", 10) });
        var links = t.Store.GetLinks(id);

        Assert.True(t.Store.AddCoverage(links[0].Id, 0, 9, 10));
        Assert.False(t.Store.AllLinksComplete(id));
        Assert.False(t.Store.AddCoverage(links[1].Id, 0, 4, 10));
        Assert.True(t.Store.AddCoverage(links[1].Id, 5, 9, 10));
        Assert.False(t.Store.AddCoverage(links[1].Id, 0, 9, 10));
        Assert.True(t.Store.AllLinksComplete(id));
        Assert.Equal("0-9", t.Store.GetLink(links[1].Id)!.Covered);
    }

    [Fact]
    public void Migrating_a_v1_database_rebuilds_coverage_from_every_session()
    {
        using var t = new TempStore(schema: 1);
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={t.DbPath}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO batches (id, user_id, created_at, expires_at, label, selection, state)
                VALUES (1, '00000000-0000-0000-0000-000000000001', 0, 99, 'x', '{"RootItemIds":[],"AllVersions":false,"IncludeSubtitles":true,"ExcludedItemIds":[],"ExcludedMediaSourceIds":[]}', 'active');
                INSERT INTO links (id, batch_id, item_id, media_source_id, file_name, size, kind) VALUES
                  (1, 1, '00000000-0000-0000-0000-00000000000a', 'a', 'a.mkv', 10, 'video'),
                  (2, 1, '00000000-0000-0000-0000-00000000000b', 'b', 'b.mkv', 10, 'video'),
                  (3, 1, '00000000-0000-0000-0000-00000000000c', 'c', 'c.mkv', 10, 'video');
                INSERT INTO sessions (link_id, ip, user_agent, first_at, last_at, bytes_sent, ranges, status, new_ip)
                VALUES (1, '1.1.1.1', 'jd', 1, 1, 10, '0-9', 'complete', 1),
                  (2, '1.1.1.1', 'jd', 1, 1, 4, '0-3', 'interrupted', 0),
                  (2, '2.2.2.2', 'jd', 2, 2, 6, '4-9', 'interrupted', 1),
                  (3, '1.1.1.1', 'jd', 1, 1, 4, '0-3', 'interrupted', 0);
                """;
            cmd.ExecuteNonQuery();
        }

        t.Store.Migrate();
        t.Store.Migrate();

        var a = t.Store.GetLink(1)!;
        var b = t.Store.GetLink(2)!;
        Assert.True(a.Complete);
        Assert.Equal("0-9", a.Covered);
        Assert.True(b.Complete);
        Assert.Equal("0-9", b.Covered);
        var c3 = t.Store.GetLink(3)!;
        Assert.False(c3.Complete);
        Assert.Equal("0-3", c3.Covered);
        Assert.Equal(string.Empty, a.Title);
    }

    [Fact]
    public void Unblock_only_flips_a_blocked_batch()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 0, 1000, "x", TempStore.AnySelection(Item), new[] { TempStore.Video(Item, "a.mkv", 10) });
        Assert.False(t.Store.Unblock(id));
        t.Store.SetBatchState(id, BatchStates.Blocked, "why");
        Assert.True(t.Store.Unblock(id));
        Assert.False(t.Store.Unblock(id));
        Assert.Equal(BatchStates.Active, t.Store.GetBatch(id)!.State);
        Assert.Null(t.Store.GetBatch(id)!.BlockedReason);
    }

    [Fact]
    public void Block_does_not_overwrite_a_revoked_batch()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 0, 1000, "x", TempStore.AnySelection(Item), new[] { TempStore.Video(Item, "a.mkv", 10) });
        Assert.True(t.Store.BlockIfActive(id, "4 adresses distinctes (limite 3)"));
        Assert.False(t.Store.BlockIfActive(id, "again"));
        t.Store.SetBatchState(id, BatchStates.Revoked, "révoqué");
        Assert.False(t.Store.BlockIfActive(id, "late"));
        Assert.Equal(BatchStates.Revoked, t.Store.GetBatch(id)!.State);
    }

    [Fact]
    public void Unblock_can_raise_the_limit_in_the_same_step()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 0, 1000, "x", TempStore.AnySelection(Item), new[] { TempStore.Video(Item, "a.mkv", 10) });
        t.Store.SetIpLimitOverride(id, 2);
        t.Store.BlockIfActive(id, "r");
        Assert.True(t.Store.Unblock(id, 4));
        Assert.Equal((BatchStates.Active, (int?)4), (t.Store.GetBatch(id)!.State, t.Store.GetBatch(id)!.IpLimitOverride));
        t.Store.BlockIfActive(id, "r");
        Assert.True(t.Store.Unblock(id));
        Assert.Equal(4, t.Store.GetBatch(id)!.IpLimitOverride);
    }

    [Fact]
    public void V3_keeps_old_batches_and_stores_the_scope_of_new_ones()
    {
        using var t = new TempStore(schema: 2);
        var user = Guid.NewGuid();
        var old = t.Store.CreateBatch(user, 100, 200, "Andor — Saison 2 · 3 fichiers · 8,0 Go", TempStore.AnySelection(Guid.NewGuid()),
            new[] { TempStore.Video(Guid.NewGuid(), "a.mkv", 10) });
        t.Store.Migrate();

        Assert.Null(t.Store.GetBatch(old)!.Scope);
        Assert.Equal("Andor — Saison 2 · 3 fichiers · 8,0 Go", t.Store.GetBatch(old)!.Label);

        var scope = new BatchScope(new[] { new ScopeTitle("Andor", new[] { new ScopeSeason(2, new[] { 1, 2 }) }) });
        var id = t.Store.CreateBatch(user, 100, 200, "Andor · Season 2 · E01–E02", TempStore.AnySelection(Guid.NewGuid()),
            new[] { TempStore.Video(Guid.NewGuid(), "b.mkv", 10) }, scope);
        var read = t.Store.GetBatch(id)!.Scope!;
        Assert.Equal("Andor", read.Titles[0].Name);
        Assert.Equal(new[] { 1, 2 }, read.Titles[0].Seasons[0].Episodes);
        Assert.Equal(scope.Title("fr"), t.Store.GetBatchRow(id, 150)!.Scope!.Title("fr"));
    }

    [Fact]
    public void Search_also_matches_a_title_inside_the_scope()
    {
        using var t = new TempStore();
        var scope = new BatchScope(new[] { new ScopeTitle("Severance", Array.Empty<ScopeSeason>()) });
        t.Store.CreateBatch(Guid.NewGuid(), 100, 10_000, "label without the name", TempStore.AnySelection(Guid.NewGuid()),
            new[] { TempStore.Video(Guid.NewGuid(), "s.mkv", 10) }, scope);
        Assert.Single(t.Store.SearchBatches(new BatchQuery("sever", null, null, null, null), 150));
    }

    [Fact]
    public void Progress_writes_the_link_the_session_and_the_usage_together()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item), new[] { TempStore.Video(Item, "a.mkv", 1000) });
        var link = t.Store.GetLinks(id)[0];
        var sid = t.Store.InsertSession(new SessionRecord(0, link.Id, "1.1.1.1", "jd", 100, 100, 0, "", SessionStatuses.InProgress, true));
        var s = t.Store.GetSession(sid)! with { LastAt = 150, BytesSent = 1000, Ranges = "0-999" };

        Assert.True(t.Store.RecordProgress(s, link.Size, User, 1, 1000).LinkDone);
        Assert.False(t.Store.RecordProgress(s, link.Size, User, 1, 0).LinkDone); // complete only once

        Assert.True(t.Store.GetLink(link.Id)!.Complete);
        var stored = t.Store.GetSession(sid)!;
        Assert.Equal(SessionStatuses.Complete, stored.Status);
        Assert.Equal(1000, stored.BytesSent);
        Assert.Equal(1000, t.Store.GetUsageSince(User, 0));
    }

    [Fact]
    public void Progress_marks_the_session_complete_when_its_bytes_finish_the_link()
    {
        using var t = new TempStore();
        var id = t.Store.CreateBatch(User, 100, 200, "x", TempStore.AnySelection(Item), new[] { TempStore.Video(Item, "a.mkv", 1000) });
        var link = t.Store.GetLinks(id)[0];
        t.Store.AddCoverage(link.Id, 0, 499, 1000); // first half from another address
        var sid = t.Store.InsertSession(new SessionRecord(0, link.Id, "2.2.2.2", "jd", 100, 100, 0, "", SessionStatuses.InProgress, true));
        var s = t.Store.GetSession(sid)! with { LastAt = 150, BytesSent = 500, Ranges = "500-999" };

        Assert.True(t.Store.RecordProgress(s, link.Size, User, 1, 500).LinkDone);
        Assert.Equal(SessionStatuses.Complete, t.Store.GetSession(sid)!.Status);
    }

    [Fact]
    public void V4_indexes_sessions_by_last_request()
    {
        using var t = new TempStore(schema: 3);
        t.Store.Migrate();
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={t.DbPath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_sessions_last'";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
    }
}
