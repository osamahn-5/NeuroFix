using System.Diagnostics;
using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Repair.Scanners;
using NeuroFix.Sections.Repair.Services;

namespace NeuroFix.Sections.Repair.Fixes;

public static class RepairBrickIds
{
    public const string RestoreServiceGroup = "repair.restore_service_group";
    public const string ClearPrintQueue = "repair.clear_print_queue";
    public const string ResyncTime = "repair.resync_time";
    public const string ResetUpdateComponents = "repair.reset_update_components";
}

public static class RepairFixKeys
{
    public const string ServicesRestored = "fix.repair.services_restored";
    public const string ServicesReverted = "fix.repair.services_reverted";
    public const string NotApplicable = "fix.repair.not_applicable";
    public const string AccessDenied = "fix.repair.access_denied";
    public const string DependentServices = "fix.repair.dependent_services";
    public const string ServiceTimeout = "fix.repair.service_timeout";
    public const string PrintQueueCleared = "fix.repair.print_queue_cleared";
    public const string TimeResynced = "fix.repair.time_resynced";
    public const string TimeServiceDisabled = "fix.repair.time_service_disabled";
    public const string TimeResyncFailed = "fix.repair.time_resync_failed";
    public const string UpdateReset = "fix.repair.update_reset";
    public const string UpdateResetReverted = "fix.repair.update_reset_reverted";
    public const string FolderLocked = "fix.repair.folder_locked";
    public const string BackupMissing = "fix.repair.backup_missing";

    public static IReadOnlyList<string> All { get; } =
    [
        ServicesRestored, ServicesReverted, NotApplicable, AccessDenied, DependentServices,
        ServiceTimeout, PrintQueueCleared, TimeResynced, TimeServiceDisabled, TimeResyncFailed,
        UpdateReset, UpdateResetReverted, FolderLocked, BackupMissing,
    ];

    internal static string Of(ServiceOpResult result) => result switch
    {
        ServiceOpResult.NotFound => NotApplicable,
        ServiceOpResult.AccessDenied => AccessDenied,
        ServiceOpResult.DependentServicesRunning => DependentServices,
        ServiceOpResult.Timeout => ServiceTimeout,
        _ => PerformanceFixKeys.SystemError,
    };
}

/// <summary>
/// <c>repair.restore_service_group</c>: يعيد خدمات مجموعة مغلقة (الطباعة/الصوت/التحديث/الوقت) إلى نوع تشغيلها
/// الافتراضي إن كانت معطّلة، ويشغّل ما نوعه الافتراضي تلقائي. المعامل الوحيد معرّف المجموعة — لا أسماء خدمات.
/// اللقطة تحفظ نوع التشغيل والحالة لكل خدمة موجودة، والتراجع يعيدها.
/// </summary>
public sealed class RestoreServiceGroupBrick : IFixBrick
{
    public const string GroupParam = "group";
    internal static readonly TimeSpan OpTimeout = TimeSpan.FromSeconds(30);

    private readonly IServiceControl _services;
    private readonly TimeProvider _time;

    public RestoreServiceGroupBrick(IServiceControl services, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(time);
        _services = services;
        _time = time;
        Parameters = [new FixParameterSpec(GroupParam, ParamType.Enum, Required: true, AllowedValues: RepairServices.FixableGroupIds)];
    }

    public string Id => RepairBrickIds.RestoreServiceGroup;

    public FixLevel Level => FixLevel.Medium;

    public bool RequiresAdmin => true;

    public IReadOnlyList<FixParameterSpec> Parameters { get; }

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        if (FixParameterValidator.Validate(Parameters, args).IsValid && RepairServices.Find(args[GroupParam]) is { } group)
        {
            state[GroupParam] = group.Id;
            foreach (var service in group.Services)
            {
                if (_services.Query(service.Name) is { } s)
                {
                    state[service.Name] = s.StartType.ToString() + "|" + s.State.ToString();
                }
            }
        }

        return Task.FromResult(new Snapshot(Id, _time.GetUtcNow(), state));
    }

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var validation = FixParameterValidator.Validate(Parameters, args);
        if (!validation.IsValid || RepairServices.Find(args[GroupParam]) is not { DiagnoseOnly: false } group)
        {
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamNotAllowed));
        }

        var present = 0;
        var changed = 0;
        var touched = new List<ServiceSnapshot>();
        foreach (var service in group.Services)
        {
            ct.ThrowIfCancellationRequested();
            var snapshot = _services.Query(service.Name);
            if (snapshot is null)
            {
                continue;
            }

            present++;
            if (snapshot.StartType == ServiceStartType.Disabled)
            {
                touched.Add(snapshot);
                var set = _services.SetStartType(service.Name, service.DefaultStartType);
                if (set != ServiceOpResult.Ok)
                {
                    return Task.FromResult(FailAndRevert(touched, set));
                }

                changed++;
            }

            if (service.DefaultStartType == ServiceStartType.Automatic
                && snapshot.State is not (ServiceRunState.Running or ServiceRunState.StartPending))
            {
                if (!touched.Contains(snapshot))
                {
                    touched.Add(snapshot);
                }

                var start = _services.StartService(service.Name, OpTimeout);
                if (start != ServiceOpResult.Ok)
                {
                    return Task.FromResult(FailAndRevert(touched, start));
                }

                changed++;
            }
        }

        if (present == 0)
        {
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.NotApplicable));
        }

        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [GroupParam] = group.Id,
            ["changed"] = changed.ToString(CultureInfo.InvariantCulture),
        };
        return Task.FromResult(new FixOutcome(true, RepairFixKeys.ServicesRestored, details));
    }

    /// <summary>فشلت خطوة في منتصف المجموعة: نعيد ما غيّرناه في هذا الاستدعاء نفسه ثم نعيد الفشل (لا تغييرات جزئية صامتة).</summary>
    private FixOutcome FailAndRevert(List<ServiceSnapshot> touched, ServiceOpResult failure)
    {
        for (var i = touched.Count - 1; i >= 0; i--)
        {
            var original = touched[i];
            if (original.State is not (ServiceRunState.Running or ServiceRunState.StartPending))
            {
                _ = _services.StopService(original.Name, OpTimeout);
            }

            _ = _services.SetStartType(original.Name, original.StartType);
        }

        return new FixOutcome(false, RepairFixKeys.Of(failure));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.BrickId, Id, StringComparison.Ordinal)
            || snapshot.State is null
            || !snapshot.State.TryGetValue(GroupParam, out var groupId)
            || RepairServices.Find(groupId) is not { DiagnoseOnly: false } group)
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
        }

        // اللقطة بيانات غير موثوقة: تُقبل فقط خدمات المجموعة وقيم تعداد معروفة.
        foreach (var service in group.Services.Reverse())
        {
            ct.ThrowIfCancellationRequested();
            if (!snapshot.State.TryGetValue(service.Name, out var raw))
            {
                continue;
            }

            if (!TryParseState(raw, out var startType, out var runState))
            {
                return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
            }

            // لا نوقف إلا ما قد يكون الإصلاح شغّله (نوعه الافتراضي تلقائي)؛ الخدمات اليدوية يشغّلها ويندوز عند الحاجة ولا نمسّها.
            var wasRunning = runState is ServiceRunState.Running or ServiceRunState.StartPending;
            if (!wasRunning && service.DefaultStartType == ServiceStartType.Automatic)
            {
                var stop = _services.StopService(service.Name, OpTimeout);
                if (stop is not (ServiceOpResult.Ok or ServiceOpResult.NotFound))
                {
                    return Task.FromResult(new FixOutcome(false, RepairFixKeys.Of(stop)));
                }
            }

            var set = _services.SetStartType(service.Name, startType);
            if (set is not (ServiceOpResult.Ok or ServiceOpResult.NotFound))
            {
                return Task.FromResult(new FixOutcome(false, RepairFixKeys.Of(set)));
            }
        }

        return Task.FromResult(new FixOutcome(true, RepairFixKeys.ServicesReverted));
    }

    internal static bool TryParseState(string raw, out ServiceStartType startType, out ServiceRunState runState)
    {
        startType = default;
        runState = default;
        var parts = raw.Split('|');
        return parts.Length == 2
            && Enum.TryParse(parts[0], ignoreCase: false, out startType)
            && startType is ServiceStartType.Automatic or ServiceStartType.Manual or ServiceStartType.Disabled
            && Enum.TryParse(parts[1], ignoreCase: false, out runState)
            && Enum.IsDefined(runState);
    }
}

/// <summary>
/// <c>repair.clear_print_queue</c>: يوقف خدمة الطباعة، يحذف ملفات .SPL/.SHD فقط من مجلد الطباعة (حذف آمن داخل الجذر)،
/// ثم يعيد الخدمة لحالتها. حذف المهام العالقة نهائي فلا تراجع.
/// </summary>
public sealed class ClearPrintQueueBrick : IFixBrick
{
    private const string Spooler = "Spooler";
    private readonly IServiceControl _services;
    private readonly string _spoolFolder;
    private readonly Func<string, CancellationToken, int> _deleteSpoolFiles;
    private readonly TimeProvider _time;

    public ClearPrintQueueBrick(IServiceControl services, string spoolFolder, TimeProvider time, Func<string, CancellationToken, int>? deleteSpoolFiles = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(spoolFolder);
        ArgumentNullException.ThrowIfNull(time);
        _services = services;
        _spoolFolder = spoolFolder;
        _time = time;
        _deleteSpoolFiles = deleteSpoolFiles ?? DeleteSpoolFiles;
    }

    public string Id => RepairBrickIds.ClearPrintQueue;

    public FixLevel Level => FixLevel.Medium;

    public bool RequiresAdmin => true;

    public IReadOnlyList<FixParameterSpec> Parameters { get; } = [];

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
        Task.FromResult(new Snapshot(Id, _time.GetUtcNow(), new Dictionary<string, string>(StringComparer.Ordinal)));

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var validation = FixParameterValidator.Validate(Parameters, args);
        if (!validation.IsValid)
        {
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamNotAllowed));
        }

        if (string.IsNullOrEmpty(_spoolFolder) || !Path.IsPathFullyQualified(_spoolFolder))
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.TargetNotFound));
        }

        var before = _services.Query(Spooler);
        if (before is null)
        {
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.NotApplicable));
        }

        var wasRunning = before.State is ServiceRunState.Running or ServiceRunState.StartPending;
        if (wasRunning)
        {
            var stop = _services.StopService(Spooler, RestoreServiceGroupBrick.OpTimeout);
            if (stop != ServiceOpResult.Ok)
            {
                // قد تتوقف الخدمة لاحقاً رغم انتهاء المهلة: نطلب تشغيلها كي لا تبقى الطباعة معطّلة.
                _ = _services.StartService(Spooler, RestoreServiceGroupBrick.OpTimeout);
                return Task.FromResult(new FixOutcome(false, RepairFixKeys.Of(stop)));
            }
        }

        int deleted;
        var restart = ServiceOpResult.Ok;
        try
        {
            deleted = _deleteSpoolFiles(_spoolFolder, ct);
        }
        finally
        {
            // الخدمة تعود لحالتها مهما حدث أثناء الحذف.
            if (wasRunning)
            {
                restart = _services.StartService(Spooler, RestoreServiceGroupBrick.OpTimeout);
            }
        }

        if (restart != ServiceOpResult.Ok)
        {
            // حُذفت المهام لكن الخدمة لم تعد للعمل: لا نعلن النجاح.
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.Of(restart)));
        }

        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["deletedFiles"] = deleted.ToString(CultureInfo.InvariantCulture),
        };
        return Task.FromResult(new FixOutcome(true, RepairFixKeys.PrintQueueCleared, details));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct) =>
        Task.FromResult(new FixOutcome(false, ExecutionKeys.NotReversible));

    /// <summary>يحذف ملفات الطباعة فقط (.SPL/.SHD) المباشرة في الجذر عبر الحذف الآمن بالمقبض (يرفض الروابط ويتحقق من المسار الحقيقي).</summary>
    internal static int DeleteSpoolFiles(string folder, CancellationToken ct) =>
        SafeDeleter.DeleteMatchingFiles(folder, SpoolQueueScanner.IsSpoolFile, SpoolQueueScanner.MaxEntries, ct).DeletedFiles;
}

/// <summary>مشغّل أدوات نظام ثابتة — يُحقن للاختبار.</summary>
public interface ISystemToolRunner
{
    /// <summary>رمز الخروج، أو null عند انتهاء المهلة/تعذّر التشغيل.</summary>
    int? Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct);
}

/// <summary>
/// يشغّل أداة من System32 فقط، بمعاملات ثابتة من الكود، بلا صدفة (shell) وبلا نافذة.
/// المخرجات تُهمل (بيانات غير موثوقة لا نحتاجها؛ نعتمد رمز الخروج والمقياس الحقيقي).
/// </summary>
public sealed class SystemToolRunner : ISystemToolRunner
{
    /// <summary>الأدوات المسموح تشغيلها فقط (قائمة مغلقة).</summary>
    private static readonly HashSet<string> AllowedTools = new(StringComparer.OrdinalIgnoreCase) { "w32tm.exe" };

    public int? Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var full = Path.GetFullPath(fileName);
        if (!AllowedTools.Contains(Path.GetFileName(full))
            || system.Length == 0
            || !string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(system), StringComparison.OrdinalIgnoreCase)
            || !File.Exists(full))
        {
            return null;
        }

        var info = new ProcessStartInfo(full)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = system,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // لا نورّث بيئة المساعد (قد تحوي متغيرات يتحكم بها المستخدم مثل __COMPAT_LAYER)؛ نبقي الأساسي فقط.
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        info.Environment.Clear();
        info.Environment["SystemRoot"] = systemRoot;
        info.Environment["windir"] = systemRoot;

        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return null;
            }

            // تفريغ المخرجات كي لا تمتلئ الأنابيب فتتوقف الأداة.
            process.OutputDataReceived += static (_, _) => { };
            process.ErrorDataReceived += static (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var reg = ct.Register(() => TryKill(process));
            if (!process.WaitForExit(timeout))
            {
                TryKill(process);
                return null;
            }

            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException)
        {
            // انتهت بالفعل أو تعذّر إنهاؤها؛ لا نرمي من داخل تسجيل الإلغاء.
        }
    }
}

/// <summary>
/// <c>repair.resync_time</c>: يضمن تشغيل خدمة الوقت ثم يطلب مزامنة فورية بالأداة الرسمية
/// <c>%System32%\w32tm.exe /resync /force</c> بمعاملات ثابتة (Microsoft Learn). لا تراجع (لا معنى لإعادة ساعة خاطئة).
/// </summary>
public sealed class ResyncTimeBrick : IFixBrick
{
    private const string TimeService = "W32Time";
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(60);
    private static readonly string[] ResyncArgs = ["/resync", "/force"];

    private readonly IServiceControl _services;
    private readonly ISystemToolRunner _runner;
    private readonly TimeProvider _time;

    public ResyncTimeBrick(IServiceControl services, ISystemToolRunner runner, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(time);
        _services = services;
        _runner = runner;
        _time = time;
    }

    public string Id => RepairBrickIds.ResyncTime;

    public FixLevel Level => FixLevel.Safe;

    public bool RequiresAdmin => true;

    public IReadOnlyList<FixParameterSpec> Parameters { get; } = [];

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
        Task.FromResult(new Snapshot(Id, _time.GetUtcNow(), new Dictionary<string, string>(StringComparer.Ordinal)));

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var validation = FixParameterValidator.Validate(Parameters, args);
        if (!validation.IsValid)
        {
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamNotAllowed));
        }

        var service = _services.Query(TimeService);
        if (service is null)
        {
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.NotApplicable));
        }

        if (service.StartType == ServiceStartType.Disabled)
        {
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.TimeServiceDisabled));
        }

        if (service.State is not ServiceRunState.Running)
        {
            var start = _services.StartService(TimeService, RestoreServiceGroupBrick.OpTimeout);
            if (start != ServiceOpResult.Ok)
            {
                return Task.FromResult(new FixOutcome(false, RepairFixKeys.Of(start)));
            }
        }

        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var exit = _runner.Run(Path.Combine(system, "w32tm.exe"), ResyncArgs, ToolTimeout, ct);
        return Task.FromResult(exit == 0
            ? new FixOutcome(true, RepairFixKeys.TimeResynced)
            : new FixOutcome(false, RepairFixKeys.TimeResyncFailed));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct) =>
        Task.FromResult(new FixOutcome(false, ExecutionKeys.NotReversible));
}

/// <summary>المصنع الإنتاجي للبنات القسم (كلها تتطلب صلاحيات مدير).</summary>
public static class RepairFixCatalog
{
    public static IReadOnlyList<IFixBrick> CreateAdminBricks(TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var services = new ServiceControl();
        return
        [
            new RestoreServiceGroupBrick(services, time),
            new ClearPrintQueueBrick(services, SpoolQueueScanner.DefaultSpoolFolder(), time),
            new ResyncTimeBrick(services, new SystemToolRunner(), time),
            new Updates.ResetUpdateComponentsBrick(services, time),
        ];
    }

    public static IReadOnlyList<IFixBrick> CreateAll(TimeProvider? time = null) => CreateAdminBricks(time);
}
