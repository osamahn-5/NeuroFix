using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NeuroFix.Sections.Repair.Services;

/// <summary>لقطة لحالة خدمة واحدة.</summary>
public sealed record ServiceSnapshot(string Name, ServiceStartType StartType, ServiceRunState State);

/// <summary>نتيجة عملية على خدمة.</summary>
public enum ServiceOpResult
{
    Ok,
    NotFound,
    AccessDenied,
    DependentServicesRunning,
    Timeout,
    Failed,
}

/// <summary>
/// واجهة صغيرة للتحكم بالخدمات تُحقن لاختبار المنطق دون لمس الجهاز. التنفيذ الحقيقي يرفض
/// أي اسم خارج <see cref="RepairServices"/> حتى لو استُدعي مباشرة.
/// </summary>
public interface IServiceControl
{
    /// <summary>null إن كانت الخدمة غير موجودة أو تعذّرت قراءتها.</summary>
    ServiceSnapshot? Query(string name);

    ServiceOpResult SetStartType(string name, ServiceStartType startType);

    ServiceOpResult StartService(string name, TimeSpan timeout);

    ServiceOpResult StopService(string name, TimeSpan timeout);
}

/// <summary>التنفيذ الحقيقي عبر advapi32 مباشرة (لا sc.exe ولا PowerShell).</summary>
public sealed class ServiceControl : IServiceControl
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    public ServiceSnapshot? Query(string name)
    {
        if (!RepairServices.IsAllowed(name))
        {
            return null;
        }

        using var scm = ServiceNative.OpenScm(ServiceNative.ScManagerConnect);
        if (scm.IsInvalid)
        {
            return null;
        }

        using var svc = ServiceNative.OpenService(scm, name, ServiceNative.ServiceQueryConfig | ServiceNative.ServiceQueryStatus);
        if (svc.IsInvalid)
        {
            return null;
        }

        var start = ServiceNative.QueryStartType(svc);
        var state = ServiceNative.QueryState(svc);
        return start is null || state is null ? null : new ServiceSnapshot(name, start.Value, state.Value);
    }

    public ServiceOpResult SetStartType(string name, ServiceStartType startType)
    {
        if (!RepairServices.IsAllowed(name) || startType is not (ServiceStartType.Automatic or ServiceStartType.Manual or ServiceStartType.Disabled))
        {
            return ServiceOpResult.Failed;
        }

        return WithService(name, ServiceNative.ServiceChangeConfig, svc =>
            ServiceNative.ChangeServiceConfigW(
                svc,
                ServiceNative.ServiceNoChange,
                (uint)startType,
                ServiceNative.ServiceNoChange,
                null, null, 0, null, null, null, null)
                ? ServiceOpResult.Ok
                : MapError(Marshal.GetLastPInvokeError()));
    }

    public ServiceOpResult StartService(string name, TimeSpan timeout) =>
        WithService(name, ServiceNative.ServiceStart | ServiceNative.ServiceQueryStatus, svc =>
        {
            if (!ServiceNative.StartServiceW(svc, 0, 0))
            {
                var error = Marshal.GetLastPInvokeError();
                if (error != ServiceNative.ErrorServiceAlreadyRunning)
                {
                    return MapError(error);
                }
            }

            return WaitFor(svc, ServiceRunState.Running, timeout);
        });

    public ServiceOpResult StopService(string name, TimeSpan timeout) =>
        WithService(name, ServiceNative.ServiceStop | ServiceNative.ServiceQueryStatus, svc =>
        {
            Span<byte> status = stackalloc byte[ServiceNative.ServiceStatusSize];
            if (!ServiceNative.ControlService(svc, ServiceNative.ServiceControlStop, ref MemoryMarshal.GetReference(status)))
            {
                var error = Marshal.GetLastPInvokeError();

                // 1061: الخدمة في طور الإيقاف أصلاً (StopPending) — ننتظر التوقف بدل اعتباره فشلاً.
                if (error is not (ServiceNative.ErrorServiceNotActive or ServiceNative.ErrorServiceCannotAcceptCtrl))
                {
                    return MapError(error);
                }
            }

            return WaitFor(svc, ServiceRunState.Stopped, timeout);
        });

    private static ServiceOpResult WithService(string name, uint access, Func<ServiceHandle, ServiceOpResult> action)
    {
        if (!RepairServices.IsAllowed(name))
        {
            return ServiceOpResult.Failed;
        }

        using var scm = ServiceNative.OpenScm(ServiceNative.ScManagerConnect);
        if (scm.IsInvalid)
        {
            return MapError(Marshal.GetLastPInvokeError());
        }

        using var svc = ServiceNative.OpenService(scm, name, access);
        return svc.IsInvalid ? MapError(Marshal.GetLastPInvokeError()) : action(svc);
    }

    /// <summary>
    /// ينتظر الحالة المطلوبة بساعة رتيبة (لا تتأثر بتغيير ساعة النظام أثناء مزامنة الوقت).
    /// إن عادت الخدمة إلى «متوقفة» أثناء انتظار التشغيل فقد فشل بدؤها: نخرج فوراً.
    /// </summary>
    private static ServiceOpResult WaitFor(ServiceHandle svc, ServiceRunState target, TimeSpan timeout)
    {
        var started = Environment.TickCount64;
        var sawPending = false;
        while (true)
        {
            var state = ServiceNative.QueryState(svc);
            if (state == target)
            {
                return ServiceOpResult.Ok;
            }

            if (target == ServiceRunState.Running)
            {
                sawPending |= state == ServiceRunState.StartPending;
                if (sawPending && state == ServiceRunState.Stopped)
                {
                    return ServiceOpResult.Failed;
                }
            }

            if (Environment.TickCount64 - started >= (long)timeout.TotalMilliseconds)
            {
                return ServiceOpResult.Timeout;
            }

            Thread.Sleep(PollInterval);
        }
    }

    private static ServiceOpResult MapError(int error) => error switch
    {
        ServiceNative.ErrorServiceDoesNotExist => ServiceOpResult.NotFound,
        ServiceNative.ErrorAccessDenied => ServiceOpResult.AccessDenied,
        ServiceNative.ErrorDependentServicesRunning => ServiceOpResult.DependentServicesRunning,
        _ => ServiceOpResult.Failed,
    };
}

/// <summary>مقبض خدمة أو مدير خدمات يُغلق تلقائياً.</summary>
internal sealed class ServiceHandle : SafeHandle
{
    public ServiceHandle()
        : base(IntPtr.Zero, ownsHandle: true)
    {
    }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle() => ServiceNative.CloseServiceHandle(handle);
}

internal static partial class ServiceNative
{
    internal const uint ScManagerConnect = 0x0001;
    internal const uint ServiceQueryConfig = 0x0001;
    internal const uint ServiceChangeConfig = 0x0002;
    internal const uint ServiceQueryStatus = 0x0004;
    internal const uint ServiceStart = 0x0010;
    internal const uint ServiceStop = 0x0020;
    internal const uint ServiceNoChange = 0xFFFFFFFF;
    internal const uint ServiceControlStop = 0x00000001;
    internal const int ServiceStatusSize = 28;
    internal const int ServiceStatusProcessSize = 36;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorInsufficientBuffer = 122;
    internal const int ErrorDependentServicesRunning = 1051;
    internal const int ErrorServiceAlreadyRunning = 1056;
    internal const int ErrorServiceDoesNotExist = 1060;
    internal const int ErrorServiceNotActive = 1062;
    internal const int ErrorServiceCannotAcceptCtrl = 1061;
    private const int ScStatusProcessInfo = 0;
    private const int MaxConfigBuffer = 64 * 1024;

    internal static ServiceHandle OpenScm(uint access) => OpenSCManagerW(null, null, access);

    internal static ServiceHandle OpenService(ServiceHandle scm, string name, uint access) => OpenServiceW(scm, name, access);

    /// <summary>dwStartType هو الحقل الثاني (إزاحة 4) في QUERY_SERVICE_CONFIGW.</summary>
    internal static ServiceStartType? QueryStartType(ServiceHandle svc)
    {
        _ = QueryServiceConfigW(svc, ref Unsafe.NullRef<byte>(), 0, out var needed);
        if (Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer || needed < 8 || needed > MaxConfigBuffer)
        {
            return null;
        }

        var buffer = new byte[needed];
        if (!QueryServiceConfigW(svc, ref buffer[0], needed, out _))
        {
            return null;
        }

        var start = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(4, 4));
        return start <= (uint)ServiceStartType.Disabled ? (ServiceStartType)start : null;
    }

    /// <summary>dwCurrentState هو الحقل الثاني (إزاحة 4) في SERVICE_STATUS_PROCESS.</summary>
    internal static ServiceRunState? QueryState(ServiceHandle svc)
    {
        Span<byte> buffer = stackalloc byte[ServiceStatusProcessSize];
        if (!QueryServiceStatusEx(svc, ScStatusProcessInfo, ref MemoryMarshal.GetReference(buffer), ServiceStatusProcessSize, out _))
        {
            return null;
        }

        var state = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(4, 4));
        return state is >= 1 and <= 7 ? (ServiceRunState)state : ServiceRunState.Unknown;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceHandle OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceHandle OpenServiceW(ServiceHandle scm, string serviceName, uint desiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseServiceHandle(IntPtr handle);

    [LibraryImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceConfigW(ServiceHandle svc, ref byte buffer, int bufferSize, out int bytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatusEx(ServiceHandle svc, int infoLevel, ref byte buffer, int bufferSize, out int bytesNeeded);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ChangeServiceConfigW(
        ServiceHandle svc,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);

    [LibraryImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool StartServiceW(ServiceHandle svc, uint argCount, IntPtr argVectors);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ControlService(ServiceHandle svc, uint control, ref byte status);
}
