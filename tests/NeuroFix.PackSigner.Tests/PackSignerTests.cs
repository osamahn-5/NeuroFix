using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NeuroFix.PackSigner.Tests;

public sealed class PackSignerTests : IDisposable
{
    private const string WrongPassword = "this is not the password";
    private static readonly string[] SigPropertyOrder = ["keyId", "alg", "sig"];
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string KeyDir => _dir.File("keys");

    private string PrivatePath => Path.Combine(KeyDir, Cli.PrivateKeyFileName);

    private string PublicPath => Path.Combine(KeyDir, Cli.PublicKeyFileName);

    private string WritePack(string json, string name = "pack.json")
    {
        string path = _dir.File(name);
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(json));
        return path;
    }

    private void Keygen()
    {
        var run = new CliRun(new FakePasswordPrompt(Packs.Password, Packs.Password));
        Assert.Equal(Cli.ExitOk, run.Run("keygen", "--out", KeyDir));
    }

    private int Sign(string pack, string sig, string password)
    {
        var run = new CliRun(new FakePasswordPrompt(password));
        // الحزمة التجريبية بلا وصفات، فيلزم السماح الصريح (انظر PackSignerRecipesTests).
        return run.Run("sign", "--pack", pack, "--key", PrivatePath, "--out", sig, Cli.AllowEmptyRecipesFlag);
    }

    private static int VerifyCli(string pack, string sig, string pub) =>
        new CliRun(new FakePasswordPrompt()).Run("verify", "--pack", pack, "--sig", sig, "--pub", pub);

    [Fact]
    public void Private_key_file_is_restricted_to_current_user()
    {
        Keygen();
        if (OperatingSystem.IsWindows())
        {
            AssertWindowsOwnerOnly(PrivatePath);
        }
        else
        {
            AssertUnixOwnerOnly(PrivatePath);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void AssertWindowsOwnerOnly(string path)
    {
        var acl = new FileInfo(path).GetAccessControl();
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        var rules = acl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(System.Security.Principal.SecurityIdentifier))
            .Cast<System.Security.AccessControl.FileSystemAccessRule>()
            .ToList();
        Assert.True(acl.AreAccessRulesProtected);
        Assert.NotEmpty(rules);
        Assert.All(rules, r =>
        {
            Assert.Equal(me.User?.Value, r.IdentityReference.Value);
            Assert.False(r.IsInherited);
            Assert.Equal(System.Security.AccessControl.AccessControlType.Allow, r.AccessControlType);
        });
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void AssertUnixOwnerOnly(string path) =>
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

    [Fact]
    public void Keygen_then_sign_then_verify()
    {
        var run = new CliRun(new FakePasswordPrompt(Packs.Password, Packs.Password));
        Assert.Equal(Cli.ExitOk, run.Run("keygen", "--out", KeyDir));

        string privatePem = File.ReadAllText(PrivatePath);
        Assert.Contains("-----BEGIN ENCRYPTED PRIVATE KEY-----", privatePem, StringComparison.Ordinal);
        Assert.DoesNotContain("-----BEGIN PRIVATE KEY-----", privatePem, StringComparison.Ordinal);
        Assert.Contains("-----BEGIN PUBLIC KEY-----", File.ReadAllText(PublicPath), StringComparison.Ordinal);
        Assert.Contains("new TrustedKey(\"", run.Out.ToString(), StringComparison.Ordinal);

        string pack = WritePack(Packs.Valid);
        string sig = _dir.File("pack.sig");
        Assert.Equal(Cli.ExitOk, Sign(pack, sig, Packs.Password));
        Assert.Equal(Cli.ExitOk, VerifyCli(pack, sig, PublicPath));
    }

    [Fact]
    public void Wrong_password_fails()
    {
        Keygen();
        string pack = WritePack(Packs.Valid);
        string sig = _dir.File("pack.sig");

        Assert.Equal(Cli.ExitFailure, Sign(pack, sig, WrongPassword));
        Assert.False(File.Exists(sig));
    }

    [Fact]
    public void Signature_matches_PackVerifier_format()
    {
        Keygen();
        string pack = WritePack(Packs.Valid);
        string sig = _dir.File("pack.sig");
        Assert.Equal(Cli.ExitOk, Sign(pack, sig, Packs.Password));

        using var doc = JsonDocument.Parse(File.ReadAllText(sig));
        var props = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(SigPropertyOrder, props);
        Assert.Equal("ES256", doc.RootElement.GetProperty("alg").GetString());

        using var pub = ECDsa.Create();
        pub.ImportFromPem(File.ReadAllText(PublicPath));
        byte[] spki = pub.ExportSubjectPublicKeyInfo();

        string keyId = doc.RootElement.GetProperty("keyId").GetString()!;
        Assert.Matches("^[0-9a-f]{8}$", keyId);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(spki))[..8], keyId);

        byte[] signature = Convert.FromBase64String(doc.RootElement.GetProperty("sig").GetString()!);
        Assert.Equal(64, signature.Length);

        // تحقق مستقل كما سيفعل PackVerifier: البايتات كما هي، SHA-256، صيغة P1363.
        byte[] packBytes = File.ReadAllBytes(pack);
        Assert.True(pub.VerifyData(packBytes, signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Fact]
    public void One_byte_change_fails_verify()
    {
        Keygen();
        string pack = WritePack(Packs.Valid);
        string sig = _dir.File("pack.sig");
        Assert.Equal(Cli.ExitOk, Sign(pack, sig, Packs.Password));

        byte[] bytes = File.ReadAllBytes(pack);
        int index = Array.IndexOf(bytes, (byte)'3');
        bytes[index] = (byte)'4';
        File.WriteAllBytes(pack, bytes);

        Assert.Equal(Cli.ExitFailure, VerifyCli(pack, sig, PublicPath));
    }

    [Fact]
    public void Verify_with_other_key_reports_mismatch()
    {
        Keygen();
        string pack = WritePack(Packs.Valid);
        string sig = _dir.File("pack.sig");
        Assert.Equal(Cli.ExitOk, Sign(pack, sig, Packs.Password));

        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string otherPub = _dir.File("other.pub.pem");
        File.WriteAllText(otherPub, other.ExportSubjectPublicKeyInfoPem());

        var run = new CliRun(new FakePasswordPrompt());
        Assert.Equal(Cli.ExitFailure, run.Run("verify", "--pack", pack, "--sig", sig, "--pub", otherPub));
        Assert.Contains(Messages.SignatureKeyMismatch, run.Err.ToString(), StringComparison.Ordinal);
    }

    public static TheoryData<string> InvalidPacks() => new()
    {
        "not json at all",
        "[1, 2, 3]",
        Packs.Valid.Replace("\"format\": 1", "\"format\": 2", StringComparison.Ordinal),
        Packs.Valid.Replace("\"version\": 3,", string.Empty, StringComparison.Ordinal),
        Packs.Valid.Replace("\"version\": 3", "\"version\": 0", StringComparison.Ordinal),
        Packs.Valid.Replace("\"version\": 3", "\"version\": 3.5", StringComparison.Ordinal),
        Packs.Valid.Replace("\"version\": 3,", "\"version\": 3, \"version\": 9,", StringComparison.Ordinal),
        Packs.Valid.Replace("\"recipes\": []", "\"recipes\": {}", StringComparison.Ordinal),
        Packs.Valid.Replace("\"createdAt\": \"2026-12-13T00:00:00Z\"", "\"createdAt\": \"أمس\"", StringComparison.Ordinal),
        Packs.Valid.Replace("\"notes\"", "\"extra\": 1, \"notes\"", StringComparison.Ordinal),
        Packs.Valid.Replace("\"recipeIds\": []", "\"recipeIds\": [\"\"]", StringComparison.Ordinal),
        Packs.Valid.Replace("\"recipes\": [],", "\"recipes\": [], // تعليق", StringComparison.Ordinal),
        "﻿" + Packs.Valid,
    };

    [Theory]
    [MemberData(nameof(InvalidPacks))]
    public void Refuses_invalid_pack_json(string json)
    {
        Keygen();
        string pack = WritePack(json);
        string sig = _dir.File("pack.sig");

        var prompt = new FakePasswordPrompt(Packs.Password);
        var run = new CliRun(prompt);
        Assert.Equal(Cli.ExitFailure, run.Run("sign", "--pack", pack, "--key", PrivatePath, "--out", sig));
        Assert.False(File.Exists(sig));
        Assert.Equal(0, prompt.Calls); // يُرفض قبل طلب كلمة المرور
    }

    [Fact]
    public void Bump_increments_version()
    {
        string pack = WritePack(Packs.Valid);
        var now = new DateTimeOffset(2026, 12, 20, 8, 30, 15, TimeSpan.FromHours(3));
        var run = new CliRun(new FakePasswordPrompt(), now);

        Assert.Equal(Cli.ExitOk, run.Run("bump", "--pack", pack));

        byte[] bytes = File.ReadAllBytes(pack);
        Assert.Equal(4, PackFormat.Validate(bytes));
        string text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.Contains("حزمة تجريبية", text, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(bytes);
        Assert.Equal("2026-12-20T05:30:15Z", doc.RootElement.GetProperty("createdAt").GetString());
        Assert.Equal("perf.high_cpu", doc.RootElement.GetProperty("rules")[0].GetProperty("id").GetString());

        // تنسيق ثابت: إعادة الزيادة تعطي النتيجة نفسها باستثناء الرقم.
        Assert.Equal(Cli.ExitOk, run.Run("bump", "--pack", pack));
        string again = File.ReadAllText(pack);
        Assert.Equal(text.Replace("\"version\": 4", "\"version\": 5", StringComparison.Ordinal), again);
    }

    [Fact]
    public void Private_key_uses_aes256_and_600k_iterations()
    {
        Keygen();
        byte[] der = PemDer(File.ReadAllText(PrivatePath));

        // EncryptedPrivateKeyInfo ::= SEQUENCE { AlgorithmIdentifier(PBES2), OCTET STRING }
        var outer = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
        var algorithm = outer.ReadSequence();
        Assert.Equal("1.2.840.113549.1.5.13", algorithm.ReadObjectIdentifier()); // PBES2
        var pbes2 = algorithm.ReadSequence();
        var kdf = pbes2.ReadSequence();
        Assert.Equal("1.2.840.113549.1.5.12", kdf.ReadObjectIdentifier()); // PBKDF2
        var kdfParams = kdf.ReadSequence();
        kdfParams.ReadOctetString(); // salt
        Assert.True(kdfParams.TryReadInt32(out int iterations));
        Assert.True(iterations >= 600_000);
        var cipher = pbes2.ReadSequence();
        Assert.Equal("2.16.840.1.101.3.4.1.42", cipher.ReadObjectIdentifier()); // AES-256-CBC
    }

    [Fact]
    public void Keygen_refuses_to_overwrite_existing_key()
    {
        Keygen();
        string before = File.ReadAllText(PrivatePath);

        var prompt = new FakePasswordPrompt(Packs.Password, Packs.Password);
        Assert.Equal(Cli.ExitFailure, new CliRun(prompt).Run("keygen", "--out", KeyDir));
        Assert.Equal(before, File.ReadAllText(PrivatePath));
        Assert.Equal(0, prompt.Calls);
    }

    [Fact]
    public void Keygen_rejects_mismatched_or_short_password()
    {
        var mismatch = new CliRun(new FakePasswordPrompt(Packs.Password, Packs.Password + "x"));
        Assert.Equal(Cli.ExitFailure, mismatch.Run("keygen", "--out", KeyDir));
        Assert.False(File.Exists(PrivatePath));

        var tooShort = new CliRun(new FakePasswordPrompt("short", "short"));
        Assert.Equal(Cli.ExitFailure, tooShort.Run("keygen", "--out", KeyDir));
        Assert.False(File.Exists(PrivatePath));
    }

    [Fact]
    public void Keygen_refuses_git_work_tree()
    {
        Directory.CreateDirectory(_dir.File(".git"));
        var run = new CliRun(new FakePasswordPrompt(Packs.Password, Packs.Password));
        Assert.Equal(Cli.ExitFailure, run.Run("keygen", "--out", KeyDir));
        Assert.False(File.Exists(PrivatePath));
    }

    [Theory]
    [InlineData("--password")]
    [InlineData("--pass")]
    [InlineData("-p")]
    public void Password_option_is_refused(string option)
    {
        var prompt = new FakePasswordPrompt();
        var run = new CliRun(prompt);
        Assert.Equal(Cli.ExitUsage, run.Run("sign", "--pack", "p.json", option, "secret", "--out", "x.sig"));
        Assert.Contains(Messages.PasswordOptionRefused, run.Err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Unencrypted_or_non_p256_key_is_refused()
    {
        string pack = WritePack(Packs.Valid);
        string sig = _dir.File("pack.sig");

        using var plain = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string plainPath = _dir.File("plain.pem");
        File.WriteAllText(plainPath, plain.ExportPkcs8PrivateKeyPem());
        var run1 = new CliRun(new FakePasswordPrompt(Packs.Password));
        Assert.Equal(Cli.ExitFailure, run1.Run("sign", "--pack", pack, "--key", plainPath, "--out", sig, Cli.AllowEmptyRecipesFlag));
        Assert.Contains(Messages.KeyNotEncrypted, run1.Err.ToString(), StringComparison.Ordinal);

        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        string p384Path = _dir.File("p384.pem");
        File.WriteAllText(p384Path, p384.ExportEncryptedPkcs8PrivateKeyPem(Packs.Password,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)));
        var run2 = new CliRun(new FakePasswordPrompt(Packs.Password));
        Assert.Equal(Cli.ExitFailure, run2.Run("sign", "--pack", pack, "--key", p384Path, "--out", sig, Cli.AllowEmptyRecipesFlag));
        Assert.Contains(Messages.NotP256, run2.Err.ToString(), StringComparison.Ordinal);

        Assert.False(File.Exists(sig));
    }

    [Fact]
    public void Malformed_signature_files_are_rejected()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] pack = Packs.ValidBytes();
        byte[] spki = key.ExportSubjectPublicKeyInfo();
        string good = PackCrypto.Sign(pack, key);
        Assert.Equal(SignatureCheck.Valid, PackCrypto.Verify(pack, good, spki));

        string keyId = PackCrypto.ComputeKeyId(spki);
        string sig64 = Convert.ToBase64String(new byte[64]);
        string[] bad =
        [
            "{}",
            $"{{\"keyId\":\"{keyId}\",\"alg\":\"ES384\",\"sig\":\"{sig64}\"}}",
            $"{{\"keyId\":\"{keyId.ToUpperInvariant()}X\",\"alg\":\"ES256\",\"sig\":\"{sig64}\"}}",
            $"{{\"keyId\":\"{keyId}\",\"alg\":\"ES256\",\"sig\":\"{Convert.ToBase64String(new byte[72])}\"}}",
            $"{{\"keyId\":\"{keyId}\",\"alg\":\"ES256\",\"sig\":\"{sig64}\",\"alg\":\"ES256\"}}",
            $"{{\"keyId\":\"{keyId}\",\"alg\":\"ES256\",\"sig\":\"{sig64}\",\"x\":\"y\"}}",
        ];
        foreach (string sig in bad)
        {
            Assert.Equal(SignatureCheck.Malformed, PackCrypto.Verify(pack, sig, spki));
        }
    }

    private static byte[] PemDer(string pem)
    {
        PemFields fields = PemEncoding.Find(pem);
        return Convert.FromBase64String(pem[fields.Base64Data]);
    }
}
