using System.Text;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Core.Tests.Knowledge;

public class PackVerifierTests
{
    [Fact]
    public void Valid_pack_verifies()
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5, suspendedBrick: "perf.clean_temp");

        var result = PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], installedVersion: 1, PackJson.AppVersion);

        Assert.True(result.Ok);
        Assert.Equal(PackRejectReason.None, result.Reason);
        Assert.NotNull(result.Pack);
        Assert.Equal(5, result.Pack.Version);
        Assert.Equal(1, result.Pack.Format);
        Assert.Single(result.Pack.Rules);
        Assert.Equal(["perf.clean_temp"], result.Pack.Suspended.BrickIds);
        Assert.Equal("اختبار", result.Pack.Notes);
    }

    [Theory]
    [InlineData("\"suspended\": { \"brickIds\": [ \"perf.clean_temp\" ], \"recipeIds\": [],", "\"suspended\": { \"brickIds\": [ \"perf.clean_temp\" ], \"brickIds\": [], \"recipeIds\": [],")]
    [InlineData("\"id\":\"perf.disk_full\",", "\"id\":\"perf.disk_full\",\"id\":\"perf.other\",")]
    [InlineData("\"weight\":1.0}", "\"weight\":1.0,\"weight\":0.0}")]
    [InlineData("\"recipes\": [],", "\"recipes\": [ { \"id\": \"r1\", \"steps\": [ { \"brick\": \"a\", \"brick\": \"b\" } ] } ],")]
    public void Duplicate_keys_rejected_at_any_depth(string find, string replace)
    {
        using var signer = new TestSigner();
        var text = Encoding.UTF8.GetString(PackJson.Make(version: 5, suspendedBrick: "perf.clean_temp"));
        Assert.Contains(find, text, StringComparison.Ordinal);
        var pack = Encoding.UTF8.GetBytes(text.Replace(find, replace, StringComparison.Ordinal));

        var result = PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], installedVersion: 1, PackJson.AppVersion);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.Malformed, result.Reason);
        Assert.Null(result.Pack);
    }

    [Fact]
    public void One_byte_change_fails()
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5);
        var sig = signer.Sign(pack);

        // كل موضع: تغيير بايت واحد في أي مكان يُبطل التوقيع.
        for (var i = 0; i < pack.Length; i += 7)
        {
            var tampered = (byte[])pack.Clone();
            tampered[i] ^= 0x01;
            var result = PackVerifier.Verify(tampered, sig, [signer.Trusted], 1, PackJson.AppVersion);
            Assert.False(result.Ok);
            Assert.Equal(PackRejectReason.BadSignature, result.Reason);
            Assert.Null(result.Pack);
        }

        // وإضافة مسافة في النهاية (إعادة تنسيق) تُبطله كذلك.
        var spaced = pack.Concat(" "u8.ToArray()).ToArray();
        Assert.Equal(PackRejectReason.BadSignature, PackVerifier.Verify(spaced, sig, [signer.Trusted], 1, PackJson.AppVersion).Reason);
    }

    [Fact]
    public void Unknown_key_rejected()
    {
        using var trusted = new TestSigner();
        using var attacker = new TestSigner();
        var pack = PackJson.Make(version: 5);

        var result = PackVerifier.Verify(pack, attacker.Sign(pack), [trusted.Trusted], 1, PackJson.AppVersion);
        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.UnknownKey, result.Reason);

        // مهاجم يزوّر keyId المفتاح الموثوق مع توقيعه هو: يفشل التوقيع.
        var forged = attacker.Sign(pack).Replace(attacker.KeyId, trusted.KeyId, StringComparison.Ordinal);
        Assert.Equal(PackRejectReason.BadSignature, PackVerifier.Verify(pack, forged, [trusted.Trusted], 1, PackJson.AppVersion).Reason);

        // مفتاح في القائمة بمعرّف لا يطابق بايتاته (سوء إعداد) لا يُستخدم.
        var mislabeled = new TrustedKey(attacker.KeyId, trusted.Trusted.SubjectPublicKeyInfo);
        Assert.Equal(PackRejectReason.UnknownKey, PackVerifier.Verify(pack, forged, [mislabeled], 1, PackJson.AppVersion).Reason);

        // قائمة فارغة (الوضع الحالي في TrustedKeys) = لا شيء يُقبل.
        Assert.Equal(PackRejectReason.UnknownKey, PackVerifier.Verify(pack, trusted.Sign(pack), TrustedKeys.All, 1, PackJson.AppVersion).Reason);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Older_or_equal_version_rejected(int installed)
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 4);

        var result = PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], installed, PackJson.AppVersion);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.OlderVersion, result.Reason);
        Assert.Null(result.Pack);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"format\":1,\"version\":5")]
    [InlineData("[]")]
    [InlineData("{\"format\":1,\"version\":5,\"createdAt\":\"2026-12-13T00:00:00Z\",\"minAppVersion\":\"0.1.0\"}")]
    [InlineData("{\"format\":1,\"version\":5,\"createdAt\":\"x\",\"minAppVersion\":\"0.1.0\",\"rules\":[]}")]
    [InlineData("{\"format\":1,\"version\":5,\"version\":9,\"createdAt\":\"2026-12-13T00:00:00Z\",\"minAppVersion\":\"0.1.0\",\"rules\":[]}")]
    [InlineData("{\"format\":1,\"version\":5,\"createdAt\":\"2026-12-13T00:00:00Z\",\"minAppVersion\":\"0.1.0\",\"rules\":[{\"id\":\"broken\"}]}")]
    [InlineData("{\"format\":1,\"version\":5,\"createdAt\":\"2026-12-13T00:00:00Z\",\"minAppVersion\":\"0.1.0\",\"rules\":[],\"suspended\":{\"brickIds\":[1]}}")]
    public void Malformed_json_rejected_without_throw(string json)
    {
        using var signer = new TestSigner();
        var pack = Encoding.UTF8.GetBytes(json);

        // حتى لو كان موقّعاً بمفتاح موثوق، المحتوى المعطوب يُرفض دون استثناء.
        var result = PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], 1, PackJson.AppVersion);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.Malformed, result.Reason);
        Assert.Null(result.Pack);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("{}")]
    [InlineData("{\"keyId\":\"zzzzzzzz\",\"alg\":\"ES256\",\"sig\":\"AAAA\"}")]
    [InlineData("{\"keyId\":\"00000000\",\"alg\":\"RS256\",\"sig\":\"AAAA\"}")]
    [InlineData("{\"keyId\":\"00000000\",\"alg\":\"ES256\",\"sig\":\"not base64!\"}")]
    [InlineData("{\"keyId\":\"00000000\",\"alg\":\"ES256\",\"sig\":\"AAAA\"}")]
    public void Malformed_signature_file_rejected_without_throw(string sigJson)
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5);

        var result = PackVerifier.Verify(pack, sigJson, [signer.Trusted], 1, PackJson.AppVersion);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.Malformed, result.Reason);
    }

    [Fact]
    public void Der_signature_rejected()
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5);
        // توقيع بصيغة DER (طوله ليس 64) مرفوض كصيغة.
        var der = new byte[70];
        var sig = $"{{\"keyId\":\"{signer.KeyId}\",\"alg\":\"ES256\",\"sig\":\"{Convert.ToBase64String(der)}\"}}";

        Assert.Equal(PackRejectReason.Malformed, PackVerifier.Verify(pack, sig, [signer.Trusted], 1, PackJson.AppVersion).Reason);
    }

    [Fact]
    public void Unsupported_format_rejected()
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5, format: 2);

        var result = PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], 1, PackJson.AppVersion);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.UnsupportedFormat, result.Reason);
    }

    [Theory]
    [InlineData("0.3.0", "0.2.0")]
    [InlineData("1.0", "0.9.9")]
    [InlineData("0.2.1", "0.2.0-beta")]
    [InlineData("0.1.0", "not-a-version")]
    public void App_too_old_rejected(string minAppVersion, string appVersion)
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5, minAppVersion: minAppVersion);

        var result = PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], 1, appVersion);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.AppTooOld, result.Reason);
    }

    [Theory]
    [InlineData("0.2.0", "0.2.0")]
    [InlineData("0.2", "0.2.0")]
    [InlineData("0.1.0", "0.2.0-beta+abc")]
    public void Same_or_newer_app_accepted(string minAppVersion, string appVersion)
    {
        using var signer = new TestSigner();
        var pack = PackJson.Make(version: 5, minAppVersion: minAppVersion);

        Assert.True(PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], 1, appVersion).Ok);
    }

    [Fact]
    public void Pack_with_utf8_bom_verifies()
    {
        using var signer = new TestSigner();
        var pack = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(PackJson.Make(version: 5)).ToArray();

        Assert.True(PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], 1, PackJson.AppVersion).Ok);
    }

    [Fact]
    public void Key_id_is_first_8_hex_of_spki_sha256()
    {
        using var signer = new TestSigner();
        var spki = signer.Trusted.SubjectPublicKeyInfo;
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(spki))[..8];

        Assert.Equal(expected, signer.KeyId);
        Assert.Matches("^[0-9a-f]{8}$", signer.KeyId);
    }
}
