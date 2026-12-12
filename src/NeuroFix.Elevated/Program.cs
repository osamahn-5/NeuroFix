using NeuroFix.Core.Execution;

namespace NeuroFix.Elevated;

/// <summary>
/// نقطة الدخول: <c>NeuroFix.Elevated.exe --request &lt;path&gt; --response &lt;path&gt;</c>.
/// يُشغّل لمرة واحدة عبر UAC، ينفّذ دفعة واحدة من لبنات المكتبة، ثم يُغلق.
/// </summary>
/// <remarks>
/// قرار المراجعة الأمنية (المرحلة 1) بشأن «التحقق من توقيع البرنامج المستدعي»: لم يُنفَّذ عمداً لأنه لا يضيف حماية حقيقية الآن:
/// البرنامج الخبيث بصلاحيات المستخدم نفسه يستطيع تزوير العملية الأم (PROC_THREAD_ATTRIBUTE_PARENT_PROCESS)،
/// أو تشغيل تطبيقنا الموقّع والتحكم به/الحقن فيه. الحماية الفعلية هنا: نافذة UAC (موافقة المستخدم)،
/// + سجل لبنات مغلق داخل المساعد، + إعادة تحقق كاملة، + لبنات مدير فقط، + لبنات تفرض حدودها بنفسها.
/// المطلوب قبل الإطلاق العام (المرحلة 8): تثبيت في Program Files، توقيع Authenticode للتطبيق والمساعد،
/// ونافذة تأكيد داخل المساعد نفسه تعرض الخطوات (محمية من التحكم عن بعد بفضل UIPI).
/// </remarks>
internal static class Program
{
    private const int ExitAccepted = 0;
    private const int ExitRejected = 1;
    private const int ExitBadArguments = 2;
    private const int ExitResponseWriteFailed = 3;

    private static async Task<int> Main(string[] args)
    {
        if (!TryParseArguments(args, out var requestPath, out var responsePath))
        {
            return ExitBadArguments;
        }

        var ipcRoot = IpcPaths.DefaultRoot();
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);

        // بلا مكان آمن للرد لا نفعل شيئاً إطلاقاً. الرد يجب أن يكون اسماً متوقعاً بالضبط داخل مجلد التبادل.
        if (!IpcPaths.IsAllowed(responsePath, ipcRoot))
        {
            return ExitBadArguments;
        }

        // ملاحظة: إن أدخل المستخدم العادي بيانات حساب مدير آخر في نافذة UAC، فإن %LOCALAPPDATA% هنا
        // يخص حساب المدير لا المستخدم؛ لن يوجد مجلد الطلب فيُرفض كل شيء بلا أي تعديل (فشل آمن).
        // المقبض يبقى مفتوحاً حتى نهاية العمل: لا يمكن تبديل المجلد برابط بعد فحصه (TOCTOU).
        using var ipc = IpcDirectory.TryOpen(ipcRoot, localAppData);
        if (ipc is null)
        {
            return ExitBadArguments;
        }

        var responseName = Path.GetFileName(Path.GetFullPath(responsePath));
        var response = await ProduceResponseAsync(ipc, requestPath, responseName, ipcRoot).ConfigureAwait(false);

        var json = ElevationEnvelope.Serialize(response);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > ElevationEnvelope.MaxBytes)
        {
            // اللقطات قد تكبر الرد فوق الحد: تُحذف من الرد (تبقى النتائج ومفاتيح الرسائل).
            var trimmed = response.Steps.Select(s => s with { SnapshotJson = null }).ToArray();
            json = ElevationEnvelope.Serialize(response with { Steps = trimmed });
        }

        if (!ipc.TryWriteResponse(responseName, json))
        {
            return ExitResponseWriteFailed;
        }

        return response.Accepted ? ExitAccepted : ExitRejected;
    }

    private static async Task<ElevationResponse> ProduceResponseAsync(IpcDirectory ipc, string requestPath, string responseName, string ipcRoot)
    {
        if (!IpcPaths.IsAllowed(requestPath, ipcRoot))
        {
            return Rejected(ElevatedErrorKeys.BadPath);
        }

        var requestName = Path.GetFileName(Path.GetFullPath(requestPath));
        if (!IpcPaths.IsMatchingPair(requestName, responseName))
        {
            return Rejected(ElevatedErrorKeys.BadPath);
        }

        var requestJson = ipc.TryReadRequest(requestName, out var errorKey);
        if (requestJson is null)
        {
            return Rejected(errorKey ?? ElevatedErrorKeys.BadRequest);
        }

        // الطلب يجب أن يحمل نفس المعرّف الموجود في اسم الملف (يُفحص قبل أي تنفيذ).
        var parsed = ElevationEnvelope.TryDeserialize(requestJson);
        if (parsed is not null
            && !string.Equals(parsed.RequestId + ".req.json", requestName, StringComparison.Ordinal))
        {
            return Rejected(ElevatedErrorKeys.BadRequest);
        }

        // السجل في الذاكرة: لا كتابة بصلاحيات مدير في قاعدة بيانات داخل مجلد يملكه المستخدم.
        // كل الخطوات تعود في الرد ويحفظها التطبيق في سجله.
        var runner = new ElevatedRunner(new ElevatedBrickCatalog(), new CollectingAuditLog(), TimeProvider.System);
        return await runner.RunAsync(requestJson, CancellationToken.None).ConfigureAwait(false);
    }

    private static ElevationResponse Rejected(string key) =>
        new(string.Empty, false, key, Array.Empty<ElevationStepResult>());

    private static bool TryParseArguments(string[] args, out string requestPath, out string responsePath)
    {
        requestPath = string.Empty;
        responsePath = string.Empty;
        if (args is not { Length: 4 })
        {
            return false;
        }

        for (var i = 0; i < 4; i += 2)
        {
            var flag = args[i];
            var value = args[i + 1];
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (string.Equals(flag, "--request", StringComparison.Ordinal) && requestPath.Length == 0)
            {
                requestPath = value;
            }
            else if (string.Equals(flag, "--response", StringComparison.Ordinal) && responsePath.Length == 0)
            {
                responsePath = value;
            }
            else
            {
                return false;
            }
        }

        return requestPath.Length > 0 && responsePath.Length > 0;
    }
}
