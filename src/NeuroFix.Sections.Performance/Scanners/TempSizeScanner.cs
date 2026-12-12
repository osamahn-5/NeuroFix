using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>مجلد مؤقت يُقاس. <c>Scope</c> وسم ثابت: user_temp, windows_temp, update_cache.</summary>
public sealed record TempFolder(string Scope, string Path);

/// <summary>temp.size: bytes, fileCount لكل مجلد (غير الموجود/غير المتاح = 0 بلا خطأ). لا يتبع الروابط (reparse points).</summary>
public sealed class TempSizeScanner : IEvidenceCollector
{
    private readonly IReadOnlyList<TempFolder> _folders;
    private readonly TimeProvider _time;

    public TempSizeScanner(IReadOnlyList<TempFolder> folders, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(time);
        _folders = folders;
        _time = time;
    }

    public static IReadOnlyList<TempFolder> DefaultFolders()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return
        [
            new TempFolder("user_temp", System.IO.Path.GetTempPath()),
            new TempFolder("windows_temp", System.IO.Path.Combine(windows, "Temp")),
            new TempFolder("update_cache", System.IO.Path.Combine(windows, "SoftwareDistribution", "Download")),
        ];
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<Evidence>>(
            () =>
            {
                var list = new List<Evidence>(_folders.Count);
                foreach (var folder in _folders)
                {
                    var (bytes, count) = Measure(folder.Path, ct);
                    list.Add(EvidenceFactory.Create(
                        "temp.size:" + folder.Scope,
                        "temp.size",
                        "المؤقت (" + folder.Scope + "): " + Fmt.L(count) + " ملف",
                        _time,
                        ("scope", folder.Scope),
                        ("bytes", Fmt.L(bytes)),
                        ("fileCount", Fmt.L(count))));
                }

                return list;
            },
            ct);

    private static (long Bytes, long Count) Measure(string path, CancellationToken ct)
    {
        long bytes = 0;
        long count = 0;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return (0, 0);
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                ReturnSpecialDirectories = false,
            };
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    bytes += file.Length;
                    count++;
                }
                catch (IOException)
                {
                    // ملف اختفى أثناء القياس: يُتجاهل.
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            // نعيد ما قِس حتى الآن.
        }
        catch (IOException)
        {
            // نعيد ما قِس حتى الآن.
        }

        return (bytes, count);
    }
}
