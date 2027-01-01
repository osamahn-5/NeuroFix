namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// سيناريو مختبر لوصفة واحدة: يحقن عطلاً حقيقياً ثابتاً (أسماء ومسارات مكتوبة في الكود، لا مدخلات)،
/// ثم يتحقق من الإصلاح والتراجع وعدم وجود آثار جانبية، وينظّف دائماً.
/// المُنشئ لا يلمس الجهاز أبداً؛ كل التعديلات في <see cref="InjectAsync"/>.
/// أي استثناء من <see cref="InjectAsync"/> = تعذّر الحقن على هذه الصورة = فشل (<c>lab.inject_unsupported</c>) لا تخطٍّ.
/// </summary>
public interface ILabScenario
{
    string RecipeId { get; }

    Task InjectAsync(CancellationToken ct);

    Task<bool> VerifyFixedAsync(CancellationToken ct);

    Task<bool> VerifyRolledBackAsync(CancellationToken ct);

    Task<bool> SideEffectsCleanAsync(CancellationToken ct);

    Task CleanupAsync(CancellationToken ct);
}

/// <summary>سيناريو واحد بالضبط لكل وصفة في <c>lab/recipes</c> (خمس للأداء وست للإصلاحات الشائعة).</summary>
public static class LabScenarioCatalog
{
    /// <summary>ينشئ الكائنات فقط (بلا أي أثر على الجهاز).</summary>
    public static IReadOnlyList<ILabScenario> CreateAll() =>
    [
        new UserTempScenario(),
        new SystemTempScenario(),
        new StartupUserScenario(),
        new StartupMachineScenario(),
        new PowerSaverScenario(),
        new PrintServiceScenario(),
        new PrintQueueScenario(),
        new AudioServiceScenario(),
        new UpdateServicesScenario(),
        new TimeServiceScenario(),
        new ClockOffScenario(),
        new InstallerServiceScenario(),
        new UpdateComponentsScenario(),
    ];
}
