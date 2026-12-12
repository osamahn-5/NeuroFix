using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

public sealed record DriveSnapshot(string Name, long FreeBytes, long TotalBytes, bool IsSystem);

public interface IDriveProvider
{
    IReadOnlyList<DriveSnapshot> GetFixedDrives();
}

public sealed class SystemDriveProvider : IDriveProvider
{
    public IReadOnlyList<DriveSnapshot> GetFixedDrives()
    {
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? string.Empty;
        var result = new List<DriveSnapshot>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                result.Add(new DriveSnapshot(
                    drive.Name,
                    drive.TotalFreeSpace,
                    drive.TotalSize,
                    string.Equals(drive.Name, systemRoot, StringComparison.OrdinalIgnoreCase)));
            }
            catch (IOException)
            {
                // قرص غير متاح الآن: يُتجاهل.
            }
            catch (UnauthorizedAccessException)
            {
                // لا صلاحية لقراءة القرص: يُتجاهل.
            }
        }

        return result;
    }
}

/// <summary>disk.volume: لكل قرص ثابت drive, freeMb, totalMb, usedPercent, isSystem.</summary>
public sealed class DiskScanner : IEvidenceCollector
{
    private const double BytesPerMb = 1024d * 1024d;

    private readonly IDriveProvider _provider;
    private readonly TimeProvider _time;

    public DiskScanner(IDriveProvider provider, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(time);
        _provider = provider;
        _time = time;
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var list = new List<Evidence>();
        foreach (var drive in _provider.GetFixedDrives())
        {
            if (drive.TotalBytes <= 0)
            {
                continue;
            }

            var free = Math.Clamp(drive.FreeBytes, 0, drive.TotalBytes);
            var usedPercent = (drive.TotalBytes - free) * 100d / drive.TotalBytes;
            var name = drive.Name.TrimEnd('\\', '/');
            list.Add(EvidenceFactory.Create(
                "disk.volume:" + name,
                "disk.volume",
                "القرص " + name + " ممتلئ بنسبة " + Fmt.D(usedPercent) + "%",
                _time,
                ("drive", name),
                ("freeMb", Fmt.L((long)(free / BytesPerMb))),
                ("totalMb", Fmt.L((long)(drive.TotalBytes / BytesPerMb))),
                ("usedPercent", Fmt.D(usedPercent)),
                ("isSystem", Fmt.B(drive.IsSystem))));
        }

        return Task.FromResult<IReadOnlyList<Evidence>>(list);
    }
}
