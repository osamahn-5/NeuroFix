using Microsoft.Win32;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>عنصر إقلاع. <c>Location</c> أحد: HKCU_Run, HKLM_Run, StartupFolder.</summary>
public sealed record StartupItem(string Name, string Location, bool Enabled);

public interface IStartupSource
{
    IReadOnlyList<StartupItem> Read();
}

/// <summary>يقرأ مفاتيح Run وStartupApproved ومجلد Startup (قراءة فقط).</summary>
public sealed class SystemStartupSource : IStartupSource
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRunPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedFolderPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    public IReadOnlyList<StartupItem> Read()
    {
        var items = new List<StartupItem>();
        ReadRun(items, Registry.CurrentUser, "HKCU_Run");
        ReadRun(items, Registry.LocalMachine, "HKLM_Run");
        ReadFolder(items);
        return items;
    }

    // القيمة الثنائية في StartupApproved: البايت الأول الفردي (3 مثلاً) يعني «معطّل».
    private static bool IsEnabled(RegistryKey root, string approvedPath, string name)
    {
        try
        {
            using var key = root.OpenSubKey(approvedPath, writable: false);
            if (key?.GetValue(name) is byte[] { Length: > 0 } data)
            {
                return (data[0] & 1) == 0;
            }
        }
        catch (System.Security.SecurityException)
        {
            // غير قابل للقراءة: نعتبره مفعّلاً.
        }
        catch (UnauthorizedAccessException)
        {
            // غير قابل للقراءة: نعتبره مفعّلاً.
        }
        catch (IOException)
        {
            // غير قابل للقراءة: نعتبره مفعّلاً.
        }

        return true;
    }

    private static void ReadRun(List<StartupItem> items, RegistryKey root, string location)
    {
        try
        {
            using var key = root.OpenSubKey(RunPath, writable: false);
            if (key is null)
            {
                return;
            }

            foreach (var name in key.GetValueNames())
            {
                if (name.Length == 0)
                {
                    continue;
                }

                items.Add(new StartupItem(name, location, IsEnabled(root, ApprovedRunPath, name)));
            }
        }
        catch (System.Security.SecurityException)
        {
            // المفتاح غير متاح: لا عناصر منه.
        }
        catch (UnauthorizedAccessException)
        {
            // المفتاح غير متاح: لا عناصر منه.
        }
        catch (IOException)
        {
            // المفتاح غير متاح: لا عناصر منه.
        }
    }

    private static void ReadFolder(List<StartupItem> items)
    {
        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                items.Add(new StartupItem(name, "StartupFolder", IsEnabled(Registry.CurrentUser, ApprovedFolderPath, name)));
            }
        }
        catch (UnauthorizedAccessException)
        {
            // المجلد غير متاح: لا عناصر منه.
        }
        catch (IOException)
        {
            // المجلد غير متاح: لا عناصر منه.
        }
    }
}

/// <summary>startup.items (count, nonEssentialCount) + startup.item لكل عنصر. غير الأساسي يُحسب من المفعّل فقط.</summary>
public sealed class StartupScanner : IEvidenceCollector
{
    private readonly IStartupSource _source;
    private readonly TimeProvider _time;

    public StartupScanner(IStartupSource source, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(time);
        _source = source;
        _time = time;
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var items = _source.Read();
        var nonEssential = items.Count(i => i.Enabled && !EssentialStartup.IsEssential(i.Name));
        var list = new List<Evidence>(items.Count + 1)
        {
            EvidenceFactory.Create(
                "startup.items",
                "startup.items",
                "عناصر الإقلاع: " + Fmt.L(items.Count) + " (غير أساسية مفعّلة: " + Fmt.L(nonEssential) + ")",
                _time,
                ("count", Fmt.L(items.Count)),
                ("nonEssentialCount", Fmt.L(nonEssential))),
        };

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            list.Add(EvidenceFactory.Create(
                "startup.item:" + Fmt.L(i),
                "startup.item",
                "عنصر إقلاع: " + item.Name,
                _time,
                ("name", item.Name),
                ("location", item.Location),
                ("enabled", Fmt.B(item.Enabled)),
                ("essential", Fmt.B(EssentialStartup.IsEssential(item.Name)))));
        }

        return Task.FromResult<IReadOnlyList<Evidence>>(list);
    }
}
