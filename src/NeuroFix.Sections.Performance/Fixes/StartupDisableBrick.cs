using System.Buffers.Binary;
using System.Globalization;
using System.Security;
using Microsoft.Win32;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>
/// تعطيل عنصر إقلاع بالطريقة نفسها التي يستخدمها «مدير المهام»: كتابة قيمة «معطّل» في
/// <c>Explorer\StartupApproved\Run</c> (أو <c>StartupFolder</c>). لا نحذف العنصر ولا نلمس أمره.
/// التراجع يعيد البايتات السابقة حرفياً من اللقطة، أو يحذف القيمة إن لم تكن موجودة قبلنا.
/// جذر السجل والمسار الأساسي ومجلد الإقلاع تُحقن (للاختبار على مفتاح تجريبي).
/// </summary>
public sealed class StartupDisableBrick : IFixBrick
{
    public const string NameParam = "name";
    public const string NamePattern = @"^[\w .\-()]{1,100}$";

    /// <summary>المسار الأساسي الحقيقي تحت HKCU/HKLM.</summary>
    public const string DefaultBasePath = @"Software\Microsoft\Windows\CurrentVersion";

    internal const string LocationRun = "Run";
    internal const string LocationStartupFolder = "StartupFolder";
    private const int MaxSnapshotBytes = 64;

    // صيغة StartupApproved: 4 بايت حالة (0x02 مفعّل، 0x03 معطّل) + 8 بايت FILETIME لوقت التعطيل.
    private const byte DisabledFlag = 0x03;
    private const int ApprovedValueLength = 12;

    private readonly RegistryKey _hive;
    private readonly string _basePath;
    private readonly string _startupFolder;
    private readonly TimeProvider _time;

    public StartupDisableBrick(
        string id,
        bool requiresAdmin,
        RegistryKey hive,
        string basePath,
        string startupFolder,
        TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(basePath);
        ArgumentNullException.ThrowIfNull(startupFolder);
        ArgumentNullException.ThrowIfNull(time);

        Id = id;
        RequiresAdmin = requiresAdmin;
        _hive = hive;
        _basePath = basePath.TrimEnd('\\');
        _startupFolder = startupFolder;
        _time = time;
        Parameters = [new FixParameterSpec(NameParam, ParamType.String, Required: true, Pattern: NamePattern, MaxLength: 100)];
    }

    public string Id { get; }

    public FixLevel Level => FixLevel.Safe;

    public bool RequiresAdmin { get; }

    public IReadOnlyList<FixParameterSpec> Parameters { get; }

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var state = new Dictionary<string, string>(StringComparer.Ordinal) { ["location"] = string.Empty };

        if (FixParameterValidator.Validate(Parameters, args).IsValid)
        {
            try
            {
                var target = FindTarget(args[NameParam]);
                if (target is not null)
                {
                    state["location"] = target.Value.Location;
                    state[NameParam] = target.Value.Name;
                    using var approved = _hive.OpenSubKey(ApprovedPath(target.Value.Location), writable: false);
                    var existing = approved?.GetValue(target.Value.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    state["existed"] = existing is null ? "false" : "true";
                    if (existing is not null)
                    {
                        var kind = approved!.GetValueKind(target.Value.Name);
                        state["kind"] = kind.ToString();
                        if (kind == RegistryValueKind.Binary && existing is byte[] bytes)
                        {
                            state["value"] = Convert.ToBase64String(bytes);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                state["location"] = string.Empty;
            }
        }

        return Task.FromResult(new Snapshot(Id, _time.GetUtcNow(), state));
    }

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var validation = FixParameterValidator.Validate(Parameters, args);
        if (!validation.IsValid)
        {
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamPattern));
        }

        // عناصر الحماية والعتاد الأساسية لا تُعطّل أبداً — يُفرض هنا داخل اللبنة نفسها،
        // لأن الخطة قد لا تأتي من PlanBuilder (برنامج خبيث يشغّل المساعد بخطة معدّلة، أو خطة من الذكاء الاصطناعي).
        if (EssentialStartup.IsEssential(args[NameParam]))
        {
            return Task.FromResult(new FixOutcome(false, FixErrorKeys.ParamNotAllowed));
        }

        try
        {
            var target = FindTarget(args[NameParam]);
            if (target is null)
            {
                return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.TargetNotFound));
            }

            var (location, name) = target.Value;
            if (EssentialStartup.IsEssential(name))
            {
                return Task.FromResult(new FixOutcome(false, FixErrorKeys.ParamNotAllowed));
            }

            using var approved = _hive.CreateSubKey(ApprovedPath(location), writable: true);

            // قيمة موجودة بنوع غير ثنائي لا يمكن ضمان استعادتها كما هي: نرفض دون تغيير.
            if (approved.GetValue(name) is not null && approved.GetValueKind(name) != RegistryValueKind.Binary)
            {
                return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.UnsupportedState));
            }

            var data = new byte[ApprovedValueLength];
            data[0] = DisabledFlag;
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(4), _time.GetUtcNow().ToFileTime());
            approved.SetValue(name, data, RegistryValueKind.Binary);

            var details = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["location"] = location,
                ["name"] = name,
            };
            return Task.FromResult(new FixOutcome(true, PerformanceFixKeys.StartupDisabled, details));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SystemError));
        }
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // اللقطة قد تأتي من سجل على القرص: نعاملها كبيانات غير موثوقة ونتحقق من كل حقل.
        if (!string.Equals(snapshot.BrickId, Id, StringComparison.Ordinal) || snapshot.State is null
            || !snapshot.State.TryGetValue("location", out var location))
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
        }

        if (location.Length == 0)
        {
            // لم يُعثر على العنصر وقت اللقطة، إذن لم نغيّر شيئاً.
            return Task.FromResult(new FixOutcome(true, PerformanceFixKeys.StartupRestored));
        }

        if (!IsValidLocation(location)
            || !snapshot.State.TryGetValue(NameParam, out var name)
            || !FixParameterValidator.Validate(Parameters, new Dictionary<string, string>(StringComparer.Ordinal) { [NameParam] = name }).IsValid
            || !snapshot.State.TryGetValue("existed", out var existed)
            || existed is not ("true" or "false"))
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
        }

        byte[]? original = null;
        if (existed == "true")
        {
            if (!snapshot.State.TryGetValue("kind", out var kind)
                || !string.Equals(kind, nameof(RegistryValueKind.Binary), StringComparison.Ordinal)
                || !snapshot.State.TryGetValue("value", out var encoded)
                || !TryDecode(encoded, out original))
            {
                return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
            }
        }

        try
        {
            using var approved = _hive.CreateSubKey(ApprovedPath(location), writable: true);
            if (original is not null)
            {
                approved.SetValue(name, original, RegistryValueKind.Binary);
            }
            else
            {
                approved.DeleteValue(name, throwOnMissingValue: false);
            }

            return Task.FromResult(new FixOutcome(true, PerformanceFixKeys.StartupRestored));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SystemError));
        }
    }

    private static bool IsValidLocation(string location) =>
        string.Equals(location, LocationRun, StringComparison.Ordinal)
        || string.Equals(location, LocationStartupFolder, StringComparison.Ordinal);

    private static bool TryDecode(string encoded, out byte[]? bytes)
    {
        bytes = null;
        if (encoded.Length > MaxSnapshotBytes * 2)
        {
            return false;
        }

        var buffer = new byte[MaxSnapshotBytes];
        if (!Convert.TryFromBase64String(encoded, buffer, out var written))
        {
            return false;
        }

        bytes = buffer.AsSpan(0, written).ToArray();
        return true;
    }

    private string ApprovedPath(string location) =>
        string.Create(CultureInfo.InvariantCulture, $@"{_basePath}\Explorer\StartupApproved\{location}");

    /// <summary>
    /// يبحث عن العنصر بالاسم (بلا حساسية لحالة الأحرف كما في ويندوز) ويعيد اسمه الحقيقي.
    /// لا يُبنى أي مسار من الاسم المُدخل: نقارن فقط مع ما هو موجود فعلاً.
    /// </summary>
    private (string Location, string Name)? FindTarget(string requested)
    {
        using (var run = _hive.OpenSubKey(_basePath + @"\Run", writable: false))
        {
            if (run is not null)
            {
                foreach (var valueName in run.GetValueNames())
                {
                    if (string.Equals(valueName, requested, StringComparison.OrdinalIgnoreCase))
                    {
                        return (LocationRun, valueName);
                    }
                }
            }
        }

        if (_startupFolder.Length > 0 && Path.IsPathFullyQualified(_startupFolder) && Directory.Exists(_startupFolder))
        {
            foreach (var file in Directory.EnumerateFiles(_startupFolder))
            {
                var fileName = Path.GetFileName(file);
                if (string.Equals(fileName, requested, StringComparison.OrdinalIgnoreCase))
                {
                    return (LocationStartupFolder, fileName);
                }
            }
        }

        return null;
    }
}
