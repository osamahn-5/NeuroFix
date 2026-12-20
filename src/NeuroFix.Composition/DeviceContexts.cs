using System.Runtime.InteropServices;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Composition;

/// <summary>سياق الجهاز لاختيار الوصفات (لا يغادر الجهاز).</summary>
public static class DeviceContexts
{
    /// <summary>
    /// بناء ويندوز من <see cref="Environment.OSVersion"/>، والمعمارية بأحرف صغيرة (<c>x64</c>/<c>arm64</c>).
    /// الجهاز ضمن Canary فقط إن وافق المستخدم على المشاركة وله هوية تثبيت.
    /// </summary>
    public static DeviceContext Current(string? installId, bool consent) =>
        Create(Environment.OSVersion.Version.Build, RuntimeInformation.OSArchitecture, installId, consent);

    public static DeviceContext Create(int windowsBuild, Architecture arch, string? installId, bool consent)
    {
        var id = string.IsNullOrWhiteSpace(installId) ? null : installId;
        return new DeviceContext(windowsBuild, ArchName(arch), id, consent && id is not null);
    }

    public static string ArchName(Architecture arch) => arch switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        _ => "other",
    };
}
