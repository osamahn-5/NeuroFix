using System.Text;

namespace NeuroFix.Core.Knowledge;

/// <summary>
/// يدير حزمة المعرفة على القرص: «الحالية» و«السابقة»، والمضمّنة كحد أدنى.
/// كل حزمة تُقرأ من القرص يُعاد التحقق من توقيعها في كل تشغيل (القرص ليس مصدر ثقة).
/// لا يرمي استثناءً بسبب القرص أو بيانات الشبكة.
/// </summary>
public sealed class KnowledgeStore : ISuspensionSource
{
    private const string CurrentName = "current";
    private const string PreviousName = "previous";
    private const string PackExt = ".pack.json";
    private const string SigExt = ".pack.sig";
    private const string TmpExt = ".tmp";

    private readonly string _directory;
    private readonly IReadOnlyList<TrustedKey> _keys;
    private readonly string _appVersion;
    private readonly KnowledgePack _baseline;
    private readonly Lock _gate = new();

    private KnowledgePack _current;
    private byte[]? _currentBytes; // بايتات الحالية كما وُقّعت (null = المضمّنة)
    private string? _currentSig;

    public KnowledgeStore(string directory, IReadOnlyList<TrustedKey> keys, string appVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(appVersion);

        _directory = directory;
        _keys = keys;
        _appVersion = appVersion;
        _baseline = BaselinePack.Load();
        _current = _baseline;

        // الحالية، ثم السابقة، ثم المضمّنة. يجب أن تكون أحدث من المضمّنة وإلا فالمضمّنة أولى
        // (تحديث التطبيق يجلب مضمّنة أحدث من حزمة قديمة على القرص).
        foreach (var name in new[] { CurrentName, PreviousName })
        {
            if (TryLoadFromDisk(name, out var pack, out var bytes, out var sig))
            {
                _current = pack;
                _currentBytes = bytes;
                _currentSig = sig;
                break;
            }
        }
    }

    /// <summary>الحزمة الفعّالة؛ لا تكون فارغة أبداً (المضمّنة كحد أدنى).</summary>
    public KnowledgePack Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    Suspensions ISuspensionSource.Current => Current.Suspended;

    /// <summary>
    /// يتحقق من حزمة جديدة (توقيع، صيغة، إصدار التطبيق، وأنها أحدث من الحالية) ثم يثبّتها.
    /// عند الرفض تبقى الحالية كما هي. فشل الكتابة على القرص لا يمنع استخدامها في هذه الجلسة.
    /// </summary>
    public PackVerification TryInstall(byte[] packJson, string sigJson)
    {
        if (packJson is null || sigJson is null)
        {
            return new PackVerification(false, PackRejectReason.Malformed, null);
        }

        lock (_gate)
        {
            var result = PackVerifier.Verify(packJson, sigJson, _keys, _current.Version, _appVersion);
            if (!result.Ok || result.Pack is null)
            {
                return result;
            }

            Persist(packJson, sigJson);
            _current = result.Pack;
            _currentBytes = (byte[])packJson.Clone();
            _currentSig = sigJson;
            return result;
        }
    }

    private bool TryLoadFromDisk(string name, out KnowledgePack pack, out byte[] bytes, out string sig)
    {
        pack = _baseline;
        bytes = [];
        sig = string.Empty;
        try
        {
            var packPath = PathFor(name, PackExt);
            var sigPath = PathFor(name, SigExt);
            if (!File.Exists(packPath) || !File.Exists(sigPath)
                || new FileInfo(packPath).Length > PackVerifier.MaxPackBytes)
            {
                return false;
            }

            bytes = File.ReadAllBytes(packPath);
            sig = File.ReadAllText(sigPath, Encoding.UTF8);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        var result = PackVerifier.Verify(bytes, sig, _keys, _baseline.Version, _appVersion);
        if (!result.Ok || result.Pack is null)
        {
            return false;
        }

        pack = result.Pack;
        return true;
    }

    // الترتيب يضمن أن أي انقطاع في المنتصف يترك على القرص زوجاً صالحاً أو يعود للسابقة/المضمّنة:
    // 1) كتابة الجديدة والسابقة في ملفات مؤقتة، 2) نقل السابقة، 3) نقل الجديدة إلى «الحالية».
    private void Persist(byte[] packJson, string sigJson)
    {
        try
        {
            Directory.CreateDirectory(_directory);

            WriteTmp(CurrentName, packJson, sigJson);
            if (_currentBytes is not null && _currentSig is not null)
            {
                WriteTmp(PreviousName, _currentBytes, _currentSig);
                Promote(PreviousName);
            }

            Promote(CurrentName);
        }
        catch (IOException)
        {
            // تبقى الحزمة فعّالة في الذاكرة لهذه الجلسة.
        }
        catch (UnauthorizedAccessException)
        {
            // كذلك.
        }
    }

    private void WriteTmp(string name, byte[] packJson, string sigJson)
    {
        File.WriteAllBytes(PathFor(name, PackExt) + TmpExt, packJson);
        File.WriteAllText(PathFor(name, SigExt) + TmpExt, sigJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void Promote(string name)
    {
        File.Move(PathFor(name, PackExt) + TmpExt, PathFor(name, PackExt), overwrite: true);
        File.Move(PathFor(name, SigExt) + TmpExt, PathFor(name, SigExt), overwrite: true);
    }

    private string PathFor(string name, string ext) => Path.Combine(_directory, name + ext);
}
