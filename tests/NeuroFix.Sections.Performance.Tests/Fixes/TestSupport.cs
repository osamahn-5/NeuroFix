using Microsoft.Win32;
using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Sections.Performance.Tests.Fixes;

/// <summary>مجلد مؤقت حقيقي يُحذف بعد الاختبار.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nf-fix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Sub(string name)
    {
        var p = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(p);
        return p;
    }

    public static string WriteFile(string dir, string name, int bytes, bool old)
    {
        var p = System.IO.Path.Combine(dir, name);
        File.WriteAllBytes(p, new byte[bytes]);
        if (old)
        {
            MakeOld(p);
        }

        return p;
    }

    public static void MakeOld(string path)
    {
        var then = DateTime.UtcNow.AddDays(-3);
        File.SetCreationTimeUtc(path, then);
        File.SetLastWriteTimeUtc(path, then);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>مفتاح HKCU تجريبي معزول: Software\NeuroFixTests\{guid}. لا يمس مفاتيح الإقلاع الحقيقية.</summary>
public sealed class TestRegistryRoot : IDisposable
{
    public TestRegistryRoot()
    {
        BasePath = @"Software\NeuroFixTests\" + Guid.NewGuid().ToString("N");
        using var key = Registry.CurrentUser.CreateSubKey(BasePath);
    }

    public string BasePath { get; }

    public void AddRunEntry(string name)
    {
        using var run = Registry.CurrentUser.CreateSubKey(BasePath + @"\Run");
        run.SetValue(name, @"C:\NeuroFixTests\app.exe", RegistryValueKind.String);
    }

    public void SetApproved(string location, string name, byte[] value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(BasePath + @"\Explorer\StartupApproved\" + location);
        key.SetValue(name, value, RegistryValueKind.Binary);
    }

    public object? GetApproved(string location, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(BasePath + @"\Explorer\StartupApproved\" + location);
        return key?.GetValue(name);
    }

    public int ApprovedValueCount(string location)
    {
        using var key = Registry.CurrentUser.OpenSubKey(BasePath + @"\Explorer\StartupApproved\" + location);
        return key?.ValueCount ?? 0;
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(BasePath, throwOnMissingSubKey: false);
}

/// <summary>واجهة طاقة وهمية: لا تمس إعدادات الجهاز.</summary>
public sealed class FakePowerApi : IPowerSchemeApi
{
    public FakePowerApi(Guid active) => Active = active;

    public Guid Active { get; private set; }

    public int SetCalls { get; private set; }

    public bool TryGetActiveScheme(out Guid schemeId)
    {
        schemeId = Active;
        return true;
    }

    public bool TrySetActiveScheme(Guid schemeId)
    {
        SetCalls++;
        Active = schemeId;
        return true;
    }
}
