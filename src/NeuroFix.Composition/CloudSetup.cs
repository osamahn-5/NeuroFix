using System.Reflection;
using NeuroFix.Cloud;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Composition;

/// <summary>تركيب المعرفة الموقّعة والسحابة للتطبيق الحقيقي.</summary>
public static class CloudSetup
{
    /// <summary>
    /// عنوان السيرفر المنشور (Cloudflare Workers، نُشر بموافقة صاحب المشروع في 2026-12-19).
    /// القياس المجهول لا يُرسل إلا بموافقة المستخدم (مطفأة افتراضياً)؛ والحزم تُقبل فقط إن كانت موقّعة بمفتاح موثوق.
    /// </summary>
    public static Uri? DefaultBaseUrl { get; } = new("https://neurofix.neurofix.workers.dev/");

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>إصدار التطبيق (رئيسي.فرعي.بناء) لفحص <c>minAppVersion</c> وللقياس.</summary>
    public static string AppVersion()
    {
        var v = (Assembly.GetEntryAssembly() ?? typeof(CloudSetup).Assembly).GetName().Version;
        return v is null ? "0.1.0" : v.ToString(3);
    }

    /// <summary>
    /// معالج HTTP للإنتاج: بلا تحويلات تلقائية (redirect) — أي 3xx يُعامل كفشل، فلا يمكن
    /// تحويل الطلبات إلى خادم أو مخطط آخر (مثل http).
    /// </summary>
    public static HttpClientHandler CreateHttpHandler() => new() { AllowAutoRedirect = false };

    /// <summary>ينشئ مزامنة المعرفة. <paramref name="baseUrl"/> = null ← بلا شبكة إطلاقاً.</summary>
    public static KnowledgeSync CreateSync(string dataDirectory, IConsentStore consent, Uri? baseUrl = null, HttpMessageHandler? handler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(consent);

        var appVersion = AppVersion();
        var store = new KnowledgeStore(Path.Combine(dataDirectory, "knowledge"), TrustedKeys.All, appVersion);
        var url = baseUrl ?? DefaultBaseUrl;
        if (url is null)
        {
            return new KnowledgeSync(store, client: null, flags: null, consent, cloudStateDirectory: null, appVersion);
        }

        if (!CloudClient.IsHttpsBaseUrl(url))
        {
            throw new ArgumentException("عنوان السيرفر يجب أن يكون مطلقاً وبـ https.", nameof(baseUrl));
        }

        var cloudDir = Path.Combine(dataDirectory, "cloud");
        Directory.CreateDirectory(cloudDir);
        var http = handler is null ? new HttpClient(CreateHttpHandler(), disposeHandler: true) : new HttpClient(handler, disposeHandler: false);
        var client = new CloudClient(http, new CloudOptions(url, RequestTimeout), cloudDir, consent);
        var flags = new CachedFlags(client, cloudDir);
        return new KnowledgeSync(store, client, flags, consent, cloudDir, appVersion);
    }
}
