// صيغة التوقيع (ثابتة، من خطة م2):
//   - التوقيع على بايتات pack.json كما هي تماماً (لا إعادة تنسيق ولا تطبيع).
//   - ECDSA P-256 + SHA-256، بصيغة IEEE P1363 (r||s = 64 بايت).
//   - pack.sig = {"keyId":"<8 hex>","alg":"ES256","sig":"<base64>"}
//   - keyId = أول 8 حروف hex من SHA-256 لبايتات المفتاح العام (SubjectPublicKeyInfo DER).
//
// ترتيب التحقق مقصود: التوقيع أولاً على البايتات الخام، ولا يُحلَّل محتوى الحزمة إلا بعد نجاحه،
// فلا يصل أي JSON غير موقّع إلى المحلّل.

using System.Security.Cryptography;
using System.Text.Json;

namespace NeuroFix.Core.Knowledge;

/// <summary>يتحقق من توقيع حزمة المعرفة وصلاحيتها. لا يرمي استثناءً لأي مدخلات قادمة من الشبكة.</summary>
public static class PackVerifier
{
    /// <summary>أكبر حجم مقبول لـ pack.json (حماية من استنزاف الذاكرة).</summary>
    public const int MaxPackBytes = 4 * 1024 * 1024;

    private const int MaxSigChars = 1024;
    private const int SignatureBytes = 64;
    private const string Algorithm = "ES256";
    private const string P256Oid = "1.2.840.10045.3.1.7";

    // الأسماء التي قد تعيدها مزوّدات التشفير المختلفة (Windows CNG أو OpenSSL) للمنحنى نفسه.
    private static readonly HashSet<string> P256Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "nistP256", "ECDSA_P256", "ECDH_P256", "secp256r1", "prime256v1",
    };

    public static PackVerification Verify(
        ReadOnlySpan<byte> packJson,
        string sigJson,
        IReadOnlyList<TrustedKey> keys,
        int installedVersion,
        string appVersion)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (packJson.IsEmpty || packJson.Length > MaxPackBytes
            || sigJson is null || sigJson.Length > MaxSigChars
            || !TryParseSignature(sigJson, out var keyId, out var signature))
        {
            return PackVerification.Reject(PackRejectReason.Malformed);
        }

        var candidates = keys.Where(k => k?.SubjectPublicKeyInfo is not null
                && string.Equals(ComputeKeyId(k.SubjectPublicKeyInfo), keyId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(k.KeyId, keyId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0)
        {
            return PackVerification.Reject(PackRejectReason.UnknownKey);
        }

        var verified = false;
        foreach (var key in candidates)
        {
            if (VerifySignature(key.SubjectPublicKeyInfo, packJson, signature))
            {
                verified = true;
                break;
            }
        }

        if (!verified)
        {
            return PackVerification.Reject(PackRejectReason.BadSignature);
        }

        // من هنا فقط نثق بالمحتوى.
        var reason = PackParser.TryParse(packJson.ToArray(), out var pack);
        if (reason != PackRejectReason.None || pack is null)
        {
            return PackVerification.Reject(reason == PackRejectReason.None ? PackRejectReason.Malformed : reason);
        }

        var app = AppVersion.TryParse(appVersion);
        var min = AppVersion.TryParse(pack.MinAppVersion);
        if (app is null || min is null || app < min)
        {
            return PackVerification.Reject(PackRejectReason.AppTooOld);
        }

        // منع الإرجاع: الإصدار يجب أن يكون أكبر تماماً من المثبت.
        if (pack.Version <= installedVersion)
        {
            return PackVerification.Reject(PackRejectReason.OlderVersion);
        }

        return PackVerification.Accept(pack);
    }

    /// <summary>keyId = أول 8 حروف hex صغيرة من SHA-256 للمفتاح العام (SPKI DER).</summary>
    public static string ComputeKeyId(ReadOnlySpan<byte> subjectPublicKeyInfo) =>
        Convert.ToHexStringLower(SHA256.HashData(subjectPublicKeyInfo))[..8];

    private static bool TryParseSignature(string sigJson, out string keyId, out byte[] signature)
    {
        keyId = string.Empty;
        signature = [];
        try
        {
            using var doc = JsonDocument.Parse(sigJson, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("keyId", out var kid) || kid.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("alg", out var alg) || alg.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("sig", out var sig) || sig.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var kidText = kid.GetString()!;
            if (kidText.Length != 8 || !kidText.All(char.IsAsciiHexDigit)
                || !string.Equals(alg.GetString(), Algorithm, StringComparison.Ordinal))
            {
                return false;
            }

            var buffer = new byte[SignatureBytes + 3];
            if (!Convert.TryFromBase64String(sig.GetString()!, buffer, out var written) || written != SignatureBytes)
            {
                return false;
            }

            keyId = kidText;
            signature = buffer[..SignatureBytes];
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool VerifySignature(byte[] spki, ReadOnlySpan<byte> data, byte[] signature)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out var read);
            if (read != spki.Length || !IsP256(ecdsa))
            {
                return false;
            }

            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool IsP256(ECDsa ecdsa)
    {
        if (ecdsa.KeySize != 256)
        {
            return false;
        }

        var curve = ecdsa.ExportParameters(includePrivateParameters: false).Curve;
        if (!curve.IsNamed)
        {
            return false;
        }

        return curve.Oid.Value is not null
            ? string.Equals(curve.Oid.Value, P256Oid, StringComparison.Ordinal)
            : curve.Oid.FriendlyName is not null && P256Names.Contains(curve.Oid.FriendlyName);
    }
}
