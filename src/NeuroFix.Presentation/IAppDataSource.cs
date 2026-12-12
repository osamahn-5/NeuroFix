namespace NeuroFix.Presentation;

/// <summary>
/// مصدر بيانات الواجهة. الواجهة لا تعرف المحرك: تقرأ نماذج عرض فقط.
/// </summary>
public interface IAppDataSource
{
    Task<HomeModel> GetHomeAsync(CancellationToken ct);

    Task<PerformanceModel> GetPerformanceAsync(CancellationToken ct);

    Task<PlanModel> GetProposedPlanAsync(CancellationToken ct);

    Task<ResultModel> ExecuteProposedPlanAsync(bool dryRun, CancellationToken ct);

    /// <param name="filterKey">all أو ok أو rolled_back أو rejected.</param>
    /// <param name="ct">إلغاء العملية.</param>
    Task<IReadOnlyList<LogRowModel>> GetLogAsync(string filterKey, CancellationToken ct);
}
