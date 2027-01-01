using System.Globalization;
using System.Text;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Core.Tests.Knowledge;

public sealed class KnowledgeStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nf-store-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Empty_directory_uses_baseline()
    {
        using var signer = new TestSigner();
        var store = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);

        Assert.Same(BaselinePack.Load(), store.Current);
    }

    [Fact]
    public void Install_persists_and_survives_restart()
    {
        using var signer = new TestSigner();
        var store = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        var pack = PackJson.Make(version: 5, suspendedBrick: "perf.clean_temp");

        var result = store.TryInstall(pack, signer.Sign(pack));

        Assert.True(result.Ok);
        Assert.Equal(5, store.Current.Version);
        Assert.Equal(["perf.clean_temp"], ((ISuspensionSource)store).Current.BrickIds);

        var reopened = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        Assert.Equal(5, reopened.Current.Version);
    }

    [Fact]
    public void Rejected_pack_keeps_current()
    {
        using var signer = new TestSigner();
        using var attacker = new TestSigner();
        var store = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        var v5 = PackJson.Make(version: 5);
        Assert.True(store.TryInstall(v5, signer.Sign(v5)).Ok);

        var v4 = PackJson.Make(version: 4);
        Assert.Equal(PackRejectReason.OlderVersion, store.TryInstall(v4, signer.Sign(v4)).Reason);

        var evil = PackJson.Make(version: 99);
        Assert.Equal(PackRejectReason.UnknownKey, store.TryInstall(evil, attacker.Sign(evil)).Reason);

        Assert.Equal(PackRejectReason.Malformed, store.TryInstall(null!, null!).Reason);
        Assert.Equal(5, store.Current.Version);
        Assert.Equal(5, new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion).Current.Version);
    }

    [Fact]
    public void Store_falls_back_to_previous_then_baseline()
    {
        using var signer = new TestSigner();
        var store = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        var v5 = PackJson.Make(version: 5, suspendedBrick: "perf.clean_temp");
        var v6 = PackJson.Make(version: 6);
        Assert.True(store.TryInstall(v5, signer.Sign(v5)).Ok);
        Assert.True(store.TryInstall(v6, signer.Sign(v6)).Ok);
        Assert.Equal(6, store.Current.Version);

        // العبث بالحالية على القرص (بايت واحد) ← النسخة الاحتياطية الموثّقة من الإصدار نفسه.
        var currentPath = Path.Combine(_dir, "current.pack.json");
        var bytes = File.ReadAllBytes(currentPath);
        bytes[10] ^= 0x01;
        File.WriteAllBytes(currentPath, bytes);
        Assert.Equal(6, new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion).Current.Version);

        // إفساد الاحتياطية أيضاً ← السابقة (5) أقدم من أعلى ما ثُبّت (6) فلا تُستخدم محتواها،
        // بل المضمّنة مع إيقافات السابقة الموقّعة (فشل آمن).
        File.WriteAllText(Path.Combine(_dir, "lastgood.pack.sig"), "{broken", Encoding.UTF8);
        var degraded = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        Assert.Equal(BaselinePack.Load().Version, degraded.Current.Version);
        Assert.Equal(BaselinePack.Load().Rules, degraded.Current.Rules);
        Assert.Equal(["perf.clean_temp"], degraded.Current.Suspended.BrickIds);

        // إفساد السابقة أيضاً ← المضمّنة كما هي دون استثناء.
        File.WriteAllText(Path.Combine(_dir, "previous.pack.sig"), "{broken", Encoding.UTF8);
        var fallback = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        Assert.Same(BaselinePack.Load(), fallback.Current);

        // مفتاح أُزيل من قائمة الثقة ← الحزم الموقّعة به على القرص لا تُقبل بعد الآن.
        using var other = new TestSigner();
        File.WriteAllBytes(currentPath, v6);
        File.WriteAllText(Path.Combine(_dir, "current.pack.sig"), signer.Sign(v6), Encoding.UTF8);
        Assert.Same(BaselinePack.Load(), new KnowledgeStore(_dir, [other.Trusted], PackJson.AppVersion).Current);
    }

    [Fact]
    public void Older_signed_pack_swapped_on_disk_is_refused()
    {
        using var signer = new TestSigner();
        var store = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        var v5 = PackJson.Make(version: 5);
        var v6 = PackJson.Make(version: 6, suspendedBrick: "perf.clean_temp");
        Assert.True(store.TryInstall(v5, signer.Sign(v5)).Ok);
        Assert.True(store.TryInstall(v6, signer.Sign(v6)).Ok);

        // المهاجم يضع حزمة أقدم موقّعة (بلا الإيقاف) مكان الحالية والاحتياطية.
        foreach (var name in new[] { "current", "lastgood" })
        {
            File.WriteAllBytes(Path.Combine(_dir, name + ".pack.json"), v5);
            File.WriteAllText(Path.Combine(_dir, name + ".pack.sig"), signer.Sign(v5), Encoding.UTF8);
        }

        var reopened = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        Assert.NotEqual(5, reopened.Current.Version);
        Assert.Equal(BaselinePack.Load().Version, reopened.Current.Version);

        // ولا يُقبل تثبيت v5 عبر TryInstall، بينما يُقبل إعادة تثبيت v6 الموقّعة نفسها.
        Assert.Equal(PackRejectReason.OlderVersion, reopened.TryInstall(v5, signer.Sign(v5)).Reason);
        Assert.True(reopened.TryInstall(v6, signer.Sign(v6)).Ok);
        Assert.Equal(6, reopened.Current.Version);
        Assert.Equal(PackRejectReason.OlderVersion, reopened.TryInstall(v6, signer.Sign(v6)).Reason);
    }

    [Fact]
    public void Deleted_current_reloads_last_verified_backup()
    {
        using var signer = new TestSigner();
        var store = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        var v7 = PackJson.Make(version: 7, suspendedBrick: "perf.clean_temp");
        Assert.True(store.TryInstall(v7, signer.Sign(v7)).Ok);
        Assert.True(File.Exists(Path.Combine(_dir, "state.json")));

        File.Delete(Path.Combine(_dir, "current.pack.json"));
        File.Delete(Path.Combine(_dir, "current.pack.sig"));

        var reopened = new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion);
        Assert.Equal(7, reopened.Current.Version);
        Assert.Equal(["perf.clean_temp"], ((ISuspensionSource)reopened).Current.BrickIds);
    }

    [Fact]
    public void Disk_pack_not_newer_than_baseline_is_ignored()
    {
        using var signer = new TestSigner();
        var baselineVersion = BaselinePack.Load().Version;
        var old = PackJson.Make(version: baselineVersion);
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "current.pack.json"), old);
        File.WriteAllText(Path.Combine(_dir, "current.pack.sig"), signer.Sign(old), Encoding.UTF8);

        Assert.Same(BaselinePack.Load(), new KnowledgeStore(_dir, [signer.Trusted], PackJson.AppVersion).Current);
    }

    [Fact]
    public void Baseline_contains_performance_rules()
    {
        var baseline = BaselinePack.Load();

        Assert.Equal(1, baseline.Format);
        Assert.True(baseline.Version >= 1);
        Assert.Equal(
            ["recipe.perf.clean_system_temp", "recipe.perf.clean_user_temp", "recipe.perf.disable_startup_machine",
             "recipe.perf.disable_startup_user", "recipe.perf.power_plan_balanced"],
            baseline.Recipes.Select(r => r.Id));
        Assert.Empty(baseline.Suspended.BrickIds);
        Assert.Empty(baseline.Suspended.RecipeIds);
        Assert.Equal(14, baseline.Rules.Count);
        Assert.Equal(
            ["perf.disk_full", "perf.startup_heavy", "perf.power_saver", "perf.memory_pressure", "perf.temp_large",
             "repair.print_service_down", "repair.print_queue_stuck", "repair.audio_service_down",
             "repair.update_services_down", "repair.time_service_down", "repair.clock_off",
             "repair.installer_service_down", "repair.bluetooth_service_down", "repair.update_failing"],
            baseline.Rules.Select(r => r.Id));
    }

    [Fact]
    public void Baseline_rules_match_original_performance_file()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var original = RuleLoader.Load(File.ReadAllText(
            Path.Combine(dir.FullName, "src", "NeuroFix.Sections.Performance", "Rules", "performance.rules.json")));
        // قواعد الأداء أول الحزمة وبالترتيب نفسه؛ تليها قواعد الإصلاحات الشائعة.
        var baseline = BaselinePack.Load().Rules.Where(r => r.Id.StartsWith("perf.", StringComparison.Ordinal)).ToList();

        Assert.Equal(original.Count, baseline.Count);
        for (var i = 0; i < original.Count; i++)
        {
            Assert.Equal(original[i].Id, baseline[i].Id);
            Assert.Equal(original[i].Section, baseline[i].Section);
            Assert.Equal(original[i].TitleKey, baseline[i].TitleKey);
            Assert.Equal(original[i].Impact, baseline[i].Impact);
            Assert.Equal(original[i].MinScore, baseline[i].MinScore);
            Assert.Equal(original[i].Conditions, baseline[i].Conditions);
            Assert.Equal(original[i].SuggestedBrickIds, baseline[i].SuggestedBrickIds);
        }
    }
}
