using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Core.Tests.Knowledge;

/// <summary>مفتاح P-256 يُولَّد داخل الاختبار فقط (لا مفاتيح في المستودع).</summary>
internal sealed class TestSigner : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public TrustedKey Trusted
    {
        get
        {
            var spki = _key.ExportSubjectPublicKeyInfo();
            return new TrustedKey(PackVerifier.ComputeKeyId(spki), spki);
        }
    }

    public string KeyId => Trusted.KeyId;

    public string Sign(byte[] data)
    {
        var sig = _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.Serialize(new { keyId = KeyId, alg = "ES256", sig = Convert.ToBase64String(sig) });
    }

    public void Dispose() => _key.Dispose();
}

internal static class PackJson
{
    public const string AppVersion = "0.2.0";

    private const string Rule = """
        {"id":"perf.disk_full","section":"Performance","titleKey":"Cause_Perf_DiskFull","impact":"High","minScore":0.9,
         "conditions":[{"evidenceKind":"disk.volume","field":"usedPercent","op":"Gte","value":"90","weight":1.0}],
         "suggestedBrickIds":["perf.clean_temp"]}
        """;

    public static byte[] Make(int version, int format = 1, string minAppVersion = "0.1.0", string? suspendedBrick = null)
    {
        var bricks = suspendedBrick is null ? "" : "\"" + suspendedBrick + "\"";
        var json = $$"""
            {
              "format": {{format}},
              "version": {{version}},
              "createdAt": "2026-12-13T00:00:00Z",
              "minAppVersion": "{{minAppVersion}}",
              "rules": [ {{Rule}} ],
              "recipes": [],
              "suspended": { "brickIds": [ {{bricks}} ], "recipeIds": [] },
              "notes": "اختبار"
            }
            """;
        return Encoding.UTF8.GetBytes(json);
    }
}
