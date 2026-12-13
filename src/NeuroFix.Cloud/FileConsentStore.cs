using System.Text.Json;

namespace NeuroFix.Cloud;

/// <summary>يحفظ الموافقة في ملف <c>consent.json</c> داخل مجلد بيانات التطبيق. أي فشل قراءة = «غير موافق».</summary>
public sealed class FileConsentStore : IConsentStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private bool? _cached;

    public FileConsentStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _path = Path.Combine(directory, "consent.json");
    }

    public bool TelemetryEnabled
    {
        get
        {
            lock (_gate)
            {
                _cached ??= Read();
                return _cached.Value;
            }
        }
        set
        {
            lock (_gate)
            {
                _cached = value;
                Write(value);
            }
        }
    }

    private bool Read()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(_path));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("telemetryEnabled", out var v)
                && v.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private void Write(bool value)
    {
        try
        {
            AtomicFile.WriteAllText(_path, value ? "{\"telemetryEnabled\":true}" : "{\"telemetryEnabled\":false}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // القيمة تبقى في الذاكرة لهذه الجلسة؛ لا يصل الاستثناء للواجهة.
        }
    }
}
