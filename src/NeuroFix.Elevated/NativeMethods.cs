using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NeuroFix.Elevated;

/// <summary>
/// استدعاءات ويندوز التي يحتاجها المساعد ليفتح ملفات التبادل «نسبةً إلى مقبض المجلد» لا بالمسار:
/// بهذا لا يستطيع برنامج خبيث يبدّل المجلد (أو أحد آبائه) برابط junction أثناء العمل أن يوجّه
/// قراءة المساعد أو كتابته (بصلاحيات مدير) إلى مكان آخر.
/// </summary>
internal static unsafe partial class NativeMethods
{
    internal const uint GenericRead = 0x80000000;
    internal const uint GenericWrite = 0x40000000;
    internal const uint Synchronize = 0x00100000;
    internal const uint FileListDirectory = 0x0001;
    internal const uint FileAddFile = 0x0002;
    internal const uint FileTraverse = 0x0020;
    internal const uint FileReadAttributes = 0x0080;

    internal const uint FileShareRead = 0x1;
    internal const uint FileShareWrite = 0x2;

    internal const uint OpenExisting = 3;
    internal const uint FileFlagBackupSemantics = 0x02000000;
    internal const uint FileFlagOpenReparsePoint = 0x00200000;

    internal const uint FileAttributeNormal = 0x80;
    internal const uint FileAttributeDirectory = 0x10;
    internal const uint FileAttributeReparsePoint = 0x400;
    internal const uint FileAttributeDevice = 0x40;

    // NtCreateFile
    internal const uint FileOpen = 1;
    internal const uint FileCreate = 2;
    internal const uint FileWriteThrough = 0x00000002;
    internal const uint FileSynchronousIoNonAlert = 0x00000020;
    internal const uint FileNonDirectoryFile = 0x00000040;
    internal const uint FileOpenReparsePointOption = 0x00200000;
    internal const uint ObjCaseInsensitive = 0x00000040;

    [StructLayout(LayoutKind.Sequential)]
    internal struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public UnicodeString* ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IoStatusBlock
    {
        public IntPtr Status;
        public IntPtr Information;
    }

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

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* buffer, uint bufferLength, uint flags);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial int NtCreateFile(
        out IntPtr fileHandle,
        uint desiredAccess,
        ObjectAttributes* objectAttributes,
        out IoStatusBlock ioStatusBlock,
        IntPtr allocationSize,
        uint fileAttributes,
        uint shareAccess,
        uint createDisposition,
        uint createOptions,
        IntPtr eaBuffer,
        uint eaLength);

    /// <summary>المسار النهائي الحقيقي للمقبض (بصيغة <c>\\?\C:\...</c>) أو null.</summary>
    internal static string? TryGetFinalPath(SafeFileHandle handle)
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

            size = length + 1;
            if (size > 32_768)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// يفتح/ينشئ ملفاً باسم بسيط داخل المجلد الممثَّل بـ <paramref name="directory"/> (لا مسار، لا <c>\</c>).
    /// يعيد مقبضاً غير صالح عند أي فشل.
    /// </summary>
    internal static SafeFileHandle OpenRelative(
        SafeFileHandle directory,
        string fileName,
        uint desiredAccess,
        uint shareAccess,
        uint createDisposition,
        uint createOptions)
    {
        var added = false;
        try
        {
            directory.DangerousAddRef(ref added);
            fixed (char* name = fileName)
            {
                var unicode = new UnicodeString
                {
                    Length = checked((ushort)(fileName.Length * sizeof(char))),
                    MaximumLength = checked((ushort)(fileName.Length * sizeof(char))),
                    Buffer = name,
                };
                var attributes = new ObjectAttributes
                {
                    Length = sizeof(ObjectAttributes),
                    RootDirectory = directory.DangerousGetHandle(),
                    ObjectName = &unicode,
                    Attributes = ObjCaseInsensitive,
                    SecurityDescriptor = IntPtr.Zero,
                    SecurityQualityOfService = IntPtr.Zero,
                };

                var status = NtCreateFile(
                    out var handle,
                    desiredAccess | Synchronize,
                    &attributes,
                    out _,
                    IntPtr.Zero,
                    FileAttributeNormal,
                    shareAccess,
                    createDisposition,
                    createOptions | FileSynchronousIoNonAlert | FileNonDirectoryFile | FileOpenReparsePointOption,
                    IntPtr.Zero,
                    0);

                // NTSTATUS سالب = خطأ.
                return status < 0 || handle == IntPtr.Zero
                    ? new SafeFileHandle(IntPtr.Zero, ownsHandle: false)
                    : new SafeFileHandle(handle, ownsHandle: true);
            }
        }
        finally
        {
            if (added)
            {
                directory.DangerousRelease();
            }
        }
    }
}
