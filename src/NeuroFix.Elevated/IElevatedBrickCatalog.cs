using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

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
/// الكتالوج الفعلي في هذه المرحلة: فارغ، فكل خطة تُرفض (plan.unknown_brick).
/// تُربط لبنات Task 5 التي تتطلب صلاحيات مدير هنا في Task 7.
/// </summary>
public sealed class ElevatedBrickCatalog : IElevatedBrickCatalog
{
    public IFixRegistry CreateRegistry() => new FixRegistry([]);
}
