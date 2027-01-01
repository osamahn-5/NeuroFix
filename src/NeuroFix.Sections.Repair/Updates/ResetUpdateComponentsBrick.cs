using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Repair.Fixes;
using NeuroFix.Sections.Repair.Services;

namespace NeuroFix.Sections.Repair.Updates;

/// <summary>
/// <c>repair.reset_update_components</c> (حساس): الإجراء الموثّق من مايكروسوفت لإعادة ضبط مكوّنات Windows Update —
/// إيقاف wuauserv وBITS وCryptSvc، ثم **إعادة تسمية** (لا حذف) مجلدي SoftwareDistribution وcatroot2 باسم فيه طابع زمني،
/// ثم إعادة الخدمات لحالتها. ويندوز ينشئ المجلدين من جديد. التراجع يعيد الأسماء الأصلية (ويحتفظ بالجديد باسم آخر).
/// لا معاملات: المسارات من المجلدات المعروفة فقط، والخدمات من القائمة المغلقة.
/// </summary>
public sealed class ResetUpdateComponentsBrick : IFixBrick
{
    public const string StampKey = "stamp";
    internal const string BackupInfix = ".nfbak-";
    internal const string NewInfix = ".nfnew-";
    private static readonly string[] ServiceOrder = ["wuauserv", "BITS", "CryptSvc"];
    private readonly IServiceControl _services;
    private readonly TimeProvider _time;
    private readonly Func<string?>[] _folders;
    private string? _pendingStamp;

    public ResetUpdateComponentsBrick(IServiceControl services, TimeProvider time, Func<string?>? softwareDistribution = null, Func<string?>? catroot2 = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(time);
        _services = services;
        _time = time;
        _folders = [softwareDistribution ?? UpdateComponentPaths.SoftwareDistribution, catroot2 ?? UpdateComponentPaths.Catroot2];
    }

    public string Id => RepairBrickIds.ResetUpdateComponents;

    public FixLevel Level => FixLevel.Sensitive;

    public bool RequiresAdmin => true;

    public IReadOnlyList<FixParameterSpec> Parameters { get; } = [];

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        var stamp = _time.GetUtcNow().UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        _pendingStamp = stamp;
        var state = new Dictionary<string, string>(StringComparer.Ordinal) { [StampKey] = stamp };
        foreach (var name in ServiceOrder)
        {
            if (_services.Query(name) is { } s)
            {
                state[name] = s.StartType.ToString() + "|" + s.State.ToString();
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
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamNotAllowed));
        }

        var stamp = _pendingStamp ?? _time.GetUtcNow().UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        _pendingStamp = null;

        var before = ServiceOrder.Select(n => (Name: n, Snap: _services.Query(n))).Where(x => x.Snap is not null).ToList();
        if (before.Count == 0)
        {
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.NotApplicable));
        }

        var stopped = new List<string>();
        foreach (var (name, snap) in before)
        {
            ct.ThrowIfCancellationRequested();
            if (IsRunning(snap!.State))
            {
                var stop = _services.StopService(name, RestoreServiceGroupBrick.OpTimeout);
                if (stop != ServiceOpResult.Ok)
                {
                    RestartRunning(before);
                    return Task.FromResult(new FixOutcome(false, RepairFixKeys.Of(stop)));
                }

                stopped.Add(name);
            }
        }

        var renamed = new List<(string From, string To)>();
        foreach (var folder in _folders.Select(f => f()))
        {
            if (folder is null || !Directory.Exists(folder))
            {
                continue;
            }

            var target = folder + BackupInfix + stamp;
            if (!TryRename(folder, target))
            {
                // نعيد ما غيّرناه في هذا الاستدعاء ثم نعيد الخدمات: لا تغييرات جزئية صامتة.
                foreach (var (from, to) in Enumerable.Reverse(renamed))
                {
                    _ = TryRename(to, from);
                }

                RestartRunning(before);
                return Task.FromResult(new FixOutcome(false, RepairFixKeys.FolderLocked));
            }

            renamed.Add((folder, target));
        }

        var restart = RestartRunning(before);
        if (!restart)
        {
            return Task.FromResult(new FixOutcome(false, RepairFixKeys.ServiceTimeout));
        }

        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StampKey] = stamp,
            ["renamedFolders"] = renamed.Count.ToString(CultureInfo.InvariantCulture),
        };
        return Task.FromResult(new FixOutcome(true, RepairFixKeys.UpdateReset, details));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.BrickId, Id, StringComparison.Ordinal)
            || snapshot.State is null
            || !snapshot.State.TryGetValue(StampKey, out var stamp)
            || !IsStamp(stamp))
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
        }

        // اللقطة غير موثوقة: خدمات القائمة الثابتة فقط وقيم تعداد معروفة.
        var states = new List<(string Name, ServiceStartType Start, ServiceRunState Run)>();
        foreach (var name in ServiceOrder)
        {
            if (!snapshot.State.TryGetValue(name, out var raw))
            {
                continue;
            }

            if (!RestoreServiceGroupBrick.TryParseState(raw, out var start, out var run))
            {
                return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
            }

            states.Add((name, start, run));
        }

        foreach (var name in ServiceOrder)
        {
            _ = _services.StopService(name, RestoreServiceGroupBrick.OpTimeout);
        }

        var missing = false;
        foreach (var folder in _folders.Select(f => f()))
        {
            if (folder is null)
            {
                continue;
            }

            var backup = folder + BackupInfix + stamp;
            if (!Directory.Exists(backup))
            {
                missing = true;
                continue;
            }

            if (Directory.Exists(folder) && !TryRename(folder, folder + NewInfix + stamp))
            {
                return Task.FromResult(new FixOutcome(false, RepairFixKeys.FolderLocked));
            }

            if (!TryRename(backup, folder))
            {
                return Task.FromResult(new FixOutcome(false, RepairFixKeys.FolderLocked));
            }
        }

        foreach (var (name, start, run) in states)
        {
            _ = _services.SetStartType(name, start);
            if (IsRunning(run))
            {
                _ = _services.StartService(name, RestoreServiceGroupBrick.OpTimeout);
            }
        }

        return Task.FromResult(missing
            ? new FixOutcome(false, RepairFixKeys.BackupMissing)
            : new FixOutcome(true, RepairFixKeys.UpdateResetReverted));
    }

    /// <summary>إعادة تسمية مجلد حقيقي (لا رابط) إلى اسم غير موجود في نفس المجلد الأب.</summary>
    internal static bool TryRename(string from, string to)
    {
        try
        {
            var info = new DirectoryInfo(from);
            if (!info.Exists
                || (info.Attributes & FileAttributes.ReparsePoint) != 0
                || Directory.Exists(to)
                || File.Exists(to)
                || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(from)), Path.GetDirectoryName(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            Directory.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool IsStamp(string value) =>
        value.Length == 14 && value.All(char.IsAsciiDigit);

    private bool RestartRunning(List<(string Name, ServiceSnapshot? Snap)> before)
    {
        var ok = true;
        foreach (var (name, snap) in Enumerable.Reverse(before))
        {
            if (snap is not null && IsRunning(snap.State))
            {
                ok &= _services.StartService(name, RestoreServiceGroupBrick.OpTimeout) == ServiceOpResult.Ok;
            }
        }

        return ok;
    }

    private static bool IsRunning(ServiceRunState state) => state is ServiceRunState.Running or ServiceRunState.StartPending;
}
