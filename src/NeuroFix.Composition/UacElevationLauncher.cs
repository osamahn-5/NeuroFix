using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using NeuroFix.Core.Execution;

namespace NeuroFix.Composition;

/// <summary>
/// التشغيل الحقيقي للمساعد: يكتب الطلب في <c>%LOCALAPPDATA%\NeuroFix\ipc\&lt;guid&gt;.req.json</c>
/// ثم يشغّل <c>NeuroFix.Elevated.exe</c> (بجانب التطبيق) عبر نافذة UAC، وينتظر، ثم يقرأ الرد.
/// تنبيه أمني: هذا هو المكان الوحيد في التطبيق الذي يشغّل عملية، ومعاملاته ثابتة:
/// <c>--request</c> و<c>--response</c> بمسارين مبنيين من Guid فقط، لا من أي نص خارجي.
/// </summary>
public sealed class UacElevationLauncher : IElevationLauncher
{
    public const string HelperFileName = "NeuroFix.Elevated.exe";

    // ERROR_CANCELLED: المستخدم ضغط «لا» في نافذة UAC.
    private const int ErrorCancelled = 1223;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _ipcRoot;
    private readonly string _helperPath;

    public UacElevationLauncher()
        : this(DefaultIpcRoot(), Path.Combine(AppContext.BaseDirectory, HelperFileName))
    {
    }

    public UacElevationLauncher(string ipcRoot, string helperPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ipcRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(helperPath);
        _ipcRoot = Path.GetFullPath(ipcRoot);
        _helperPath = Path.GetFullPath(helperPath);
    }

    /// <summary>نفس المجلد الذي يقبله المساعد (انظر IpcPaths في NeuroFix.Elevated).</summary>
    public static string DefaultIpcRoot() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            "NeuroFix",
            "ipc");

    public async Task<ElevationLaunchResult> RunAsync(ElevationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        // المعرّف يجب أن يكون Guid بصيغة N حتى يكون اسم الملف آمناً تماماً.
        if (!ElevationEnvelope.IsValidRequestId(request.RequestId))
        {
            return Failed(ElevationKeys.LaunchFailed);
        }

        if (!File.Exists(_helperPath))
        {
            return Failed(ElevationKeys.HelperMissing);
        }

        var json = ElevationEnvelope.Serialize(request);
        var bytes = StrictUtf8.GetBytes(json);
        if (bytes.Length > ElevationEnvelope.MaxBytes)
        {
            return Failed(ElevationKeys.LaunchFailed);
        }

        var requestPath = Path.Combine(_ipcRoot, request.RequestId + ".req.json");
        var responsePath = Path.Combine(_ipcRoot, request.RequestId + ".resp.json");

        // مسارات ويندوز لا تحتوي علامة اقتباس أصلاً؛ نتحقق دفاعياً لأننا نضعها بين اقتباسين.
        if (requestPath.Contains('"', StringComparison.Ordinal) || responsePath.Contains('"', StringComparison.Ordinal))
        {
            return Failed(ElevationKeys.LaunchFailed);
        }

        try
        {
            Directory.CreateDirectory(_ipcRoot);
            await using (var stream = new FileStream(requestPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            }

            Process? process;
            try
            {
                process = Process.Start(new ProcessStartInfo
                {
                    FileName = _helperPath,
                    Arguments = "--request \"" + requestPath + "\" --response \"" + responsePath + "\"",
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = Path.GetDirectoryName(_helperPath) ?? string.Empty,
                });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
            {
                return new ElevationLaunchResult(ElevationLaunchStatus.Cancelled, null, ElevationKeys.Cancelled);
            }
            catch (Win32Exception)
            {
                return Failed(ElevationKeys.LaunchFailed);
            }

            if (process is null)
            {
                return Failed(ElevationKeys.LaunchFailed);
            }

            using (process)
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }

            return await ReadResponseAsync(responsePath, request.RequestId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed(ElevationKeys.NoResponse);
        }
        finally
        {
            TryDelete(requestPath);
            TryDelete(responsePath);
        }
    }

    /// <summary>الرد في مجلد يملكه المستخدم: بيانات غير موثوقة، تُفك بصرامة ويُطابق معرّفها.</summary>
    private static async Task<ElevationLaunchResult> ReadResponseAsync(string responsePath, string requestId, CancellationToken ct)
    {
        var info = new FileInfo(responsePath);
        if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            return Failed(ElevationKeys.NoResponse);
        }

        if (info.Length > ElevationEnvelope.MaxBytes)
        {
            return Failed(ElevationKeys.BadResponse);
        }

        string text;
        try
        {
            var raw = await File.ReadAllBytesAsync(responsePath, ct).ConfigureAwait(false);
            if (raw.Length > ElevationEnvelope.MaxBytes)
            {
                return Failed(ElevationKeys.BadResponse);
            }

            text = StrictUtf8.GetString(raw);
        }
        catch (DecoderFallbackException)
        {
            return Failed(ElevationKeys.BadResponse);
        }

        var response = ElevationEnvelope.TryDeserializeResponse(text);
        if (response is null)
        {
            return Failed(ElevationKeys.BadResponse);
        }

        // رد مقبول يجب أن يخص طلبنا نفسه. الرفض قبل قراءة الطلب يأتي بمعرّف فارغ.
        var sameRequest = string.Equals(response.RequestId, requestId, StringComparison.Ordinal);
        if (!sameRequest && (response.Accepted || response.RequestId.Length != 0))
        {
            return Failed(ElevationKeys.BadResponse);
        }

        return new ElevationLaunchResult(ElevationLaunchStatus.Completed, response, null);
    }

    private static ElevationLaunchResult Failed(string key) => new(ElevationLaunchStatus.Failed, null, key);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ملف IPC متبقٍ لا يضر: اسمه Guid عشوائي ولا يُعاد استخدامه.
        }
    }
}
