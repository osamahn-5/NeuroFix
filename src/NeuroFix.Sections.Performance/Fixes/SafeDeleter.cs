using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>نتيجة تنظيف: عدد الملفات المحذوفة، والبايتات المحررة، وما تُرك عمداً (مقفل، رابط، خارج الجذر...).</summary>
public sealed record DeleteResult(int DeletedFiles, long FreedBytes, int Skipped)
{
    public static DeleteResult Empty { get; } = new(0, 0, 0);
}

/// <summary>
/// حاذف آمن للملفات القديمة داخل جذر مسموح فقط. القواعد (من الخطة):
/// <list type="bullet">
/// <item>يحذف ملفات فقط (لا مجلدات أبداً، وبالتالي لا يحذف الجذر).</item>
/// <item>الملف يجب أن يكون أقدم من <see cref="MinimumAge"/> (الافتراضي 24 ساعة).</item>
/// <item>لا يتبع الروابط: أي عنصر ReparsePoint (رابط رمزي، junction) يُتخطى، والجذر نفسه إن كان رابطاً يُرفض.</item>
/// <item>الملفات المقفلة تُتخطى بصمت.</item>
/// </list>
/// حماية من التبديل أثناء العمل (TOCTOU): كل ملف يُفتح بمقبض أولاً (بدون اتباع رابط في آخره)،
/// ثم يُحسب مساره الحقيقي من المقبض نفسه ويجب أن يقع داخل المسار الحقيقي للجذر،
/// ثم يُحذف عبر المقبض ذاته. فلو بدّل مهاجم مجلداً فرعياً بـ junction يشير لمكان آخر، يُكتشف ويُتخطى.
/// </summary>
public sealed class SafeDeleter
{
    public const int MaxDepth = 32;
    public const int MaxEntries = 500_000;

    private readonly TimeProvider _time;

    public SafeDeleter(TimeProvider time, TimeSpan? minimumAge = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        MinimumAge = minimumAge ?? TimeSpan.FromHours(24);
        if (MinimumAge < TimeSpan.FromHours(1))
        {
            // حد أدنى صارم: لا نحذف ملفات حديثة جداً قد تكون قيد الاستخدام.
            throw new ArgumentOutOfRangeException(nameof(minimumAge));
        }
    }

    public TimeSpan MinimumAge { get; }

    /// <summary>
    /// يحذف الملفات القديمة داخل <paramref name="root"/>. مجلد غير موجود أو غير متاح = نتيجة صفرية بلا خطأ.
    /// عند الإلغاء يتوقف ويعيد ما أُنجز (الحذف لا يُتراجع عنه، فالنتيجة الجزئية صادقة).
    /// </summary>
    public DeleteResult DeleteOldFiles(string root, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(root))
        {
            return DeleteResult.Empty;
        }

        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (IsDriveOrShareRoot(fullRoot) || !Directory.Exists(fullRoot))
        {
            return DeleteResult.Empty;
        }

        var rootFinal = TryGetRootFinalPath(fullRoot);
        if (rootFinal is null || IsDriveOrShareRoot(StripExtendedPrefix(rootFinal)))
        {
            return DeleteResult.Empty;
        }

        var rootPrefix = rootFinal.EndsWith('\\') ? rootFinal : rootFinal + "\\";
        var cutoff = _time.GetUtcNow().UtcDateTime - MinimumAge;

        var deleted = 0;
        long freed = 0;
        var skipped = 0;
        var visited = 0;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = 0,
        };

        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((fullRoot, 0));

        while (pending.Count > 0)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var (dir, depth) = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                if (ct.IsCancellationRequested || ++visited > MaxEntries)
                {
                    pending.Clear();
                    break;
                }

                FileAttributes attributes;
                try
                {
                    attributes = entry.Attributes;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // رابط رمزي/junction/ملف سحابي: لا نتبعه ولا نحذفه.
                    skipped++;
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (depth + 1 <= MaxDepth)
                    {
                        pending.Push((entry.FullName, depth + 1));
                    }
                    else
                    {
                        skipped++;
                    }

                    continue;
                }

                // تصفية أولية بالوقت دون فتح الملف، كي لا نزعج برنامجاً يستخدم ملفاً حديثاً.
                if (!IsOlderThan(entry, cutoff))
                {
                    continue;
                }

                switch (TryDeleteFile(entry.FullName, rootPrefix, cutoff, out var size))
                {
                    case FileDeleteStatus.Deleted:
                        deleted++;
                        freed += size;
                        break;
                    case FileDeleteStatus.Young:
                        break;
                    default:
                        skipped++;
                        break;
                }
            }
        }

        return new DeleteResult(deleted, freed, skipped);
    }

    /// <summary>
    /// يحذف الملفات المباشرة (بلا مجلدات فرعية) في <paramref name="root"/> التي يقبل <paramref name="isTarget"/> اسمها، بلا شرط عمر.
    /// الحماية نفسها كـ <see cref="DeleteOldFiles"/>: جذر حقيقي لا رابط، فتح كل ملف بمقبض دون اتباع الروابط ودون مشاركة،
    /// رفض المجلدات والروابط والروابط الصلبة، ثم التحقق من المسار الحقيقي للملف المفتوح فعلاً:
    /// أبوه المباشر هو الجذر الحقيقي واسمه الحقيقي مقبول — ثم الحذف عبر المقبض نفسه.
    /// يُستخدم لمسح طابور الطباعة (مجلد قد يكتب فيه المستخدم العادي، فلا يُوثق بأي مسار نصي).
    /// </summary>
    public static DeleteResult DeleteMatchingFiles(string root, Func<string, bool> isTarget, int maxEntries, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(isTarget);
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(root))
        {
            return DeleteResult.Empty;
        }

        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (IsDriveOrShareRoot(fullRoot) || !Directory.Exists(fullRoot))
        {
            return DeleteResult.Empty;
        }

        var rootFinal = TryGetRootFinalPath(fullRoot);
        if (rootFinal is null || IsDriveOrShareRoot(StripExtendedPrefix(rootFinal)))
        {
            return DeleteResult.Empty;
        }

        rootFinal = Path.TrimEndingDirectorySeparator(rootFinal);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.Directory | FileAttributes.ReparsePoint,
        };

        List<string> names;
        try
        {
            names = Directory.EnumerateFiles(fullRoot, "*", options).Take(maxEntries).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DeleteResult.Empty;
        }

        var deleted = 0;
        long freed = 0;
        var skipped = 0;
        foreach (var path in names)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (!isTarget(Path.GetFileName(path)))
            {
                continue;
            }

            if (TryDeleteDirectChild(path, rootFinal, isTarget, out var size))
            {
                deleted++;
                freed += size;
            }
            else
            {
                skipped++;
            }
        }

        return new DeleteResult(deleted, freed, skipped);
    }

    private static bool TryDeleteDirectChild(string path, string rootFinal, Func<string, bool> isTarget, out long size)
    {
        size = 0;
        using var handle = NativeMethods.CreateFile(
            path,
            NativeMethods.Delete | NativeMethods.FileReadAttributes,
            0,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid || !NativeMethods.GetFileInformationByHandle(handle, out var info))
        {
            return false;
        }

        if ((info.FileAttributes & (NativeMethods.FileAttributeDirectory | NativeMethods.FileAttributeReparsePoint)) != 0
            || info.NumberOfLinks != 1)
        {
            return false;
        }

        var finalPath = NativeMethods.TryGetFinalPath(handle);
        if (finalPath is null
            || !string.Equals(Path.GetDirectoryName(finalPath), rootFinal, StringComparison.OrdinalIgnoreCase)
            || !isTarget(Path.GetFileName(finalPath)))
        {
            return false;
        }

        var disposition = new NativeMethods.FileDispositionInfo { DeleteFile = 1 };
        if (!NativeMethods.SetFileInformationByHandle(
                handle,
                NativeMethods.FileDispositionInfoClass,
                ref disposition,
                (uint)Marshal.SizeOf<NativeMethods.FileDispositionInfo>()))
        {
            return false;
        }

        size = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
        return true;
    }

    private enum FileDeleteStatus
    {
        Deleted,
        Young,
        Skipped,
    }

    private static FileDeleteStatus TryDeleteFile(string path, string rootPrefix, DateTime cutoff, out long size)
    {
        size = 0;

        // ShareMode = 0: إن كان أي برنامج يفتح الملف يفشل الفتح (= ملف مقفل) فنتخطاه بصمت.
        // OpenReparsePoint: إن صار المسار رابطاً نفتح الرابط نفسه لا هدفه (ثم نتخطاه لأنه رابط).
        using var handle = NativeMethods.CreateFile(
            path,
            NativeMethods.Delete | NativeMethods.FileReadAttributes,
            0,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            return FileDeleteStatus.Skipped;
        }

        if (!NativeMethods.GetFileInformationByHandle(handle, out var info))
        {
            return FileDeleteStatus.Skipped;
        }

        if ((info.FileAttributes & (NativeMethods.FileAttributeDirectory | NativeMethods.FileAttributeReparsePoint)) != 0)
        {
            return FileDeleteStatus.Skipped;
        }

        // ملف له أكثر من اسم (hard link): نتركه تحفظاً.
        if (info.NumberOfLinks != 1)
        {
            return FileDeleteStatus.Skipped;
        }

        var created = FromFileTime(info.CreationTimeHigh, info.CreationTimeLow);
        var written = FromFileTime(info.LastWriteTimeHigh, info.LastWriteTimeLow);
        if (created is null || written is null || created.Value > cutoff || written.Value > cutoff)
        {
            return FileDeleteStatus.Young;
        }

        // التحقق الحاسم: المسار الحقيقي للملف المفتوح فعلاً يجب أن يكون داخل الجذر.
        var finalPath = NativeMethods.TryGetFinalPath(handle);
        if (finalPath is null || !finalPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return FileDeleteStatus.Skipped;
        }

        var disposition = new NativeMethods.FileDispositionInfo { DeleteFile = 1 };
        if (!NativeMethods.SetFileInformationByHandle(
                handle,
                NativeMethods.FileDispositionInfoClass,
                ref disposition,
                (uint)Marshal.SizeOf<NativeMethods.FileDispositionInfo>()))
        {
            return FileDeleteStatus.Skipped;
        }

        size = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
        return FileDeleteStatus.Deleted;
    }

    private static string? TryGetRootFinalPath(string fullRoot)
    {
        using var handle = NativeMethods.CreateFile(
            fullRoot,
            NativeMethods.FileReadAttributes,
            (uint)(FileShare.ReadWrite | FileShare.Delete),
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FileFlagBackupSemantics | NativeMethods.FileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid || !NativeMethods.GetFileInformationByHandle(handle, out var info))
        {
            return null;
        }

        // الجذر يجب أن يكون مجلداً حقيقياً، لا رابطاً.
        if ((info.FileAttributes & NativeMethods.FileAttributeDirectory) == 0
            || (info.FileAttributes & NativeMethods.FileAttributeReparsePoint) != 0)
        {
            return null;
        }

        return NativeMethods.TryGetFinalPath(handle);
    }

    private static bool IsOlderThan(FileSystemInfo entry, DateTime cutoff)
    {
        try
        {
            return entry.CreationTimeUtc <= cutoff && entry.LastWriteTimeUtc <= cutoff;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static DateTime? FromFileTime(uint high, uint low)
    {
        var value = ((long)high << 32) | low;
        if (value < 0)
        {
            return null;
        }

        try
        {
            return DateTime.FromFileTimeUtc(value);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string StripExtendedPrefix(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + path[8..];
        }

        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    // لا نقبل جذر قرص (C:\) أو جذر مشاركة شبكة كجذر تنظيف أبداً.
    private static bool IsDriveOrShareRoot(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var pathRoot = Path.GetPathRoot(trimmed);
        return string.IsNullOrEmpty(pathRoot)
            || string.Equals(Path.TrimEndingDirectorySeparator(pathRoot), trimmed, StringComparison.OrdinalIgnoreCase);
    }
}
