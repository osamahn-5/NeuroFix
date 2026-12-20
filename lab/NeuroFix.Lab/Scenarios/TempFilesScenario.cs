namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// أساس سيناريوهي الملفات المؤقتة: ملفان قديمان كبيران (تواريخهما قبل 96 ساعة، أقدم من حد 72 ساعة في الخطة
/// ومن حماية SafeDeleter لما هو أحدث من 24 ساعة) يجعلان المجلد ≥ 1 GiB فتعمل قاعدة <c>perf.temp_large</c>،
/// وملف حديث داخل المجلد يجب أن يبقى، وملف حارس قديم خارج المجلد المؤقت يجب أن يبقى.
/// الحجم عبر <see cref="FileStream.SetLength"/> (لا كتابة فعلية للبيانات).
/// </summary>
public abstract class TempFilesScenario : ILabScenario
{
    internal const string LabFolderName = "NeuroFixLab";
    internal const string SentinelFolderName = "NeuroFixLabSentinel";
    internal const long OldFileBytes = 600L * 1024 * 1024;

    private static readonly string[] OldFileNames = ["neurofix-lab-old-1.bin", "neurofix-lab-old-2.bin"];
    private const string RecentFileName = "neurofix-lab-recent.txt";
    private const string SentinelFileName = "neurofix-lab-sentinel.bin";

    private readonly Func<string> _tempRoot;
    private readonly Func<string> _sentinelParent;

    /// <param name="recipeId">معرّف الوصفة.</param>
    /// <param name="tempRoot">جذر المجلد المؤقت كما تراه اللبنة (يُحسب عند الحقن لا في المُنشئ).</param>
    /// <param name="sentinelParent">مجلد خارج الجذر المؤقت يوضع فيه الملف الحارس.</param>
    protected TempFilesScenario(string recipeId, Func<string> tempRoot, Func<string> sentinelParent)
    {
        RecipeId = recipeId;
        _tempRoot = tempRoot;
        _sentinelParent = sentinelParent;
    }

    public string RecipeId { get; }

    private string LabDir => Path.Combine(_tempRoot(), LabFolderName);

    private string SentinelDir => Path.Combine(_sentinelParent(), SentinelFolderName);

    public Task InjectAsync(CancellationToken ct)
    {
        var root = _tempRoot();
        var sentinelParent = _sentinelParent();
        if (string.IsNullOrEmpty(root) || !Path.IsPathFullyQualified(root) || !Directory.Exists(root)
            || string.IsNullOrEmpty(sentinelParent) || !Path.IsPathFullyQualified(sentinelParent))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        var old = DateTime.UtcNow - TimeSpan.FromHours(96);
        Directory.CreateDirectory(LabDir);
        foreach (var name in OldFileNames)
        {
            CreateFile(Path.Combine(LabDir, name), OldFileBytes, old);
        }

        File.WriteAllText(Path.Combine(LabDir, RecentFileName), "neurofix lab recent file");

        Directory.CreateDirectory(SentinelDir);
        CreateFile(Path.Combine(SentinelDir, SentinelFileName), 4096, old);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyFixedAsync(CancellationToken ct) =>
        Task.FromResult(OldFileNames.All(n => !File.Exists(Path.Combine(LabDir, n))));

    /// <summary>الحذف غير قابل للتراجع (سياسة none)؛ لا يُستدعى لهذه الوصفات، ولا تغيير متوقع.</summary>
    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) => Task.FromResult(true);

    public Task<bool> SideEffectsCleanAsync(CancellationToken ct) =>
        Task.FromResult(
            File.Exists(Path.Combine(LabDir, RecentFileName))
            && File.Exists(Path.Combine(SentinelDir, SentinelFileName)));

    public Task CleanupAsync(CancellationToken ct)
    {
        DeleteDir(LabDir);
        DeleteDir(SentinelDir);
        return Task.CompletedTask;
    }

    private static void CreateFile(string path, long bytes, DateTime timestampUtc)
    {
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(bytes);
        }

        File.SetCreationTimeUtc(path, timestampUtc);
        File.SetLastWriteTimeUtc(path, timestampUtc);
        File.SetLastAccessTimeUtc(path, timestampUtc);
    }

    private static void DeleteDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
