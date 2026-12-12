using NeuroFix.Core.Diagnosis;
using static NeuroFix.Core.Tests.Diagnosis.DiagnosisTestHelpers;

namespace NeuroFix.Core.Tests.Diagnosis;

public class RealRulesFileTests
{
    private static string RulesPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "NeuroFix.Sections.Performance", "Rules", "performance.rules.json");
    }

    [Fact]
    public void Loads_real_performance_rules_file()
    {
        var rules = RuleLoader.Load(File.ReadAllText(RulesPath()));

        Assert.Equal(5, rules.Count);
        var ids = rules.Select(r => r.Id).ToList();
        Assert.Contains("perf.disk_full", ids);
        Assert.Contains("perf.startup_heavy", ids);
        Assert.Contains("perf.power_saver", ids);
        Assert.Contains("perf.memory_pressure", ids);
    }

    [Fact]
    public void Disk_full_rule_fires_for_system_disk_at_93_percent()
    {
        var rules = RuleLoader.Load(File.ReadAllText(RulesPath()));
        var ev = new[] { Ev("d1", "disk.volume", ("usedPercent", "93"), ("isSystem", "true")) };

        var causes = RuleEngine.Evaluate(ev, rules, Registry("perf.clean_temp", "perf.clean_system_temp"));

        var cause = Assert.Single(causes, c => c.Id == "perf.disk_full");
        Assert.Equal(1.0, cause.Confidence, 6);
        Assert.Equal(["perf.clean_temp", "perf.clean_system_temp"], cause.SuggestedBrickIds);
    }
}
