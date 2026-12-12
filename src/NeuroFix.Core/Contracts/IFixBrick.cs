namespace NeuroFix.Core.Contracts;

/// <summary>وصف معامل واحد للبنة إصلاح. كل قيمة تُفحص قبل التنفيذ.</summary>
public sealed record FixParameterSpec(
    string Name,
    ParamType Type,
    bool Required = true,
    IReadOnlyList<string>? AllowedValues = null,
    string? Pattern = null,
    int MaxLength = 256);

/// <summary>نتيجة تحقق: صالح، أو غير صالح مع مفتاح خطأ ثابت.</summary>
public sealed record ValidationResult(bool IsValid, string? ErrorKey)
{
    public static ValidationResult Ok { get; } = new(true, null);

    public static ValidationResult Fail(string key) => new(false, key);
}

/// <summary>لقطة لحالة الجهاز قبل الإصلاح، تُستخدم للتراجع.</summary>
public sealed record Snapshot(
    string BrickId,
    DateTimeOffset TakenAt,
    IReadOnlyDictionary<string, string> State);

/// <summary>نتيجة تنفيذ أو تراجع.</summary>
public sealed record FixOutcome(
    bool Succeeded,
    string MessageKey,
    IReadOnlyDictionary<string, string>? Details = null);

/// <summary>
/// لبنة إصلاح من المكتبة المغلقة. هذه هي الطريقة الوحيدة لتعديل الجهاز:
/// لا أوامر نصية حرة، والمعاملات تُفحص عبر FixParameterValidator قبل أي تنفيذ.
/// </summary>
public interface IFixBrick
{
    string Id { get; }

    FixLevel Level { get; }

    bool RequiresAdmin { get; }

    IReadOnlyList<FixParameterSpec> Parameters { get; }

    Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct);

    Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct);

    Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct);
}
