using System.Text;
using NeuroFix.Core.Execution;

namespace NeuroFix.Elevated;

/// <summary>
/// قراءة الطلب وكتابة الرد بحذر: المجلد يملكه المستخدم العادي، فقد يضع فيه برنامج خبيث
/// روابط رمزية أو junction ليوجّه كتابة المساعد (بصلاحيات مدير) إلى ملفات النظام.
/// </summary>
internal static class IpcFiles
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// صحيح فقط إذا كان <paramref name="ipcRoot"/> موجوداً داخل <paramref name="trustedBase"/>،
    /// ولا يوجد أي رابط (reparse point) في المجلدات بينهما (بما فيها الجذر نفسه).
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

    /// <summary>يقرأ الطلب (≤ 64KB، UTF-8 صالح، ليس رابطاً). عند الفشل يعيد <c>null</c> ومفتاح الرفض.</summary>
    public static string? TryReadRequest(string path, out string? errorKey)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists
                || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
            {
                errorKey = ElevatedErrorKeys.BadPath;
                return null;
            }

            if (info.Length > ElevationEnvelope.MaxBytes)
            {
                errorKey = ElevatedErrorKeys.TooLarge;
                return null;
            }

            // الحجم قد يتغير بين الفحص والقراءة: نقرأ حتى الحد + 1 فقط.
            var buffer = new byte[ElevationEnvelope.MaxBytes + 1];
            int total;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None))
            {
                total = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            }

            if (total > ElevationEnvelope.MaxBytes)
            {
                errorKey = ElevatedErrorKeys.TooLarge;
                return null;
            }

            errorKey = null;
            return StrictUtf8.GetString(buffer, 0, total);
        }
        catch (DecoderFallbackException)
        {
            errorKey = ElevatedErrorKeys.BadRequest;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            errorKey = ElevatedErrorKeys.BadPath;
            return null;
        }
    }

    /// <summary>
    /// يكتب الرد في ملف جديد فقط (<see cref="FileMode.CreateNew"/>): إن وُجد أي شيء بنفس الاسم
    /// — ومنه رابط رمزي — تفشل الكتابة ولا يُتبع الرابط.
    /// </summary>
    public static bool TryWriteResponse(string path, string json)
    {
        try
        {
            var bytes = StrictUtf8.GetBytes(json);
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough);
            stream.Write(bytes);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or EncoderFallbackException)
        {
            return false;
        }
    }
}
