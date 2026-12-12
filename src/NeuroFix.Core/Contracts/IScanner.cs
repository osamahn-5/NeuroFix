namespace NeuroFix.Core.Contracts;

/// <summary>فاحص لقسم واحد؛ يقرأ فقط ولا يعدّل شيئاً.</summary>
public interface IScanner
{
    SectionId Section { get; }

    Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct);
}
