using System.Reflection;
using NeuroFix.Cloud;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Composition;

/// <summary>تركيب المعرفة الموقّعة والسحابة للتطبيق الحقيقي.</summary>
public static class CloudSetup
{
    /// <summary>
    /// عنوان السيرفر. فارغ عمداً حتى النشر الفعلي (Task F، الخطوة 4 بموافقة صاحب المشروع):
    /// بلا عنوان لا يجري أي اتصال شبكي، ويعمل التطبيق بالحزمة المثبّتة أو المضمّنة.
    /// </summary>
    public static Uri? DefaultBaseUrl => null;

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>إصدار التطبيق (رئيسي.فرعي.بناء) لفحص <c>minAppVersion</c> وللقياس.</summary>
    public static string AppVersion()
    {
        var v = (Assembly.GetEntryAssembly() ?? typeof(CloudSetup).Assembly).GetName().Version;
        return v is null ? "0.1.0" : v.ToString(3);
    }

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

        var cloudDir = Path.Combine(dataDirectory, "cloud");
        Directory.CreateDirectory(cloudDir);
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        var client = new CloudClient(http, new CloudOptions(url, RequestTimeout), cloudDir, consent);
        var flags = new CachedFlags(client, cloudDir);
        return new KnowledgeSync(store, client, flags, consent, cloudDir, appVersion);
    }
}
