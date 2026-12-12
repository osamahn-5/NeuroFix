using System.Text;
using Microsoft.Win32.SafeHandles;
using NeuroFix.Core.Execution;

namespace NeuroFix.Elevated;

/// <summary>
/// قراءة الطلب وكتابة الرد بحذر: المجلد يملكه المستخدم العادي، فقد يضع فيه برنامج خبيث
/// روابط رمزية أو junction ليوجّه كتابة المساعد (بصلاحيات مدير) إلى ملفات النظام.
/// </summary>
internal static class IpcFiles
{
    internal static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// فحص أولي بالمسار: صحيح فقط إذا كان <paramref name="ipcRoot"/> موجوداً داخل <paramref name="trustedBase"/>،
    /// ولا يوجد أي رابط (reparse point) في المجلدات بينهما (بما فيها الجذر نفسه).
    /// تنبيه: هذا الفحص وحده عرضة للتبديل بعده (TOCTOU)؛ الحماية الفعلية في <see cref="IpcDirectory"/>.
    /// </summary>
    public static bool RootIsSafe(string ipcRoot, string trustedBase)
    {
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ipcRoot));
            var baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trustedBase));
            if (!root.StartsWith(baseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var current = new DirectoryInfo(root);
            while (!string.Equals(Path.TrimEndingDirectorySeparator(current.FullName), baseDir, StringComparison.OrdinalIgnoreCase))
            {
                if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return false;
                }

                current = current.Parent;
                if (current is null)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}

/// <summary>
/// مجلد التبادل مفتوحاً بمقبض واحد طوال عمل المساعد (إصلاح ثغرة TOCTOU):
/// <list type="bullet">
/// <item>يُفتح المجلد دون اتباع الروابط، ويُرفض إن كان رابطاً أو لم يكن مساره الحقيقي هو المتوقع تماماً.</item>
/// <item>المقبض لا يشارك صلاحية الحذف، فلا يمكن إعادة تسمية المجلد أو حذفه واستبداله برابط أثناء العمل.</item>
/// <item>كل ملف يُفتح/يُنشأ «نسبةً إلى المقبض» (NtCreateFile مع RootDirectory)، لا بالمسار النصي؛
/// فحتى لو تغيّر ما يشير إليه المسار، تبقى العمليات داخل المجلد الذي فحصناه نفسه.</item>
/// </list>
/// </summary>
internal sealed class IpcDirectory : IDisposable
{
    private readonly SafeFileHandle _handle;

    private IpcDirectory(SafeFileHandle handle, string finalPath)
    {
        _handle = handle;
        FinalPath = finalPath;
    }

    /// <summary>المسار الحقيقي للمجلد كما يراه النظام (<c>\\?\C:\...</c>).</summary>
    public string FinalPath { get; }

    /// <summary>
    /// يفتح <paramref name="ipcRoot"/> بأمان أو يعيد null. الشروط: داخل <paramref name="trustedBase"/>،
    /// لا روابط بينهما، مجلد حقيقي، ومساره الحقيقي = المسار الحقيقي للأساس + الجزء النسبي حرفياً.
    /// </summary>
    public static IpcDirectory? TryOpen(string ipcRoot, string trustedBase)
    {
        if (!OperatingSystem.IsWindows() || !IpcFiles.RootIsSafe(ipcRoot, trustedBase))
        {
            return null;
        }

        string root;
        string baseDir;
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ipcRoot));
            baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trustedBase));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var relative = root[baseDir.Length..];

        // الأساس (%LOCALAPPDATA%) قد يكون منقولاً شرعياً؛ نأخذ مساره الحقيقي ونقارن به.
        string? baseFinal;
        using (var baseHandle = NativeMethods.CreateFile(
                   baseDir,
                   NativeMethods.FileReadAttributes,
                   NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
                   IntPtr.Zero,
                   NativeMethods.OpenExisting,
                   NativeMethods.FileFlagBackupSemantics,
                   IntPtr.Zero))
        {
            baseFinal = baseHandle.IsInvalid ? null : NativeMethods.TryGetFinalPath(baseHandle);
        }

        if (baseFinal is null)
        {
            return null;
        }

        // بلا FILE_SHARE_DELETE: يمنع إعادة تسمية/حذف المجلد ما دام المقبض مفتوحاً.
        var handle = NativeMethods.CreateFile(
            root,
            NativeMethods.FileListDirectory | NativeMethods.FileAddFile | NativeMethods.FileTraverse
                | NativeMethods.FileReadAttributes | NativeMethods.Synchronize,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            NativeMethods.FileFlagBackupSemantics | NativeMethods.FileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid
            || !NativeMethods.GetFileInformationByHandle(handle, out var info)
            || (info.FileAttributes & NativeMethods.FileAttributeDirectory) == 0
            || (info.FileAttributes & NativeMethods.FileAttributeReparsePoint) != 0)
        {
            handle.Dispose();
            return null;
        }

        var final = NativeMethods.TryGetFinalPath(handle);
        var expected = Path.TrimEndingDirectorySeparator(baseFinal) + relative;
        if (final is null || !string.Equals(final, expected, StringComparison.OrdinalIgnoreCase))
        {
            handle.Dispose();
            return null;
        }

        return new IpcDirectory(handle, final);
    }

    /// <summary>
    /// يقرأ الطلب (≤ 64KB، UTF-8 صالح، ملف عادي بلا روابط ولا أسماء متعددة) نسبةً إلى مقبض المجلد.
    /// عند الفشل يعيد null ومفتاح الرفض.
    /// </summary>
    public string? TryReadRequest(string fileName, out string? errorKey)
    {
        if (!IpcPaths.IsSimpleFileName(fileName))
        {
            errorKey = ElevatedErrorKeys.BadPath;
            return null;
        }

        try
        {
            using var file = NativeMethods.OpenRelative(
                _handle,
                fileName,
                NativeMethods.GenericRead,
                NativeMethods.FileShareRead,
                NativeMethods.FileOpen,
                0);

            if (file.IsInvalid
                || !NativeMethods.GetFileInformationByHandle(file, out var info)
                || (info.FileAttributes & (NativeMethods.FileAttributeReparsePoint | NativeMethods.FileAttributeDirectory | NativeMethods.FileAttributeDevice)) != 0
                || info.NumberOfLinks != 1)
            {
                errorKey = ElevatedErrorKeys.BadPath;
                return null;
            }

            var length = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
            if (length > ElevationEnvelope.MaxBytes)
            {
                errorKey = ElevatedErrorKeys.TooLarge;
                return null;
            }

            // الحجم قد يتغير بين الفحص والقراءة: نقرأ حتى الحد + 1 فقط.
            var buffer = new byte[ElevationEnvelope.MaxBytes + 1];
            int total;
            using (var stream = new FileStream(file, FileAccess.Read, 1, isAsync: false))
            {
                total = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            }

            if (total > ElevationEnvelope.MaxBytes)
            {
                errorKey = ElevatedErrorKeys.TooLarge;
                return null;
            }

            errorKey = null;
            return IpcFiles.StrictUtf8.GetString(buffer, 0, total);
        }
        catch (DecoderFallbackException)
        {
            errorKey = ElevatedErrorKeys.BadRequest;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
        {
            errorKey = ElevatedErrorKeys.BadPath;
            return null;
        }
    }

    /// <summary>
    /// يكتب الرد في ملف جديد فقط (FILE_CREATE نسبةً إلى مقبض المجلد): إن وُجد أي شيء بنفس الاسم
    /// — ومنه رابط رمزي — تفشل الكتابة ولا يُتبع الرابط.
    /// </summary>
    public bool TryWriteResponse(string fileName, string json)
    {
        if (!IpcPaths.IsSimpleFileName(fileName))
        {
            return false;
        }

        try
        {
            var bytes = IpcFiles.StrictUtf8.GetBytes(json);
            using var file = NativeMethods.OpenRelative(
                _handle,
                fileName,
                NativeMethods.GenericWrite | NativeMethods.FileReadAttributes,
                0,
                NativeMethods.FileCreate,
                NativeMethods.FileWriteThrough);

            if (file.IsInvalid)
            {
                return false;
            }

            using var stream = new FileStream(file, FileAccess.Write, 1, isAsync: false);
            stream.Write(bytes);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or EncoderFallbackException or OverflowException)
        {
            return false;
        }
    }

    public void Dispose() => _handle.Dispose();
}
