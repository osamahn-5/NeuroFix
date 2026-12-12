using NeuroFix.Core.Execution;

namespace NeuroFix.Elevated;

/// <summary>
/// نقطة الدخول: <c>NeuroFix.Elevated.exe --request &lt;path&gt; --response &lt;path&gt;</c>.
/// يُشغّل لمرة واحدة عبر UAC، ينفّذ دفعة واحدة من لبنات المكتبة، ثم يُغلق.
/// </summary>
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

        // بلا مكان آمن للرد لا نفعل شيئاً إطلاقاً.
        if (!IpcPaths.IsAllowed(responsePath, ipcRoot) || !IpcFiles.RootIsSafe(ipcRoot, localAppData))
        {
            return ExitBadArguments;
        }

        var response = await ProduceResponseAsync(requestPath, responsePath, ipcRoot).ConfigureAwait(false);

        var json = ElevationEnvelope.Serialize(response);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > ElevationEnvelope.MaxBytes)
        {
            // اللقطات قد تكبر الرد فوق الحد: تُحذف من الرد (تبقى النتائج ومفاتيح الرسائل).
            var trimmed = response.Steps.Select(s => s with { SnapshotJson = null }).ToArray();
            json = ElevationEnvelope.Serialize(response with { Steps = trimmed });
        }

        if (!IpcFiles.TryWriteResponse(Path.GetFullPath(responsePath), json))
        {
            return ExitResponseWriteFailed;
        }

        return response.Accepted ? ExitAccepted : ExitRejected;
    }

    private static async Task<ElevationResponse> ProduceResponseAsync(string requestPath, string responsePath, string ipcRoot)
    {
        if (!IpcPaths.IsAllowed(requestPath, ipcRoot)
            || string.Equals(Path.GetFullPath(requestPath), Path.GetFullPath(responsePath), StringComparison.OrdinalIgnoreCase))
        {
            return Rejected(ElevatedErrorKeys.BadPath);
        }

        var requestJson = IpcFiles.TryReadRequest(Path.GetFullPath(requestPath), out var errorKey);
        if (requestJson is null)
        {
            return Rejected(errorKey ?? ElevatedErrorKeys.BadRequest);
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
