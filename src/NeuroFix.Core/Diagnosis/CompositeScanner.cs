using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Diagnosis;

/// <summary>
/// يجمع فاحصات عدة أقسام في فاحص واحد للمحرك والمختبر. فشل فاحص واحد لا يُسقط البقية:
/// أدلته تُهمل فقط (فحص ناقص أصدق من لا فحص). الإلغاء يُحترم ويُعاد رميه.
/// </summary>
public sealed class CompositeScanner : IScanner
{
    private readonly List<IScanner> _scanners;

    public CompositeScanner(IEnumerable<IScanner> scanners, SectionId section = SectionId.Performance)
    {
        ArgumentNullException.ThrowIfNull(scanners);
        _scanners = scanners.ToList();
        if (_scanners.Count == 0 || _scanners.Any(s => s is null))
        {
            throw new ArgumentException("At least one non-null scanner is required.", nameof(scanners));
        }

        Section = section;
    }

    public SectionId Section { get; }

    /// <summary>عدد الفاحصات التي فشلت في آخر فحص (للسجل والاختبارات).</summary>
    public int LastFailedCount { get; private set; }

    public async Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct)
    {
        var tasks = _scanners.Select(s => RunOneAsync(s, depth, ct)).ToList();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        LastFailedCount = results.Count(r => r is null);
        return results.Where(r => r is not null).SelectMany(r => r!).ToList();
    }

    private static async Task<IReadOnlyList<Evidence>?> RunOneAsync(IScanner scanner, ScanDepth depth, CancellationToken ct)
    {
        try
        {
            return await scanner.ScanAsync(depth, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // فاحص قسم معطوب لا يجب أن يُسقط فحص الأقسام الأخرى.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
