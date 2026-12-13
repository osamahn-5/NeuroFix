using System.Text.Json;

namespace NeuroFix.Cloud;

/// <summary>
/// الأعلام مع تخزين مؤقت 60 ثانية + آخر قيمة معروفة على القرص (<c>flags.json</c>) لتبقى بعد إعادة التشغيل.
/// فشل الجلب لا يمسح القيمة السابقة. لا يعتمد على أنواع المعرفة (Task F يربطه بها).
/// </summary>
public sealed class CachedFlags : IDisposable
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly ICloudClient _client;
    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private FlagsSnapshot? _current;

    public CachedFlags(ICloudClient client, string directory, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _client = client;
        _time = time ?? TimeProvider.System;
        _path = Path.Combine(directory, "flags.json");
        _current = LoadFromDisk();
    }

    public FlagsSnapshot? Current => Volatile.Read(ref _current);

    /// <summary>يجلب من السيرفر إلا إذا كانت القيمة الحالية أحدث من 60 ثانية.</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var cur = Current;
            if (cur is not null && _time.GetUtcNow() - cur.FetchedAt < Ttl && _time.GetUtcNow() >= cur.FetchedAt)
            {
                return;
            }

            var fresh = await _client.GetFlagsAsync(ct).ConfigureAwait(false);
            if (fresh is null)
            {
                return;
            }

            Volatile.Write(ref _current, fresh);
            SaveToDisk(fresh);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private FlagsSnapshot? LoadFromDisk()
    {
        try
        {
            return JsonSerializer.Deserialize<FlagsSnapshot>(File.ReadAllBytes(_path), JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private void SaveToDisk(FlagsSnapshot snapshot)
    {
        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(snapshot, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // التخزين على القرص اختياري؛ القيمة تبقى في الذاكرة.
        }
    }
}
