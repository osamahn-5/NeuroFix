using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NeuroFix.PackSigner;

internal sealed record GeneratedKey(string PrivateKeyPem, string PublicKeyPem, string KeyId, byte[] SubjectPublicKeyInfo);

internal enum SignatureCheck { Valid, Malformed, KeyMismatch, BadSignature }

/// <summary>
/// التشفير وفق «صيغة التوقيع الثابتة» في خطة م2:
/// ECDSA P-256 + SHA-256 على بايتات pack.json كما هي، توقيع IEEE P1363 (r||s، 64 بايت) بترميز Base64،
/// داخل pack.sig بصيغة {"keyId":"&lt;8 hex&gt;","alg":"ES256","sig":"&lt;base64&gt;"}،
/// وkeyId = أول 8 حروف hex (صغيرة) من SHA-256 للمفتاح العام بصيغة SubjectPublicKeyInfo DER.
/// </summary>
internal static class PackCrypto
{
    public const string Algorithm = "ES256";
    public const int SignatureLength = 64;
    public const int Pbkdf2Iterations = 600_000;
    public const int KeyIdLength = 8;

    // بادئة SubjectPublicKeyInfo لمفتاح P-256 غير مضغوط: (id-ecPublicKey, prime256v1) ثم BIT STRING بطول 66.
    // المقارنة على البايتات تعمل بالطريقة نفسها على كل أنظمة التشغيل.
    private static readonly byte[] P256SpkiPrefix = Convert.FromHexString(
        "3059301306072A8648CE3D020106082A8648CE3D030107034200");
    private const int P256SpkiLength = 91;

    private const string EncryptedPrivateKeyLabel = "ENCRYPTED PRIVATE KEY";
    private const string PublicKeyLabel = "PUBLIC KEY";

    public static GeneratedKey GenerateKey(ReadOnlySpan<char> password)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, Pbkdf2Iterations);
        string privatePem = ecdsa.ExportEncryptedPkcs8PrivateKeyPem(password, pbe);
        byte[] spki = ecdsa.ExportSubjectPublicKeyInfo();
        return new GeneratedKey(privatePem, ecdsa.ExportSubjectPublicKeyInfoPem(), ComputeKeyId(spki), spki);
    }

    public static string ComputeKeyId(ReadOnlySpan<byte> subjectPublicKeyInfo) =>
        Convert.ToHexStringLower(SHA256.HashData(subjectPublicKeyInfo))[..KeyIdLength];

    /// <summary>يفتح مفتاحاً خاصاً مشفّراً فقط (يرفض غير المشفّر) ويتأكد أنه P-256.</summary>
    public static ECDsa LoadPrivateKey(string pem, ReadOnlySpan<char> password)
    {
        if (!HasSinglePem(pem, EncryptedPrivateKeyLabel))
        {
            throw new PackSignerException(Messages.KeyNotEncrypted);
        }

        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromEncryptedPem(pem, password);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            ecdsa.Dispose();
            throw new PackSignerException(Messages.WrongPasswordOrBadKey);
        }

        if (!IsP256(ecdsa.ExportSubjectPublicKeyInfo()))
        {
            ecdsa.Dispose();
            throw new PackSignerException(Messages.NotP256);
        }

        return ecdsa;
    }

    /// <summary>يقرأ مفتاحاً عاماً (PUBLIC KEY) فقط ويعيد بايتات SubjectPublicKeyInfo.</summary>
    public static byte[] LoadPublicKey(string pem)
    {
        if (!HasSinglePem(pem, PublicKeyLabel))
        {
            throw new PackSignerException(Messages.PublicKeyInvalid);
        }

        using var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromPem(pem);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new PackSignerException(Messages.PublicKeyInvalid);
        }

        byte[] spki = ecdsa.ExportSubjectPublicKeyInfo();
        return IsP256(spki) ? spki : throw new PackSignerException(Messages.NotP256);
    }

    /// <summary>يوقّع البايتات كما هي، ثم يتحقق من التوقيع بمفتاح عام مستقل قبل إعادته.</summary>
    public static string Sign(ReadOnlySpan<byte> packJson, ECDsa privateKey)
    {
        byte[] spki = privateKey.ExportSubjectPublicKeyInfo();
        if (!IsP256(spki))
        {
            throw new PackSignerException(Messages.NotP256);
        }

        byte[] signature = privateKey.SignData(
            packJson, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        string sigJson = SerializeSignature(ComputeKeyId(spki), signature);
        if (Verify(packJson, sigJson, spki) != SignatureCheck.Valid)
        {
            throw new PackSignerException(Messages.SelfVerifyFailed);
        }

        return sigJson;
    }

    public static SignatureCheck Verify(ReadOnlySpan<byte> packJson, string sigJson, byte[] subjectPublicKeyInfo)
    {
        if (!TryParseSignature(sigJson, out string keyId, out byte[] signature))
        {
            return SignatureCheck.Malformed;
        }

        if (!string.Equals(keyId, ComputeKeyId(subjectPublicKeyInfo), StringComparison.Ordinal))
        {
            return SignatureCheck.KeyMismatch;
        }

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, out _);
        bool ok = ecdsa.VerifyData(
            packJson, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return ok ? SignatureCheck.Valid : SignatureCheck.BadSignature;
    }

    /// <summary>يكتب pack.sig بترتيب ثابت للحقول: keyId ثم alg ثم sig، دون مسافات.</summary>
    public static string SerializeSignature(string keyId, byte[] signature)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("keyId", keyId);
            writer.WriteString("alg", Algorithm);
            writer.WriteString("sig", Convert.ToBase64String(signature));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>تحليل صارم: ثلاث خصائص نصية بالضبط، دون تكرار، وخوارزمية ES256، وتوقيع 64 بايتاً.</summary>
    public static bool TryParseSignature(string sigJson, out string keyId, out byte[] signature)
    {
        keyId = string.Empty;
        signature = [];
        string? id = null, alg = null, sig = null;
        try
        {
            using var doc = JsonDocument.Parse(sigJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                string value = property.Value.GetString()!;
                switch (property.Name)
                {
                    case "keyId" when id is null: id = value; break;
                    case "alg" when alg is null: alg = value; break;
                    case "sig" when sig is null: sig = value; break;
                    default: return false; // خاصية غير معروفة أو مكرّرة
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        if (id is null || alg is null || sig is null
            || !string.Equals(alg, Algorithm, StringComparison.Ordinal)
            || !IsLowerHex(id, KeyIdLength))
        {
            return false;
        }

        byte[] decoded = new byte[SignatureLength + 3];
        if (!Convert.TryFromBase64String(sig, decoded, out int written) || written != SignatureLength)
        {
            return false;
        }

        keyId = id;
        signature = decoded[..SignatureLength];
        return true;
    }

    private static bool IsP256(ReadOnlySpan<byte> spki) =>
        spki.Length == P256SpkiLength && spki.StartsWith(P256SpkiPrefix);

    private static bool IsLowerHex(string value, int length)
    {
        if (value.Length != length)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>يتأكد أن النص يحوي كتلة PEM واحدة بالعنوان المطلوب تماماً.</summary>
    private static bool HasSinglePem(string text, string label)
    {
        if (!PemEncoding.TryFind(text, out PemFields fields))
        {
            return false;
        }

        bool labelOk = text.AsSpan()[fields.Label].SequenceEqual(label.AsSpan());
        bool single = !PemEncoding.TryFind(text.AsSpan()[fields.Location.End..], out _);
        return labelOk && single;
    }
}
