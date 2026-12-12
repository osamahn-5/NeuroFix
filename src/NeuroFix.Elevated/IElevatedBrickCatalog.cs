using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Elevated;

/// <summary>
/// اللبنات المسجلة داخل المساعد فقط. المساعد لا يقبل أي سجل من خارجه:
/// كل خطة تُفحص من جديد ضد هذا السجل.
/// </summary>
public interface IElevatedBrickCatalog
{
    IFixRegistry CreateRegistry();
}

/// <summary>
/// الكتالوج الفعلي: لبنات الأداء التي تتطلب صلاحيات مدير فقط (تنظيف مؤقتات النظام، وتعطيل إقلاع HKLM).
/// أي لبنة لا تتطلب صلاحيات مدير تُستبعد هنا أيضاً (دفاع إضافي فوق فحص <see cref="ElevatedRunner"/>).
/// </summary>
public sealed class ElevatedBrickCatalog : IElevatedBrickCatalog
{
    public IFixRegistry CreateRegistry() =>
        new FixRegistry(PerformanceFixCatalog.CreateAdminBricks().Where(b => b.RequiresAdmin));
}
