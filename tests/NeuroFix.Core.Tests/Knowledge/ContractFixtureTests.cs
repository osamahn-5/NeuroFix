using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Core.Tests.Knowledge;

/// <summary>
/// اختبار عبر المكوّنات (Task F): حزمة وقّعها مساعد اختبارات السيرفر (WebCrypto) في
/// <c>tests/fixtures/pack-contract</c>، ويتحقق منها السيرفر أيضاً في <c>server/test/integration.test.ts</c>.
/// المفتاح الخاص حُذف بعد التوقيع؛ الملفات ثابتة البايتات (.gitattributes: -text).
/// </summary>
public partial class ContractFixtureTests
{
    [GeneratedRegex("\\A\\{\"keyId\":\"[0-9a-f]{8}\",\"alg\":\"ES256\",\"sig\":\"[A-Za-z0-9+/]{86}==\"\\}\\z")]
    private static partial Regex SigShape();

    private static string FixtureDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "tests", "fixtures", "pack-contract");
    }

    private static (byte[] Pack, string Sig, TrustedKey Key) Load()
    {
        var d = FixtureDir();
        var pack = File.ReadAllBytes(Path.Combine(d, "pack.json"));
        var sig = File.ReadAllText(Path.Combine(d, "pack.sig"), Encoding.UTF8);
        var spki = Convert.FromBase64String(File.ReadAllText(Path.Combine(d, "public.spki.b64")).Trim());
        var keyId = Convert.ToHexStringLower(SHA256.HashData(spki))[..8];
        return (pack, sig, new TrustedKey(keyId, spki));
    }

    [Fact]
    public void Server_signed_fixture_matches_contract_1_exactly()
    {
        var (_, sig, key) = Load();
        Assert.Matches(SigShape(), sig);

        using var doc = JsonDocument.Parse(sig);
        Assert.Equal(["keyId", "alg", "sig"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(key.KeyId, doc.RootElement.GetProperty("keyId").GetString());
        Assert.Equal(64, Convert.FromBase64String(doc.RootElement.GetProperty("sig").GetString()!).Length);
    }

    [Fact]
    public void Server_signed_fixture_verifies_with_PackVerifier()
    {
        var (pack, sig, key) = Load();
        var result = PackVerifier.Verify(pack, sig, [key], installedVersion: 0, appVersion: "0.1.0");

        Assert.True(result.Ok, result.Reason.ToString());
        Assert.NotNull(result.Pack);
        Assert.Equal(7, result.Pack.Version);
        Assert.Equal(["perf.clean_temp"], result.Pack.Suspended.BrickIds);
    }

    [Fact]
    public void Server_signed_fixture_rejected_after_line_ending_change()
    {
        var (pack, sig, key) = Load();
        var crlf = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(pack).Replace("\n", "\r\n", StringComparison.Ordinal));

        var result = PackVerifier.Verify(crlf, sig, [key], installedVersion: 0, appVersion: "0.1.0");

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.BadSignature, result.Reason);
    }
}
