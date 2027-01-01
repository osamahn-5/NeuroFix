using System.Runtime.InteropServices;
using NeuroFix.Sections.Repair.Scanners;
using NeuroFix.Sections.Repair.Services;

namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// سيناريو خدمات مجموعة مغلقة: يحفظ حالة كل خدمات المجموعة، ثم يعطّل ويوقف خدمة واحدة ثابتة (الهدف).
/// الأسماء من القائمة المغلقة فقط، و<see cref="ServiceControl"/> يرفض غيرها بنفسه.
/// التنظيف يعيد كل خدمة إلى نوع تشغيلها وحالتها الأصليين.
/// </summary>
public abstract class ServiceGroupScenario : ILabScenario
{
    private static readonly TimeSpan OpTimeout = TimeSpan.FromSeconds(60);
    private readonly IServiceControl _services;
    private readonly string _groupId;
    private readonly string _target;
    private readonly Dictionary<string, ServiceSnapshot> _original = new(StringComparer.OrdinalIgnoreCase);

    protected ServiceGroupScenario(string recipeId, string groupId, string target, IServiceControl? services = null)
    {
        RecipeId = recipeId;
        _groupId = groupId;
        _target = target;
        _services = services ?? new ServiceControl();
    }

    public string RecipeId { get; }

    private RepairServiceGroup Group => RepairServices.Find(_groupId) ?? throw new InvalidOperationException("lab.inject_unsupported");

    private RepairService Target => Group.Services.Single(s => string.Equals(s.Name, _target, StringComparison.OrdinalIgnoreCase));

    public Task InjectAsync(CancellationToken ct)
    {
        foreach (var service in Group.Services)
        {
            if (_services.Query(service.Name) is { } s)
            {
                _original[service.Name] = s;
            }
        }

        if (!_original.ContainsKey(_target))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        // الإيقاف أولاً (قد يُرفض مع خدمات تابعة)، ثم التعطيل.
        var stop = _services.StopService(_target, OpTimeout);
        if (stop != ServiceOpResult.Ok || _services.SetStartType(_target, ServiceStartType.Disabled) != ServiceOpResult.Ok)
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        if (!IsTarget(ServiceStartType.Disabled, mustRun: false))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        return Task.CompletedTask;
    }

    /// <summary>أُصلح: الهدف لم يعد معطّلاً، ويعمل إن كان نوعه الافتراضي تلقائياً.</summary>
    public Task<bool> VerifyFixedAsync(CancellationToken ct) =>
        Task.FromResult(IsTarget(Target.DefaultStartType, mustRun: Target.DefaultStartType == ServiceStartType.Automatic));

    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) =>
        Task.FromResult(_services.Query(_target) is { StartType: ServiceStartType.Disabled } s && !IsRunning(s.State));

    /// <summary>بقية خدمات المجموعة على نوع تشغيلها وحالة تشغيلها الأصليين.</summary>
    public Task<bool> SideEffectsCleanAsync(CancellationToken ct)
    {
        foreach (var (name, original) in _original)
        {
            if (string.Equals(name, _target, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_services.Query(name) is not { } now || now.StartType != original.StartType || IsRunning(now.State) != IsRunning(original.State))
            {
                return Task.FromResult(false);
            }
        }

        return Task.FromResult(true);
    }

    public Task CleanupAsync(CancellationToken ct)
    {
        var ok = true;
        foreach (var service in Group.Services)
        {
            if (!_original.TryGetValue(service.Name, out var original))
            {
                continue;
            }

            ok &= _services.SetStartType(service.Name, original.StartType) == ServiceOpResult.Ok;
            var now = _services.Query(service.Name);
            if (IsRunning(original.State) && now is not null && !IsRunning(now.State))
            {
                ok &= _services.StartService(service.Name, OpTimeout) == ServiceOpResult.Ok;
            }
            else if (!IsRunning(original.State) && now is not null && IsRunning(now.State))
            {
                // قد ترفض خدمة لها توابع عاملة؛ الأهم نوع التشغيل الذي أُعيد أعلاه.
                _ = _services.StopService(service.Name, OpTimeout);
            }
        }

        return ok ? Task.CompletedTask : throw new InvalidOperationException("lab.cleanup_failed");
    }

    private bool IsTarget(ServiceStartType startType, bool mustRun) =>
        _services.Query(_target) is { } s && s.StartType == startType && (!mustRun || IsRunning(s.State));

    private static bool IsRunning(ServiceRunState state) => state is ServiceRunState.Running or ServiceRunState.StartPending;
}

/// <summary><c>recipe.repair.print_service</c>: تعطيل Print Spooler وإيقافه.</summary>
public sealed class PrintServiceScenario() : ServiceGroupScenario("recipe.repair.print_service", RepairServices.Print, "Spooler");

/// <summary><c>recipe.repair.audio_service</c>: تعطيل Windows Audio وإيقافه (منشئ نقاط النهاية يبقى كما هو).</summary>
public sealed class AudioServiceScenario() : ServiceGroupScenario("recipe.repair.audio_service", RepairServices.Audio, "Audiosrv");

/// <summary><c>recipe.repair.update_services</c>: تعطيل خدمة Windows Update وإيقافها.</summary>
public sealed class UpdateServicesScenario() : ServiceGroupScenario("recipe.repair.update_services", RepairServices.Update, "wuauserv");

/// <summary><c>recipe.repair.time_service</c>: تعطيل Windows Time وإيقافها.</summary>
public sealed class TimeServiceScenario() : ServiceGroupScenario("recipe.repair.time_service", RepairServices.Time, "W32Time");

/// <summary>
/// <c>recipe.repair.print_queue</c>: ملفا مهمة وهميان قديمان (أسماء ثابتة تبدأ بـ NFLAB) في مجلد الطباعة،
/// مع ملف حارس غير خاص بالطباعة يجب أن يبقى. التنظيف يحذف ملفاتنا فقط ويعيد حالة الخدمة.
/// </summary>
public sealed class PrintQueueScenario : ILabScenario
{
    private const string Spooler = "Spooler";
    private static readonly string[] FakeJobs = ["NFLAB0001.SPL", "NFLAB0001.SHD"];
    private const string Sentinel = "NFLAB-sentinel.txt";
    private readonly ServiceControl _services = new();
    private readonly string _folder = SpoolQueueScanner.DefaultSpoolFolder();
    private ServiceSnapshot? _original;

    public string RecipeId => "recipe.repair.print_queue";

    public Task InjectAsync(CancellationToken ct)
    {
        _original = _services.Query(Spooler) ?? throw new InvalidOperationException("lab.inject_unsupported");
        if (!IsRunning(_original.State) && _services.StartService(Spooler, TimeSpan.FromSeconds(60)) != ServiceOpResult.Ok)
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        Directory.CreateDirectory(_folder);
        var old = DateTime.UtcNow.AddHours(-1);
        foreach (var name in FakeJobs.Append(Sentinel))
        {
            var path = Path.Combine(_folder, name);
            File.WriteAllText(path, "neurofix lab");
            File.SetLastWriteTimeUtc(path, old);
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyFixedAsync(CancellationToken ct) =>
        Task.FromResult(FakeJobs.All(n => !File.Exists(Path.Combine(_folder, n))) && _services.Query(Spooler) is { } s && IsRunning(s.State));

    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) => Task.FromResult(false);

    public Task<bool> SideEffectsCleanAsync(CancellationToken ct) =>
        Task.FromResult(File.Exists(Path.Combine(_folder, Sentinel)) && _services.Query(Spooler) is { } s && IsRunning(s.State));

    public Task CleanupAsync(CancellationToken ct)
    {
        foreach (var name in FakeJobs.Append(Sentinel))
        {
            var path = Path.Combine(_folder, name);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        if (_original is { } o && !IsRunning(o.State))
        {
            _ = _services.StopService(Spooler, TimeSpan.FromSeconds(60));
        }

        return Task.CompletedTask;
    }

    private static bool IsRunning(ServiceRunState state) => state is ServiceRunState.Running or ServiceRunState.StartPending;
}

/// <summary>
/// <c>recipe.repair.clock_resync</c>: إيقاف خدمة الوقت (كي لا تصحّح الساعة تلقائياً قبل القياس، كما على أجهزة Azure)
/// ثم إرجاع ساعة النظام عشر دقائق (SetSystemTime، بلا أوامر). التنظيف يصحّح الساعة بالفرق المقاس
/// — فقط إن كنا غيّرناها فعلاً — ويعيد خدمة الوقت إلى حالتها الأصلية.
/// </summary>
public sealed partial class ClockOffScenario : ILabScenario
{
    private const string TimeService = "W32Time";
    private static readonly TimeSpan Skew = TimeSpan.FromMinutes(10);
    private readonly SntpClient _sntp = new();
    private readonly ServiceControl _services = new();
    private ServiceSnapshot? _originalService;
    private bool _clockChanged;

    public string RecipeId => "recipe.repair.clock_resync";

    public async Task InjectAsync(CancellationToken ct)
    {
        _originalService = _services.Query(TimeService) ?? throw new InvalidOperationException("lab.inject_unsupported");
        if (await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false) is null
            || _services.StopService(TimeService, TimeSpan.FromSeconds(60)) != ServiceOpResult.Ok)
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        if (!TrySetUtc(DateTime.UtcNow - Skew))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        _clockChanged = true;

        // الخلل يجب أن يثبت (لا مصحّح آخر يعيد الساعة). تشخيص مؤقت: نطبع الفرق وحالة خدمة الوقت كل ثانيتين.
        TimeSpan? offset = null;
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            offset = await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false);
            Console.WriteLine("lab-diag clock: t=" + ((i + 1) * 2) + "s offset=" + (offset?.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) ?? "?")
                + " w32time=" + (_services.Query(TimeService)?.State.ToString() ?? "?"));
        }

        if (offset is null || offset.Value.TotalSeconds < 300)
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }
    }

    public async Task<bool> VerifyFixedAsync(CancellationToken ct) =>
        await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false) is { } o && Math.Abs(o.TotalSeconds) < 60;

    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) => Task.FromResult(false);

    public async Task<bool> SideEffectsCleanAsync(CancellationToken ct) =>
        await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false) is not null
        && _services.Query(TimeService) is { } s && s.StartType != ServiceStartType.Disabled;

    public async Task CleanupAsync(CancellationToken ct)
    {
        var ok = true;
        if (_clockChanged)
        {
            var offset = await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false);
            if (offset is null)
            {
                // لا خادم وقت: نعيد الدقائق العشر التي أرجعناها بأنفسنا تقريباً.
                _ = TrySetUtc(DateTime.UtcNow + Skew);
                ok = false;
            }
            else if (Math.Abs(offset.Value.TotalSeconds) >= 2)
            {
                ok &= TrySetUtc(DateTime.UtcNow + offset.Value);
            }
        }

        if (_originalService is { } original)
        {
            ok &= _services.SetStartType(TimeService, original.StartType) == ServiceOpResult.Ok;
            var running = original.State is ServiceRunState.Running or ServiceRunState.StartPending;
            var now = _services.Query(TimeService);
            if (running && now is { State: not (ServiceRunState.Running or ServiceRunState.StartPending) })
            {
                ok &= _services.StartService(TimeService, TimeSpan.FromSeconds(60)) == ServiceOpResult.Ok;
            }
        }

        if (!ok)
        {
            throw new InvalidOperationException("lab.cleanup_failed");
        }
    }

    private static bool TrySetUtc(DateTime utc)
    {
        var st = new SystemTime
        {
            Year = (ushort)utc.Year,
            Month = (ushort)utc.Month,
            DayOfWeek = (ushort)utc.DayOfWeek,
            Day = (ushort)utc.Day,
            Hour = (ushort)utc.Hour,
            Minute = (ushort)utc.Minute,
            Second = (ushort)utc.Second,
            Milliseconds = (ushort)utc.Millisecond,
        };
        return SetSystemTime(in st);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetSystemTime(in SystemTime time);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }
}
