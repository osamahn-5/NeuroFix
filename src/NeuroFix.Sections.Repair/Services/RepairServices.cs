using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Repair.Services;

/// <summary>نوع تشغيل الخدمة كما يعرّفه ويندوز.</summary>
public enum ServiceStartType
{
    Boot = 0,
    System = 1,
    Automatic = 2,
    Manual = 3,
    Disabled = 4,
}

/// <summary>حالة الخدمة الحالية.</summary>
public enum ServiceRunState
{
    Unknown = 0,
    Stopped = 1,
    StartPending = 2,
    StopPending = 3,
    Running = 4,
    ContinuePending = 5,
    PausePending = 6,
    Paused = 7,
}

/// <summary>خدمة من القائمة المغلقة مع نوع تشغيلها الافتراضي في ويندوز.</summary>
public sealed record RepairService(string Name, ServiceStartType DefaultStartType);

/// <summary>مجموعة خدمات تخدم ميزة واحدة (الطباعة، الصوت...).</summary>
public sealed record RepairServiceGroup(string Id, SectionId Section, IReadOnlyList<RepairService> Services, bool DiagnoseOnly = false);

/// <summary>
/// القائمة المغلقة الوحيدة للخدمات التي يسمح نورو فيكس بتعديلها. لا يُقبل أي اسم خدمة من وصفة
/// أو حزمة أو مستخدم: المعامل الوحيد هو معرّف مجموعة من هذه القائمة.
/// الأنواع الافتراضية من إعدادات ويندوز 10/11 للمستخدم المنزلي.
/// </summary>
public static class RepairServices
{
    public const string Print = "print";
    public const string Audio = "audio";
    public const string Update = "update";
    public const string Time = "time";
    public const string Installer = "installer";
    public const string Bluetooth = "bluetooth";

    public static IReadOnlyList<RepairServiceGroup> Groups { get; } =
    [
        new(Print, SectionId.Hardware, [new("Spooler", ServiceStartType.Automatic)]),

        // ترتيب مهم: Audiosrv يعتمد على AudioEndpointBuilder.
        new(Audio, SectionId.Hardware,
        [
            new("AudioEndpointBuilder", ServiceStartType.Automatic),
            new("Audiosrv", ServiceStartType.Automatic),
        ]),
        new(Update, SectionId.Updates,
        [
            new("CryptSvc", ServiceStartType.Automatic),
            new("BITS", ServiceStartType.Manual),
            new("wuauserv", ServiceStartType.Manual),
        ]),
        new(Time, SectionId.Network, [new("W32Time", ServiceStartType.Manual)]),

        // تشخيص فقط (DiagnoseOnly): لا تقبلها لبنة الاستعادة.
        // Windows Installer: معطّلة = خطأ 1719. ثبت في المختبر أن ويندوز يمنع المدير من تغيير نوع تشغيلها (AccessDenied).
        new(Installer, SectionId.Apps, [new("msiserver", ServiceStartType.Manual)], DiagnoseOnly: true),

        // دعم البلوتوث: أجهزة المختبر بلا بلوتوث، فلا إصلاح آلي قبل اختباره.
        new(Bluetooth, SectionId.Hardware, [new("bthserv", ServiceStartType.Manual)], DiagnoseOnly: true),
    ];

    /// <summary>كل المجموعات (للفحص والقياس).</summary>
    public static IReadOnlyList<string> GroupIds { get; } = Groups.Select(g => g.Id).ToList();

    /// <summary>المجموعات التي تقبلها لبنة الاستعادة (بلا مجموعات التشخيص فقط).</summary>
    public static IReadOnlyList<string> FixableGroupIds { get; } = Groups.Where(g => !g.DiagnoseOnly).Select(g => g.Id).ToList();

    public static RepairServiceGroup? Find(string? groupId) =>
        Groups.FirstOrDefault(g => string.Equals(g.Id, groupId, StringComparison.Ordinal));

    /// <summary>هل الاسم ضمن القائمة المغلقة (مقارنة دقيقة غير حساسة لحالة الأحرف كما في ويندوز).</summary>
    public static bool IsAllowed(string? serviceName) =>
        serviceName is not null
        && Groups.SelectMany(g => g.Services).Any(s => string.Equals(s.Name, serviceName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// هل الخدمة «معطّلة وظيفياً»: معطّلة صراحة، أو متوقفة بينما نوعها الافتراضي تلقائي.
    /// الخدمات اليدوية الافتراضية (مثل wuauserv) تتوقف طبيعياً وتعمل عند الطلب، فلا تُعدّ عطلاً وهي متوقفة.
    /// </summary>
    public static bool IsDown(RepairService service, ServiceSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.StartType == ServiceStartType.Disabled)
        {
            return true;
        }

        return service.DefaultStartType == ServiceStartType.Automatic
            && snapshot.State is not (ServiceRunState.Running or ServiceRunState.StartPending);
    }
}
