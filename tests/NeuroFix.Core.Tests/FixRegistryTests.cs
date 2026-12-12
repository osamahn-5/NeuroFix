using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Tests;

public class FixRegistryTests
{
    [Fact]
    public void Registry_rejects_duplicate_ids()
    {
        FakeBrick[] bricks = [new("dns.flush"), new("dns.flush")];
        Assert.Throws<ArgumentException>(() => new FixRegistry(bricks));
    }

    [Fact]
    public void Registry_rejects_empty_id()
    {
        FakeBrick[] bricks = [new(" ")];
        Assert.Throws<ArgumentException>(() => new FixRegistry(bricks));
    }

    [Fact]
    public void Registry_rejects_null_brick()
    {
        IFixBrick[] bricks = [new FakeBrick("dns.flush"), null!];
        Assert.Throws<ArgumentException>(() => new FixRegistry(bricks));
    }

    [Fact]
    public void Registry_rejects_null_collection()
    {
        Assert.Throws<ArgumentNullException>(() => new FixRegistry(null!));
    }

    [Fact]
    public void TryGet_returns_registered_brick()
    {
        var brick = new FakeBrick("dns.flush");
        var registry = new FixRegistry([brick]);

        Assert.True(registry.TryGet("dns.flush", out var found));
        Assert.Same(brick, found);
    }

    [Fact]
    public void TryGet_unknown_id_returns_false()
    {
        var registry = new FixRegistry([new FakeBrick("dns.flush")]);

        Assert.False(registry.TryGet("format.disk", out var found));
        Assert.Null(found);
    }

    [Fact]
    public void Ids_are_case_sensitive()
    {
        var registry = new FixRegistry([new FakeBrick("dns.flush")]);

        Assert.False(registry.TryGet("DNS.FLUSH", out _));
    }

    [Fact]
    public void All_lists_bricks_in_registration_order()
    {
        var first = new FakeBrick("b.second-name");
        var second = new FakeBrick("a.first-name");
        var registry = new FixRegistry([first, second]);

        Assert.Collection(
            registry.All,
            item => Assert.Same(first, item),
            item => Assert.Same(second, item));
    }

    [Fact]
    public void Empty_registry_is_allowed()
    {
        var registry = new FixRegistry([]);

        Assert.Empty(registry.All);
        Assert.False(registry.TryGet("anything", out _));
    }
}
