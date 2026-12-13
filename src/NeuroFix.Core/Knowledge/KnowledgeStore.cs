using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NeuroFix.Core.Knowledge;

/// <summary>
/// يدير حزمة المعرفة على القرص: «الحالية» و«السابقة»، والمضمّنة كحد أدنى.
/// كل حزمة تُقرأ من القرص يُعاد التحقق من توقيعها في كل تشغيل (القرص ليس مصدر ثقة).
/// لا يرمي استثناءً بسبب القرص أو بيانات الشبكة.
/// <para>
/// منع الإرجاع (rollback): يُحفظ أعلى إصدار ثُبّت فعلاً في <c>state.json</c>، ونسخة احتياطية
/// من آخر حزمة موثّقة (<c>lastgood.*</c>). أي حزمة على القرص أقل من الأعلى تُرفض. إن لم يبقَ
/// على القرص ما يساوي الأعلى، تُستخدم المضمّنة مع **اتحاد** قوائم الإيقاف من كل حزمة موقّعة
/// صالحة على القرص (الإيقاف لا يضيف قدرة، فدمجه آمن).
/// </para>
/// </summary>
public sealed class KnowledgeStore : ISuspensionSource
{
    private const string CurrentName = "current";
    private const string PreviousName = "previous";
    private const string LastGoodName = "lastgood";
    private const string StateFile = "state.json";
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
    private int _highestInstalled; // أعلى إصدار ثُبّت على هذا الجهاز (من state.json)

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

        _highestInstalled = ReadHighest();

        // المرشّحات الموقّعة الصالحة على القرص (يجب أن تكون أحدث من المضمّنة؛ تحديث التطبيق
        // يجلب مضمّنة أحدث من حزمة قديمة على القرص).
        var candidates = new List<(KnowledgePack Pack, byte[] Bytes, string Sig)>();
        foreach (var name in new[] { CurrentName, LastGoodName, PreviousName })
        {
            if (TryLoadFromDisk(name, out var pack, out var bytes, out var sig))
            {
                candidates.Add((pack, bytes, sig));
            }
        }

        // الأحدث أولاً، ولا يُقبل ما هو أقل من أعلى إصدار ثُبّت سابقاً.
        var best = candidates
            .Where(c => c.Pack.Version >= _highestInstalled)
            .OrderByDescending(c => c.Pack.Version)
            .FirstOrDefault();
        if (best.Pack is not null)
        {
            _current = best.Pack;
            _currentBytes = best.Bytes;
            _currentSig = best.Sig;
            if (best.Pack.Version > _highestInstalled)
            {
                _highestInstalled = best.Pack.Version;
                TryWriteHighest(_highestInstalled);
            }
        }
        else if (candidates.Count > 0)
        {
            // حُذفت الحزمة الأحدث (أو استُبدلت بأقدم): لا نعود لمحتوى أقدم، بل للمضمّنة
            // مع الإبقاء على كل إيقاف موقّع رأيناه (فشل آمن).
            _current = _baseline with { Suspended = Union(_baseline.Suspended, candidates.Select(c => c.Pack.Suspended)) };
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
            // في الوضع المتدهور (الفعّالة أقدم من أعلى ما ثُبّت) يُقبل إعادة تثبيت الإصدار الأعلى نفسه،
            // وإلا فيجب أن تكون أحدث من الحالية ومن أعلى ما ثُبّت.
            var floor = _current.Version >= _highestInstalled ? _current.Version : _highestInstalled - 1;
            var result = PackVerifier.Verify(packJson, sigJson, _keys, floor, _appVersion);
            if (!result.Ok || result.Pack is null)
            {
                return result;
            }

            Persist(packJson, sigJson, result.Pack.Version);
            _highestInstalled = Math.Max(_highestInstalled, result.Pack.Version);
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
    // 4) نسخة احتياطية «lastgood»، 5) تسجيل أعلى إصدار في state.json.
    private void Persist(byte[] packJson, string sigJson, int version)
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

            WriteTmp(LastGoodName, packJson, sigJson);
            Promote(LastGoodName);
            WriteHighest(Math.Max(_highestInstalled, version));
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

    private static Suspensions Union(Suspensions first, IEnumerable<Suspensions> rest)
    {
        var all = rest.Prepend(first).ToList();
        return new Suspensions(
            all.SelectMany(s => s.BrickIds).Distinct(StringComparer.Ordinal).ToList(),
            all.SelectMany(s => s.RecipeIds).Distinct(StringComparer.Ordinal).ToList());
    }

    private int ReadHighest()
    {
        try
        {
            var path = Path.Combine(_directory, StateFile);
            if (!File.Exists(path) || new FileInfo(path).Length > 4096)
            {
                return 0;
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("highestVersion", out var v)
                && v.TryGetInt32(out var n) && n > 0
                ? n
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return 0;
        }
    }

    private void WriteHighest(int version)
    {
        var path = Path.Combine(_directory, StateFile);
        var json = "{\"highestVersion\":" + version.ToString(CultureInfo.InvariantCulture) + "}";
        File.WriteAllText(path + TmpExt, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(path + TmpExt, path, overwrite: true);
    }

    private void TryWriteHighest(int version)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            WriteHighest(version);
        }
        catch (IOException)
        {
            // لا بأس: يُكتب عند التثبيت التالي.
        }
        catch (UnauthorizedAccessException)
        {
            // كذلك.
        }
    }
}
