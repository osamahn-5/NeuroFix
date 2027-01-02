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

        if (!_original.TryGetValue(_target, out var targetOriginal))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        // الإيقاف أولاً (قد يُرفض مع خدمات تابعة)، ثم التعطيل.
        var stop = _services.StopService(_target, OpTimeout);
        var set = stop == ServiceOpResult.Ok ? _services.SetStartType(_target, ServiceStartType.Disabled) : ServiceOpResult.Failed;
        if (stop != ServiceOpResult.Ok || set != ServiceOpResult.Ok)
        {
            Console.WriteLine("lab-diag service " + _target + ": original=" + targetOriginal + " stop=" + stop + " set=" + set);
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        if (!IsTarget(ServiceStartType.Disabled, mustRun: false))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        // الخلل يجب أن يثبت: بعض خدمات ويندوز (مثل Windows Update Medic) تعيد تفعيل ما عُطّل.
        Thread.Sleep(TimeSpan.FromSeconds(5));
        if (!IsTarget(ServiceStartType.Disabled, mustRun: false))
        {
            Console.WriteLine("lab-diag service " + _target + ": re-enabled by Windows within 5s -> " + _services.Query(_target));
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
    private bool _hyperVWasRunning;

    public string RecipeId => "recipe.repair.clock_resync";

    public async Task InjectAsync(CancellationToken ct)
    {
        _originalService = _services.Query(TimeService) ?? throw new InvalidOperationException("lab.inject_unsupported");
        _hyperVWasRunning = HyperVTimeSync.IsRunning();
        if (_hyperVWasRunning && !HyperVTimeSync.Stop())
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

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

        // الخلل يجب أن يثبت: على أجهزة Azure تصحّح خدمة مزامنة وقت Hyper-V الساعة خلال ثوانٍ حتى مع إيقاف
        // خدمة الوقت (ثبت بالتشخيص في المختبر)، لذلك تُوقف أيضاً أثناء السيناريو وتُعاد في التنظيف.
        await Task.Delay(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
        var offset = await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false);
        if (offset is null || offset.Value.TotalSeconds < 300)
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }
    }

    public async Task<bool> VerifyFixedAsync(CancellationToken ct)
    {
        var fixedNow = await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false) is { } o && Math.Abs(o.TotalSeconds) < 60;
        if (!fixedNow)
        {
            // تشخيص مؤقت خاص بالمختبر: مصدر الوقت وإعداده كما يراهما ويندوز.
            Diag("/query", "/source");
            Diag("/query", "/configuration");
        }

        return fixedNow;
    }

    private static void Diag(params string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "w32tm.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var p = System.Diagnostics.Process.Start(info);
        if (p is not null)
        {
            var text = p.StandardOutput.ReadToEnd();
            _ = p.WaitForExit(10_000);
            foreach (var line in text.Split('\n').Where(l => l.Contains("Type", StringComparison.Ordinal) || l.Contains("NtpServer", StringComparison.Ordinal) || l.Contains("Phase", StringComparison.Ordinal) || args[1] == "/source"))
            {
                Console.WriteLine("lab-diag w32tm " + args[1] + ": " + line.Trim());
            }
        }
    }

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

        if (_hyperVWasRunning)
        {
            ok &= HyperVTimeSync.Start();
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

/// <summary>
/// خاص بالمختبر: إيقاف خدمة مزامنة وقت Hyper-V الثابتة الاسم (vmictimesync) وتشغيلها على جهاز GitHub المؤقت.
/// ليست لبنة ولا تُشحن مع التطبيق؛ خارج قائمة الخدمات المغلقة عمداً.
/// </summary>
internal static partial class HyperVTimeSync
{
    private const string Name = "vmictimesync";
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ControlStop = 0x00000001;
    private const uint StateStopped = 1;
    private const uint StateRunning = 4;

    public static bool IsRunning() => State() == StateRunning;

    public static bool Stop() => With(ServiceStop | ServiceQueryStatus, svc =>
    {
        var status = new ServiceStatus();
        _ = ControlService(svc, ControlStop, ref status);
        return WaitFor(svc, StateStopped);
    });

    public static bool Start() => With(ServiceStart | ServiceQueryStatus, svc =>
    {
        _ = StartServiceW(svc, 0, IntPtr.Zero);
        return WaitFor(svc, StateRunning);
    });

    private static uint State()
    {
        uint state = 0;
        _ = With(ServiceQueryStatus, svc =>
        {
            var status = new ServiceStatus();
            if (QueryServiceStatus(svc, ref status))
            {
                state = status.CurrentState;
            }

            return true;
        });
        return state;
    }

    private static bool WaitFor(IntPtr svc, uint target)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < 30_000)
        {
            var status = new ServiceStatus();
            if (QueryServiceStatus(svc, ref status) && status.CurrentState == target)
            {
                return true;
            }

            Thread.Sleep(250);
        }

        return false;
    }

    private static bool With(uint access, Func<IntPtr, bool> action)
    {
        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var svc = OpenServiceW(scm, Name, access);
            if (svc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return action(svc);
            }
            finally
            {
                _ = CloseServiceHandle(svc);
            }
        }
        finally
        {
            _ = CloseServiceHandle(scm);
        }
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenSCManagerW(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenServiceW(IntPtr scm, string name, uint access);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(IntPtr handle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ControlService(IntPtr svc, uint control, ref ServiceStatus status);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatus(IntPtr svc, ref ServiceStatus status);

    [LibraryImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StartServiceW(IntPtr svc, uint argc, IntPtr argv);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }
}

/// <summary>
/// <c>recipe.repair.update_components</c>: ويندوز يصلح قاعدة DataStore التالفة ذاتياً (ثبت في المختبر)، لذلك نفتعل عطلاً
/// لا يصلحه: نُبعد مجلد DataStore جانباً (اسم خاص بالمختبر) ونضع مكانه **ملفاً** للقراءة فقط بالاسم نفسه، فيتعذّر على
/// Windows Update إنشاء قاعدته ويفشل البحث فعلياً. إعادة الضبط تنشئ SoftwareDistribution جديداً فيزول العطل.
/// التنظيف يعيد المجلد الأصلي ويحذف ما أنشأه الإصلاح من .nf* (جهاز المختبر مؤقت) ويعيد الخدمات.
/// </summary>
public sealed class UpdateComponentsScenario : ILabScenario
{
    private static readonly string[] Services = ["wuauserv", "BITS", "CryptSvc"];
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromMinutes(6);
    private const string LabAside = "DataStore.nflab";
    private readonly ServiceControl _services = new();
    private readonly Sections.Repair.Updates.UpdateScanProbe _probe = new();
    private readonly Dictionary<string, ServiceSnapshot> _original = new(StringComparer.OrdinalIgnoreCase);

    public string RecipeId => "recipe.repair.update_components";

    private static string Sd() => Sections.Repair.Updates.UpdateComponentPaths.SoftwareDistribution()!;

    private static string Blocker() => Path.Combine(Sd(), "DataStore");

    public Task InjectAsync(CancellationToken ct)
    {
        foreach (var name in Services)
        {
            if (_services.Query(name) is { } s)
            {
                _original[name] = s;
            }
        }

        if (!_original.TryGetValue("wuauserv", out var wu))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        // صور GitHub قد تعطّل Windows Update: نفعّلها يدوياً للسيناريو ونعيدها في التنظيف.
        if (wu.StartType == ServiceStartType.Disabled)
        {
            _ = _services.SetStartType("wuauserv", ServiceStartType.Manual);
        }

        var stop = _services.StopService("wuauserv", TimeSpan.FromSeconds(60));
        try
        {
            Directory.CreateDirectory(Sd());
            if (Directory.Exists(Blocker()))
            {
                Directory.Move(Blocker(), Path.Combine(Sd(), LabAside));
            }

            File.WriteAllText(Blocker(), "neurofix lab blocker");
            File.SetAttributes(Blocker(), FileAttributes.ReadOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine("lab-diag update: block failed stop=" + stop + " " + ex.GetType().Name);
            throw new InvalidOperationException("lab.inject_unsupported", ex);
        }

        // الخلل يجب أن يكون حقيقياً: بحث فعلي واحد يفشل (الكشف العميق في المحرك يعيد البحث بنفسه).
        var r = _probe.TryScan(ScanTimeout, ct);
        Console.WriteLine("lab-diag update: scan=" + (r?.ToString() ?? "unavailable") + " blocker=" + File.Exists(Blocker()));
        var failures = r == false ? 1 : 0;

        // تشخيص مؤقت: ما يراه الكاشف في سجل الأحداث (معرّف/رمز فقط)، وكل معرّفات السجل الأخيرة.
        var seen = new Sections.Repair.Updates.UpdateEventSource().Read(TimeSpan.FromHours(1));
        Console.WriteLine("lab-diag update: events=" + (seen is null ? "unreadable" : string.Join(",", seen.Select(e => e.Id + ":" + (e.ErrorCode?.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) ?? "-")))));
        try
        {
            using var all = new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery(
                Sections.Repair.Updates.UpdateEventSource.LogName, System.Diagnostics.Eventing.Reader.PathType.LogName,
                "*[System[TimeCreated[timediff(@SystemTime) <= 3600000]]]") { ReverseDirection = true });
            var ids = new List<int>();
            for (var e = all.ReadEvent(); e is not null && ids.Count < 40; e = all.ReadEvent())
            {
                using (e)
                {
                    ids.Add(e.Id);
                }
            }

            Console.WriteLine("lab-diag update: allIds=" + string.Join(",", ids));
        }
        catch (System.Diagnostics.Eventing.Reader.EventLogException ex)
        {
            Console.WriteLine("lab-diag update: log error " + ex.Message.Length);
        }

        // تشخيص مؤقت: ما يراه الفحص العميق نفسه.
        var deep = new RepairScanner().ScanAsync(Core.Contracts.ScanDepth.Deep, ct).GetAwaiter().GetResult();
        Console.WriteLine("lab-diag update: deep=" + string.Join(" | ", deep.Where(e => e.Kind == Sections.Repair.Updates.UpdateHealth.EvidenceKind)
            .Select(e => e.Id + " " + string.Join(",", e.Data.Select(kv => kv.Key + "=" + kv.Value)))));

        if (failures < 1)
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyFixedAsync(CancellationToken ct)
    {
        var backedUp = Directory.GetDirectories(Path.GetDirectoryName(Sd())!, "SoftwareDistribution.nfbak-*").Length > 0;
        return Task.FromResult(backedUp && _probe.TryScan(ScanTimeout, ct) == true);
    }

    /// <summary>التراجع أعاد المجلد المعطوب: الملف الحاجز رجع مكانه.</summary>
    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) => Task.FromResult(File.Exists(Blocker()));

    public Task<bool> SideEffectsCleanAsync(CancellationToken ct) =>
        Task.FromResult(!_original.TryGetValue("CryptSvc", out var c)
            || (_services.Query("CryptSvc") is { } now && now.StartType == c.StartType));

    public Task CleanupAsync(CancellationToken ct)
    {
        _ = _services.StopService("wuauserv", TimeSpan.FromSeconds(60));
        _ = _services.StopService("BITS", TimeSpan.FromSeconds(60));
        var ok = true;
        try
        {
            // إن بقي الأصل في نسخة .nfbak (لم يصل التشغيل إلى التراجع) نعيده مكانه أولاً.
            foreach (var folder in new[] { Sd(), Sections.Repair.Updates.UpdateComponentPaths.Catroot2()! })
            {
                var backup = Directory.GetDirectories(Path.GetDirectoryName(folder)!, Path.GetFileName(folder) + ".nfbak-*").OrderDescending(StringComparer.Ordinal).FirstOrDefault();
                if (backup is not null)
                {
                    if (Directory.Exists(folder))
                    {
                        Directory.Delete(folder, recursive: true);
                    }

                    Directory.Move(backup, folder);
                }

                foreach (var extra in Directory.GetDirectories(Path.GetDirectoryName(folder)!, Path.GetFileName(folder) + ".nf*-*"))
                {
                    Directory.Delete(extra, recursive: true);
                }
            }

            if (File.Exists(Blocker()))
            {
                File.SetAttributes(Blocker(), FileAttributes.Normal);
                File.Delete(Blocker());
            }

            var aside = Path.Combine(Sd(), LabAside);
            if (Directory.Exists(aside))
            {
                Directory.Move(aside, Blocker());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ok = false;
        }

        foreach (var (name, original) in _original)
        {
            ok &= _services.SetStartType(name, original.StartType) == ServiceOpResult.Ok;
            if (original.State is ServiceRunState.Running or ServiceRunState.StartPending)
            {
                _ = _services.StartService(name, TimeSpan.FromSeconds(60));
            }
        }

        return ok ? Task.CompletedTask : throw new InvalidOperationException("lab.cleanup_failed");
    }
}
