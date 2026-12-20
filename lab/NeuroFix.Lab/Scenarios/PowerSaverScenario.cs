using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// <c>recipe.perf.power_plan_balanced</c>: تفعيل خطة «توفير الطاقة» بمعرّفها الثابت عبر PowerSetActiveScheme
/// (من خلال <see cref="PowerSchemeApi"/>؛ لا powercfg ولا سطر أوامر). التنظيف يعيد الخطة الأصلية.
/// </summary>
public sealed class PowerSaverScenario : ILabScenario
{
    private readonly IPowerSchemeApi _api;
    private Guid? _original;

    public PowerSaverScenario()
        : this(new PowerSchemeApi())
    {
    }

    internal PowerSaverScenario(IPowerSchemeApi api)
    {
        _api = api;
    }

    public string RecipeId => "recipe.perf.power_plan_balanced";

    public Task InjectAsync(CancellationToken ct)
    {
        if (!_api.TryGetActiveScheme(out var original))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        _original = original;
        if (!_api.TrySetActiveScheme(PowerSchemes.PowerSaver) || !IsActive(PowerSchemes.PowerSaver))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyFixedAsync(CancellationToken ct) => Task.FromResult(IsActive(PowerSchemes.Balanced));

    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) => Task.FromResult(IsActive(PowerSchemes.PowerSaver));

    /// <summary>الوصفة تغيّر الخطة النشطة فقط؛ يكفي أن تبقى قراءة الخطة النشطة ممكنة.</summary>
    public Task<bool> SideEffectsCleanAsync(CancellationToken ct) => Task.FromResult(_api.TryGetActiveScheme(out _));

    public Task CleanupAsync(CancellationToken ct)
    {
        if (_original is Guid original && !_api.TrySetActiveScheme(original))
        {
            throw new InvalidOperationException("lab.cleanup_failed");
        }

        return Task.CompletedTask;
    }

    private bool IsActive(Guid scheme) => _api.TryGetActiveScheme(out var active) && active == scheme;
}
