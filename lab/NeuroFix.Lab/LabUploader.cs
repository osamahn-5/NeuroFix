using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NeuroFix.Lab;

/// <summary>
/// يرفع نتائج المختبر إلى <c>&lt;server&gt;/lab/results</c> بهوية GitHub OIDC (جمهور <c>neurofix-lab</c>) — بلا أي سرّ مخزّن.
/// الرمز يُطلب من <c>ACTIONS_ID_TOKEN_REQUEST_URL</c> بترويسة <c>ACTIONS_ID_TOKEN_REQUEST_TOKEN</c>
/// ولا يُطبع أبداً (لا هو ولا رمز الطلب). السيرفر يجب أن يكون عنوان https مطلقاً.
/// </summary>
public sealed class LabUploader
{
    public const string Audience = "neurofix-lab";
    public const string RequestUrlVariable = "ACTIONS_ID_TOKEN_REQUEST_URL";
    public const string RequestTokenVariable = "ACTIONS_ID_TOKEN_REQUEST_TOKEN";

    private const int MaxLoggedResponseChars = 300;

    private readonly HttpClient _http;
    private readonly TextWriter _log;

    public LabUploader(HttpClient http, TextWriter log)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(log);
        _http = http;
        _log = log;
    }

    /// <summary>true فقط إن قبل السيرفر النتائج (2xx).</summary>
    public async Task<bool> UploadAsync(byte[] body, Uri server, IReadOnlyDictionary<string, string?> env, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(env);

        if (!IsAbsoluteHttps(server))
        {
            await _log.WriteLineAsync("رُفض الرفع: عنوان السيرفر يجب أن يكون عنوان https مطلقاً.").ConfigureAwait(false);
            return false;
        }

        var requestUrl = env.GetValueOrDefault(RequestUrlVariable);
        var requestToken = env.GetValueOrDefault(RequestTokenVariable);
        if (string.IsNullOrEmpty(requestUrl) || string.IsNullOrEmpty(requestToken)
            || !Uri.TryCreate(requestUrl + "&audience=" + Audience, UriKind.Absolute, out var tokenUri)
            || !IsAbsoluteHttps(tokenUri))
        {
            await _log.WriteLineAsync("تعذّر الرفع: هوية GitHub OIDC غير متاحة (تحتاج id-token: write ولا تتوفر لطلبات الدمج).")
                .ConfigureAwait(false);
            return false;
        }

        var jwt = await RequestTokenAsync(tokenUri, requestToken, ct).ConfigureAwait(false);
        if (jwt is null)
        {
            await _log.WriteLineAsync("تعذّر الرفع: لم يُعطِ GitHub رمز الهوية.").ConfigureAwait(false);
            return false;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server, "/lab/results"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        // رد السيرفر يُطبع مختصراً للتشخيص، بعد إخفاء أي ظهور للرموز (لو أعادها خطأً).
        var shown = Redact(text, jwt, requestToken);
        if (shown.Length > MaxLoggedResponseChars)
        {
            shown = shown[..MaxLoggedResponseChars];
        }

        await _log.WriteLineAsync("رد السيرفر: " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + " " + shown).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    internal static bool IsAbsoluteHttps(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
        && uri.UserInfo.Length == 0;

    private static string Redact(string text, params string[] secrets)
    {
        foreach (var secret in secrets)
        {
            if (secret.Length > 0)
            {
                text = text.Replace(secret, "***", StringComparison.Ordinal);
            }
        }

        return text;
    }

    private async Task<string?> RequestTokenAsync(Uri tokenUri, string requestToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, tokenUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", requestToken);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        try
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String
                && v.GetString() is { Length: > 0 } token
                ? token
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
