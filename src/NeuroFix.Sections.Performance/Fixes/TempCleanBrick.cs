using System.Collections.ObjectModel;
using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>
/// لبنة تنظيف الملفات المؤقتة. المعامل الوحيد <c>scope</c> يختار جذراً من قائمة ثابتة يحددها الكود
/// (لا مسارات من المدخلات أبداً). الحذف عبر <see cref="SafeDeleter"/> ولا يمكن التراجع عنه.
/// تُستخدم لـ <c>perf.clean_temp</c> (مجلد المستخدم) و<c>perf.clean_system_temp</c> (مجلدات النظام، بصلاحيات مدير).
/// </summary>
public sealed class TempCleanBrick : IFixBrick
{
    public const string ScopeParam = "scope";

    private readonly IReadOnlyDictionary<string, string> _rootsByScope;
    private readonly SafeDeleter _deleter;
    private readonly TimeProvider _time;

    public TempCleanBrick(
        string id,
        bool requiresAdmin,
        IReadOnlyDictionary<string, string> rootsByScope,
        SafeDeleter deleter,
        TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(rootsByScope);
        ArgumentNullException.ThrowIfNull(deleter);
        ArgumentNullException.ThrowIfNull(time);
        if (rootsByScope.Count == 0)
        {
            throw new ArgumentException("At least one scope is required.", nameof(rootsByScope));
        }

        Id = id;
        RequiresAdmin = requiresAdmin;
        _rootsByScope = new ReadOnlyDictionary<string, string>(
            rootsByScope.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
        _deleter = deleter;
        _time = time;

        var scopes = _rootsByScope.Keys.Order(StringComparer.Ordinal).ToArray();
        Parameters = [new FixParameterSpec(ScopeParam, ParamType.Enum, Required: true, AllowedValues: scopes)];
    }

    public string Id { get; }

    public FixLevel Level => FixLevel.Safe;

    public bool RequiresAdmin { get; }

    public IReadOnlyList<FixParameterSpec> Parameters { get; }

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);

        // لا حالة يمكن حفظها: الحذف غير قابل للتراجع. نسجّل النطاق فقط للتوثيق.
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        if (FixParameterValidator.Validate(Parameters, args).IsValid)
        {
            state[ScopeParam] = args[ScopeParam];
        }

        return Task.FromResult(new Snapshot(Id, _time.GetUtcNow(), state));
    }

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);

        // دفاع إضافي: نعيد التحقق هنا حتى لو تحقق المنفّذ مسبقاً.
        var validation = FixParameterValidator.Validate(Parameters, args);
        if (!validation.IsValid)
        {
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamNotAllowed));
        }

        var root = _rootsByScope[args[ScopeParam]];
        return Task.Run(
            () =>
            {
                var result = _deleter.DeleteOldFiles(root, ct);
                var details = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["deletedFiles"] = result.DeletedFiles.ToString(CultureInfo.InvariantCulture),
                    ["freedBytes"] = result.FreedBytes.ToString(CultureInfo.InvariantCulture),
                    ["skipped"] = result.Skipped.ToString(CultureInfo.InvariantCulture),
                };
                return new FixOutcome(true, PerformanceFixKeys.Cleaned, details);
            },
            ct);
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct) =>
        Task.FromResult(new FixOutcome(false, ExecutionKeys.NotReversible));
}
