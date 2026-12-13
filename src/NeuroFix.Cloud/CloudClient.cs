using System.Net;
using System.Text.Json;

namespace NeuroFix.Cloud;

/// <summary>
/// التنفيذ الحقيقي لـ <see cref="ICloudClient"/> فوق <see cref="HttpClient"/>.
/// لا يرسل أي بيانات غير القياس المجهول المسموح، ولا يرمي استثناءات شبكة.
/// </summary>
public sealed class CloudClient : ICloudClient
{
    internal const int MaxPackBytes = 8 * 1024 * 1024;
    internal const int MaxJsonBytes = 256 * 1024;
    internal const int MaxEventsPerBatch = 50;
    private const int MaxListItems = 1000;

    private readonly HttpClient _http;
    private readonly CloudOptions _options;
    private readonly InstallIdentity _identity;
    private readonly IConsentStore _consent;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;

    public CloudClient(
        HttpClient http,
        CloudOptions options,
        string stateDirectory,
        IConsentStore consent,
        TimeProvider? time = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(consent);
        if (!IsHttpsBaseUrl(options.BaseUrl))
        {
            throw new ArgumentException("عنوان السيرفر يجب أن يكون مطلقاً وبـ https.", nameof(options));
        }

        _http = http;
        _options = options;
        _identity = new InstallIdentity(stateDirectory);
        _consent = consent;
        _time = time ?? TimeProvider.System;
        _log = log ?? (_ => { });
    }

    /// <summary>العنوان الأساسي المقبول: مطلق وبمخطط https فقط (لا http ولا مخططات أخرى).</summary>
    public static bool IsHttpsBaseUrl(Uri? url) =>
        url is { IsAbsoluteUri: true }
        && string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrEmpty(url.Host);

    public async Task<string?> EnsureInstallTokenAsync(CancellationToken ct)
    {
        var saved = _identity.Load();
        if (saved is { } s)
        {
            return s.Token;
        }

        var bytes = await RequestAsync(HttpMethod.Post, Resolve("v1/install"), MaxJsonBytes, ct).ConfigureAwait(false);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            var id = Str(root, "installId");
            var token = Str(root, "token");
            if (!InstallIdentity.IsValid(id, token))
            {
                _log("install: invalid response shape");
                return null;
            }

            _ = _identity.Save(id!, token!);
            return token;
        }
        catch (JsonException)
        {
            _log("install: malformed json");
            return null;
        }
    }

    public async Task<FlagsSnapshot?> GetFlagsAsync(CancellationToken ct)
    {
        var bytes = await RequestAsync(HttpMethod.Get, Resolve("v1/flags"), MaxJsonBytes, ct).ConfigureAwait(false);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("suspended", out var susp)
                || susp.ValueKind != JsonValueKind.Object)
            {
                _log("flags: unexpected shape");
                return null;
            }

            var bricks = StringList(susp, "brickIds");
            var recipes = StringList(susp, "recipeIds");
            var flags = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (root.TryGetProperty("flags", out var f) && f.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in f.EnumerateObject())
                {
                    if (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False && flags.Count < MaxListItems)
                    {
                        flags[p.Name] = p.Value.GetBoolean();
                    }
                }
            }

            var min = Str(root, "minAppVersion") ?? "0.0.0";
            return bricks is null || recipes is null
                ? null
                : new FlagsSnapshot(bricks, recipes, flags, min, _time.GetUtcNow());
        }
        catch (JsonException)
        {
            _log("flags: malformed json");
            return null;
        }
    }

    public async Task<(byte[] Pack, string Sig)?> DownloadLatestPackAsync(int installedVersion, CancellationToken ct)
    {
        var meta = await RequestAsync(HttpMethod.Get, Resolve("v1/pack/latest"), MaxJsonBytes, ct).ConfigureAwait(false);
        if (meta is null)
        {
            return null;
        }

        Uri packUri;
        Uri sigUri;
        try
        {
            using var doc = JsonDocument.Parse(meta);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("version", out var v)
                || v.ValueKind != JsonValueKind.Number
                || !v.TryGetInt32(out var version))
            {
                _log("pack: unexpected latest shape");
                return null;
            }

            if (version <= installedVersion)
            {
                return null;
            }

            var p = SameHost(Str(root, "packUrl"));
            var s = SameHost(Str(root, "sigUrl"));
            if (p is null || s is null)
            {
                _log("pack: url rejected");
                return null;
            }

            packUri = p;
            sigUri = s;
        }
        catch (JsonException)
        {
            _log("pack: malformed json");
            return null;
        }

        var pack = await RequestAsync(HttpMethod.Get, packUri, MaxPackBytes, ct).ConfigureAwait(false);
        var sig = await RequestAsync(HttpMethod.Get, sigUri, MaxJsonBytes, ct).ConfigureAwait(false);
        if (pack is null || sig is null)
        {
            return null;
        }

        try
        {
            return (pack, new System.Text.UTF8Encoding(false, true).GetString(sig));
        }
        catch (ArgumentException)
        {
            _log("pack: signature not utf8");
            return null;
        }
    }

    public async Task<bool> SendTelemetryAsync(IReadOnlyList<TelemetryEvent> events, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(events);

        // الموافقة تُفحص عند كل إرسال؛ بدونها لا يُفتح أي اتصال.
        if (!_consent.TelemetryEnabled || events.Count == 0)
        {
            return false;
        }

        var token = await EnsureInstallTokenAsync(ct).ConfigureAwait(false);
        if (token is null)
        {
            return false;
        }

        var batch = events.Take(MaxEventsPerBatch).ToList();
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteStartArray("events");
            foreach (var e in batch)
            {
                e.WriteJson(w);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        var body = stream.ToArray();
        var ok = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, Resolve("v1/telemetry"))
            {
                Headers = { { "X-Install-Token", token } },
                Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } },
            },
            status =>
            {
                if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    _identity.Clear();
                }
            },
            read: null,
            ct).ConfigureAwait(false);
        return ok.Success;
    }

    private Uri Resolve(string relative) => new(_options.BaseUrl, relative);

    /// <summary>يقبل روابط نسبية أو مطلقة، لكن على نفس خادم العنوان الأساسي فقط (وبـ https أو نفس المخطط).</summary>
    private Uri? SameHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(_options.BaseUrl, url, out var uri))
        {
            return null;
        }

        var b = _options.BaseUrl;
        return string.Equals(uri.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, b.Host, StringComparison.OrdinalIgnoreCase)
            && uri.Port == b.Port
            ? uri
            : null;
    }

    private async Task<byte[]?> RequestAsync(HttpMethod method, Uri uri, int maxBytes, CancellationToken ct)
    {
        byte[]? result = null;
        var r = await SendAsync(
            () => new HttpRequestMessage(method, uri),
            onStatus: null,
            read: async (resp, token) => result = await ReadCappedAsync(resp, maxBytes, token).ConfigureAwait(false),
            ct)
            .ConfigureAwait(false);
        return r.Success ? result : null;
    }

    private static async Task<byte[]?> ReadCappedAsync(HttpResponseMessage resp, int maxBytes, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is { } len && len > maxBytes)
        {
            return null;
        }

        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int n;
        while ((n = await s.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > maxBytes)
            {
                return null;
            }

            ms.Write(buffer, 0, n);
        }

        return ms.ToArray();
    }

    private readonly record struct SendResult(bool Success);

    /// <summary>ينفذ الطلب بمهلة؛ يبتلع كل أخطاء الشبكة ويسجّلها محلياً. الإلغاء من المستدعي فقط يمر.</summary>
    private async Task<SendResult> SendAsync(
        Func<HttpRequestMessage> create,
        Action<HttpStatusCode>? onStatus,
        Func<HttpResponseMessage, CancellationToken, Task>? read,
        CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);
        try
        {
            using var req = create();
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                _log($"http {(int)resp.StatusCode} {req.Method} {req.RequestUri?.AbsolutePath}");
                onStatus?.Invoke(resp.StatusCode);
                return new SendResult(false);
            }

            if (read is not null)
            {
                await read(resp, timeout.Token).ConfigureAwait(false);
            }

            return new SendResult(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException or UriFormatException)
        {
            _log($"network: {ex.GetType().Name}");
            return new SendResult(false);
        }
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static List<string>? StringList(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() > MaxListItems)
        {
            return null;
        }

        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 and <= 128 } s)
            {
                return null;
            }

            list.Add(s);
        }

        return list;
    }
}
