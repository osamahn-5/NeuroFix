namespace NeuroFix.Core.Knowledge;

/// <summary>
/// الحزمة المضمّنة داخل التطبيق (<c>baseline.pack.json</c>). موثوقة بلا توقيع منفصل لأنها جزء من التطبيق نفسه،
/// وهي الحد الأدنى الذي يرجع إليه <see cref="KnowledgeStore"/> عند أي فشل.
/// </summary>
public static class BaselinePack
{
    public const string ResourceName = "baseline.pack.json";

    private static readonly Lazy<KnowledgePack> Cached = new(LoadCore);

    /// <summary>يعيد الحزمة المضمّنة. يرمي فقط إذا كان البناء نفسه معطوباً (تمنعه الاختبارات).</summary>
    public static KnowledgePack Load() => Cached.Value;

    private static KnowledgePack LoadCore()
    {
        using var stream = typeof(BaselinePack).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("الحزمة المضمّنة غير موجودة في التجميع.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);

        var reason = PackParser.TryParse(ms.ToArray(), out var pack);
        return reason == PackRejectReason.None && pack is not null
            ? pack
            : throw new InvalidOperationException("الحزمة المضمّنة معطوبة: " + reason);
    }
}
