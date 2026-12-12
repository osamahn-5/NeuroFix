using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Data;

namespace NeuroFix.Data.Tests;

public sealed class SqliteAuditLogTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "neurofix-data-tests-" + Guid.NewGuid().ToString("N"));

    private string DbPath => Path.Combine(_root, "audit.db");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static AuditEntry MakeEntry(string planId, string argsJson = "{}", string? snapshot = null) =>
        new(0, new DateTimeOffset(2026, 12, 12, 10, 30, 0, TimeSpan.Zero), planId, "brick.test",
            argsJson, AuditOutcome.Applied, "reason.test", snapshot);

    [Fact]
    public async Task Append_then_recent_returns_newest_first()
    {
        var log = new SqliteAuditLog(DbPath);
        await log.InitializeAsync(CancellationToken.None);

        var id1 = await log.AppendAsync(MakeEntry("p1"), CancellationToken.None);
        var id2 = await log.AppendAsync(MakeEntry("p2", snapshot: "{\"a\":1}"), CancellationToken.None);

        Assert.True(id2 > id1);
        var recent = await log.RecentAsync(10, CancellationToken.None);
        Assert.Equal(2, recent.Count);
        Assert.Equal("p2", recent[0].PlanId);
        Assert.Equal(id2, recent[0].Id);
        Assert.Equal("{\"a\":1}", recent[0].SnapshotJson);
        Assert.Equal("p1", recent[1].PlanId);
        Assert.Null(recent[1].SnapshotJson);
        Assert.Equal(AuditOutcome.Applied, recent[0].Outcome);
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 10, 30, 0, TimeSpan.Zero), recent[0].At);
    }

    [Fact]
    public async Task Creates_missing_directory()
    {
        var nested = Path.Combine(_root, "a", "b", "audit.db");
        var log = new SqliteAuditLog(nested);

        await log.InitializeAsync(CancellationToken.None);

        Assert.True(File.Exists(nested));
    }

    [Fact]
    public async Task Survives_reopen()
    {
        var first = new SqliteAuditLog(DbPath);
        await first.AppendAsync(MakeEntry("persisted"), CancellationToken.None);

        var second = new SqliteAuditLog(DbPath);
        var recent = await second.RecentAsync(10, CancellationToken.None);

        Assert.Single(recent);
        Assert.Equal("persisted", recent[0].PlanId);
    }

    [Fact]
    public async Task Works_without_explicit_initialize()
    {
        var log = new SqliteAuditLog(DbPath);

        var id = await log.AppendAsync(MakeEntry("auto"), CancellationToken.None);
        var recent = await log.RecentAsync(5, CancellationToken.None);

        Assert.True(id > 0);
        Assert.Single(recent);
    }

    [Fact]
    public async Task Args_with_quotes_are_stored_verbatim()
    {
        const string evil = "\"x'); DROP TABLE audit_log;--\"";
        var log = new SqliteAuditLog(DbPath);

        await log.AppendAsync(MakeEntry("q1", argsJson: evil), CancellationToken.None);
        await log.AppendAsync(MakeEntry("q2"), CancellationToken.None);
        var recent = await log.RecentAsync(10, CancellationToken.None);

        Assert.Equal(2, recent.Count);
        Assert.Equal(evil, recent[1].ArgsJson);
    }

    [Fact]
    public async Task Limit_is_clamped()
    {
        var log = new SqliteAuditLog(DbPath);
        for (var i = 0; i < 3; i++)
        {
            await log.AppendAsync(
                MakeEntry("p" + i.ToString(CultureInfo.InvariantCulture)), CancellationToken.None);
        }

        var zero = await log.RecentAsync(0, CancellationToken.None);
        var negative = await log.RecentAsync(-5, CancellationToken.None);
        var huge = await log.RecentAsync(int.MaxValue, CancellationToken.None);

        Assert.Single(zero);
        Assert.Single(negative);
        Assert.Equal(3, huge.Count);
        Assert.Equal("p2", zero[0].PlanId);
    }
}
