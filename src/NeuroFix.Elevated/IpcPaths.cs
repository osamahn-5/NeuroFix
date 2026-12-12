namespace NeuroFix.Elevated;

/// <summary>
/// قواعد مسارات ملفات الطلب والرد: يجب أن يكون الملف مباشرةً داخل مجلد
/// <c>%LOCALAPPDATA%\NeuroFix\ipc\</c> بعد توحيد المسار (<see cref="Path.GetFullPath(string)"/>).
/// أي شك = رفض.
/// </summary>
public static class IpcPaths
{
    /// <summary>المجلد الافتراضي لتبادل الرسائل مع التطبيق.</summary>
    public static string DefaultRoot() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            "NeuroFix",
            "ipc");

    /// <summary>
    /// صحيح فقط إذا كان <paramref name="path"/> ملفاً مباشراً داخل <paramref name="ipcRoot"/>
    /// (لا مجلدات فرعية، لا <c>..</c>، لا مسارات أجهزة، لا تدفقات بيانات بديلة).
    /// </summary>
    public static bool IsAllowed(string path, string ipcRoot)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(ipcRoot))
        {
            return false;
        }

        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(ipcRoot)
            || IsDeviceOrUncPath(path) || IsDeviceOrUncPath(ipcRoot))
        {
            return false;
        }

        string fullPath;
        string fullRoot;
        try
        {
            fullPath = Path.GetFullPath(path);
            fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ipcRoot));
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }

        // الجذر نفسه لا يجوز أن يكون جذر قرص (مثل C:\).
        if (Path.GetPathRoot(fullRoot) is not { } driveRoot
            || string.Equals(Path.TrimEndingDirectorySeparator(driveRoot), fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Path.EndsInDirectorySeparator(fullPath))
        {
            return false;
        }

        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(fileName) || fileName.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        // «:» مسموحة فقط بعد حرف القرص (منع تدفقات NTFS البديلة مثل file.json:stream).
        if (fullPath.IndexOf(':', 2) >= 0)
        {
            return false;
        }

        var parent = Path.GetDirectoryName(fullPath);
        return parent is not null && string.Equals(parent, fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// اسم ملف بسيط فقط (يُفتح نسبةً إلى مقبض المجلد): لا فواصل مسار، لا «:»، لا «..»، أحرف ASCII آمنة فقط.
    /// </summary>
    public static bool IsSimpleFileName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName) || fileName.Length > 64
            || fileName is "." or ".." || fileName.EndsWith('.') || fileName.EndsWith(' '))
        {
            return false;
        }

        foreach (var c in fileName)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// اسما ملفي الطلب والرد يجب أن يكونا بالضبط <c>&lt;guid&gt;.req.json</c> و<c>&lt;guid&gt;.resp.json</c>
    /// بنفس الـ Guid (32 حرفاً ست عشرياً صغيراً) — هكذا يكتب التطبيق، وأي اسم آخر (مثل <c>evil.dll</c>) يُرفض.
    /// </summary>
    public static bool IsMatchingPair(string requestFileName, string responseFileName)
    {
        const string ReqSuffix = ".req.json";
        const string RespSuffix = ".resp.json";
        if (requestFileName is null || responseFileName is null
            || !requestFileName.EndsWith(ReqSuffix, StringComparison.Ordinal)
            || !responseFileName.EndsWith(RespSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var id = requestFileName[..^ReqSuffix.Length];
        return IsLowerHexGuid(id)
            && string.Equals(id, responseFileName[..^RespSuffix.Length], StringComparison.Ordinal);
    }

    private static bool IsLowerHexGuid(string id)
    {
        if (id.Length != 32)
        {
            return false;
        }

        foreach (var c in id)
        {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDeviceOrUncPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
}
