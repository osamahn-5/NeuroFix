using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>
/// استدعاءات ويندوز المباشرة التي تحتاجها لبنات الأداء. لا تشغيل لأي أداة نظام (powercfg/cmd)
/// ولا نصوص مبنية من مدخلات: واجهات API فقط.
/// </summary>
internal static partial class NativeMethods
{
    internal const uint Delete = 0x00010000;
    internal const uint FileReadAttributes = 0x00000080;
    internal const uint OpenExisting = 3;
    internal const uint FileFlagOpenReparsePoint = 0x00200000;
    internal const uint FileFlagBackupSemantics = 0x02000000;
    internal const uint FileAttributeDirectory = 0x00000010;
    internal const uint FileAttributeReparsePoint = 0x00000400;
    internal const int FileDispositionInfoClass = 4;
    internal const uint ErrorSuccess = 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FileDispositionInfo
    {
        public byte DeleteFile;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation info);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetFileInformationByHandle(
        SafeFileHandle file,
        int fileInformationClass,
        ref FileDispositionInfo info,
        uint bufferSize);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static unsafe partial uint GetFinalPathNameByHandle(
        SafeFileHandle file,
        char* buffer,
        uint bufferLength,
        uint flags);

    [LibraryImport("powrprof.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicy);

    [LibraryImport("powrprof.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial uint PowerSetActiveScheme(IntPtr userRootPowerKey, in Guid schemeId);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial IntPtr LocalFree(IntPtr memory);

    /// <summary>المسار النهائي الحقيقي للمقبض بعد حلّ كل الروابط (بصيغة <c>\\?\C:\...</c>)، أو null.</summary>
    internal static unsafe string? TryGetFinalPath(SafeFileHandle handle)
    {
        var size = 512u;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var buffer = new char[size];
            uint length;
            fixed (char* p = buffer)
            {
                length = GetFinalPathNameByHandle(handle, p, size, 0);
            }

            if (length == 0)
            {
                return null;
            }

            if (length < size)
            {
                return new string(buffer, 0, (int)length);
            }

            // المخزن صغير: length = الحجم المطلوب مع محرف النهاية.
            size = length + 1;
            if (size > 32_768)
            {
                return null;
            }
        }

        return null;
    }
}
