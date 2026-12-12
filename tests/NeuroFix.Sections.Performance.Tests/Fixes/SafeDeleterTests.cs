using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Sections.Performance.Tests.Fixes;

public sealed class SafeDeleterTests
{
    private static readonly SafeDeleter Deleter = new(TimeProvider.System);

    [Fact]
    public async Task Deletes_only_old_files_inside_root()
    {
        using var outside = new TempDir();
        using var temp = new TempDir();
        var root = temp.Sub("root");
        var oldFile = TempDir.WriteFile(root, "old.tmp", 100, old: true);
        var newFile = TempDir.WriteFile(root, "new.tmp", 10, old: false);
        var nested = Directory.CreateDirectory(Path.Combine(root, "a", "b")).FullName;
        var oldNested = TempDir.WriteFile(nested, "old2.tmp", 50, old: true);
        var sibling = TempDir.WriteFile(outside.Path, "sibling.tmp", 10, old: true);

        var brick = new TempCleanBrick(
            "test.clean",
            requiresAdmin: false,
            new Dictionary<string, string> { ["user"] = root },
            Deleter,
            TimeProvider.System);

        var outcome = await brick.ApplyAsync(new Dictionary<string, string> { ["scope"] = "user" }, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.False(File.Exists(oldFile));
        Assert.False(File.Exists(oldNested));
        Assert.True(File.Exists(newFile));
        Assert.True(File.Exists(sibling));
        Assert.NotNull(outcome.Details);
        Assert.Equal("2", outcome.Details["deletedFiles"]);
        Assert.Equal("150", outcome.Details["freedBytes"]);
        Assert.Equal("0", outcome.Details["skipped"]);
    }

    [Fact]
    public void Never_follows_junction_outside_root()
    {
        using var outside = new TempDir();
        using var temp = new TempDir();
        var root = temp.Sub("root");
        var victim = TempDir.WriteFile(outside.Path, "victim.txt", 10, old: true);
        var victimDir = outside.Sub("Users");
        var victimNested = TempDir.WriteFile(victimDir, "profile.dat", 10, old: true);

        try
        {
            // رابط مجلد داخل الجذر يشير إلى خارجه (مثل junction إلى C:\Users)، ورابط ملف كذلك.
            Directory.CreateSymbolicLink(Path.Combine(root, "link-dir"), victimDir);
            File.CreateSymbolicLink(Path.Combine(root, "link-file.txt"), victim);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // تخطٍّ موثّق: إنشاء الروابط الرمزية يحتاج صلاحية مدير أو «وضع المطوّر».
            // على CI (windows-latest) العملية مدير، فيعمل الاختبار فعلاً هناك.
            return;
        }

        var result = Deleter.DeleteOldFiles(root, CancellationToken.None);

        Assert.True(File.Exists(victim));
        Assert.True(File.Exists(victimNested));
        Assert.True(Directory.Exists(victimDir));
        Assert.Equal(0, result.DeletedFiles);
        Assert.Equal(2, result.Skipped);
    }

    [Fact]
    public void Root_that_is_a_link_is_refused()
    {
        using var outside = new TempDir();
        using var temp = new TempDir();
        var victim = TempDir.WriteFile(outside.Path, "victim.txt", 10, old: true);
        var linkRoot = Path.Combine(temp.Path, "root-link");
        try
        {
            Directory.CreateSymbolicLink(linkRoot, outside.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // نفس التخطي الموثّق أعلاه.
        }

        var result = Deleter.DeleteOldFiles(linkRoot, CancellationToken.None);

        Assert.Equal(DeleteResult.Empty, result);
        Assert.True(File.Exists(victim));
    }

    [Fact]
    public void Locked_file_skipped_silently()
    {
        using var temp = new TempDir();
        var root = temp.Sub("root");
        var locked = TempDir.WriteFile(root, "locked.tmp", 10, old: true);
        var free = TempDir.WriteFile(root, "free.tmp", 10, old: true);

        DeleteResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = Deleter.DeleteOldFiles(root, CancellationToken.None);
        }

        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(free));
        Assert.Equal(1, result.DeletedFiles);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void Root_folder_never_deleted()
    {
        using var temp = new TempDir();
        var root = temp.Sub("root");
        var emptyOldDir = temp.Sub(Path.Combine("root", "emptyOld"));
        TempDir.WriteFile(root, "old.tmp", 10, old: true);
        Directory.SetCreationTimeUtc(root, DateTime.UtcNow.AddDays(-10));
        Directory.SetLastWriteTimeUtc(root, DateTime.UtcNow.AddDays(-10));

        Deleter.DeleteOldFiles(root, CancellationToken.None);
        Deleter.DeleteOldFiles(root + Path.DirectorySeparatorChar, CancellationToken.None);

        Assert.True(Directory.Exists(root));
        Assert.True(Directory.Exists(emptyOldDir)); // المجلدات لا تُحذف أبداً، الملفات فقط.
    }

    [Fact]
    public void Missing_or_relative_or_drive_root_does_nothing()
    {
        Assert.Equal(DeleteResult.Empty, Deleter.DeleteOldFiles(Path.Combine(Path.GetTempPath(), "nf-missing-" + Guid.NewGuid().ToString("N")), CancellationToken.None));
        Assert.Equal(DeleteResult.Empty, Deleter.DeleteOldFiles("relative\\temp", CancellationToken.None));
        Assert.Equal(DeleteResult.Empty, Deleter.DeleteOldFiles(Path.GetPathRoot(Path.GetTempPath())!, CancellationToken.None));
    }

    [Fact]
    public void Minimum_age_below_one_hour_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SafeDeleter(TimeProvider.System, TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public async Task Invalid_scope_is_rejected_and_nothing_deleted()
    {
        using var temp = new TempDir();
        var root = temp.Sub("root");
        var oldFile = TempDir.WriteFile(root, "old.tmp", 10, old: true);
        var brick = new TempCleanBrick(
            "test.clean",
            requiresAdmin: false,
            new Dictionary<string, string> { ["user"] = root },
            Deleter,
            TimeProvider.System);

        var outcome = await brick.ApplyAsync(new Dictionary<string, string> { ["scope"] = @"..\..\Windows" }, CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal(FixErrorKeys.ParamNotAllowed, outcome.MessageKey);
        Assert.True(File.Exists(oldFile));
    }

    [Fact]
    public async Task Clean_rollback_reports_not_reversible()
    {
        var brick = PerformanceFixCatalog.CreateUserBricks().Single(b => b.Id == PerformanceBrickIds.CleanTemp);
        var snapshot = await brick.CaptureAsync(new Dictionary<string, string> { ["scope"] = "user" }, CancellationToken.None);

        var outcome = await brick.RollbackAsync(snapshot, CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal(ExecutionKeys.NotReversible, outcome.MessageKey);
    }
}
