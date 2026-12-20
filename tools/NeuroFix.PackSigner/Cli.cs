using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace NeuroFix.PackSigner;

/// <summary>واجهة سطر الأوامر. منفصلة عن Program لتُختبر دون طرفية حقيقية.</summary>
internal sealed class Cli(TextWriter output, TextWriter error, IPasswordPrompt passwords, TimeProvider time)
{
    public const int ExitOk = 0;
    public const int ExitFailure = 1;
    public const int ExitUsage = 2;
    public const int MinPasswordLength = 12;

    public const string PrivateKeyFileName = "private.key.pem";
    public const string PublicKeyFileName = "public.key.pem";

    private static readonly string[] KeygenOptions = ["--out"];
    private static readonly string[] SignOptions = ["--pack", "--key", "--out"];
    private static readonly string[] VerifyOptions = ["--pack", "--sig", "--pub"];
    private static readonly string[] BumpOptions = ["--pack"];
    private static readonly string[] RecipesOptions = ["--pack", "--from"];

    public const string AllowEmptyRecipesFlag = "--allow-empty-recipes";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            output.WriteLine(Messages.Usage);
            return args.Length == 0 ? ExitUsage : ExitOk;
        }

        try
        {
            string command = args[0];
            var rest = args.Skip(1).ToList();

            // خيار بلا قيمة، للأمر sign فقط.
            bool allowEmptyRecipes = false;
            if (command == "sign")
            {
                int flags = rest.RemoveAll(a => string.Equals(a, AllowEmptyRecipesFlag, StringComparison.Ordinal));
                if (flags > 1)
                {
                    throw new UsageException(Messages.DuplicateOption(AllowEmptyRecipesFlag));
                }

                allowEmptyRecipes = flags == 1;
            }

            Dictionary<string, string> options = ParseOptions(rest.ToArray());
            return command switch
            {
                "keygen" => Keygen(Require(options, "--out", KeygenOptions)),
                "sign" => Sign(options, allowEmptyRecipes),
                "recipes" => Recipes(options),
                "verify" => Verify(options),
                "bump" => Bump(Require(options, "--pack", BumpOptions)),
                _ => UsageError(Messages.UnknownCommand(command)),
            };
        }
        catch (UsageException ex)
        {
            return UsageError(ex.Message);
        }
        catch (PackSignerException ex)
        {
            error.WriteLine(ex.Message);
            return ExitFailure;
        }
    }

    private int Keygen(string outDirectory)
    {
        string directory = Path.GetFullPath(outDirectory);
        if (IsInsideGitWorkTree(directory))
        {
            throw new PackSignerException(Messages.OutputInsideGitRepo);
        }

        string privatePath = Path.Combine(directory, PrivateKeyFileName);
        string publicPath = Path.Combine(directory, PublicKeyFileName);
        if (File.Exists(privatePath) || File.Exists(publicPath))
        {
            throw new PackSignerException(Messages.KeyFilesExist);
        }

        char[] password = passwords.Read(Messages.PromptNewPassword);
        char[] confirm = [];
        try
        {
            if (password.Length < MinPasswordLength)
            {
                throw new PackSignerException(Messages.PasswordTooShort(MinPasswordLength));
            }

            confirm = passwords.Read(Messages.PromptConfirmPassword);
            if (!password.AsSpan().SequenceEqual(confirm))
            {
                throw new PackSignerException(Messages.PasswordsDoNotMatch);
            }

            GeneratedKey key = PackCrypto.GenerateKey(password);
            Guard(directory, () => Directory.CreateDirectory(directory));
            WriteNewFile(privatePath, key.PrivateKeyPem, ownerOnly: true);
            WriteNewFile(publicPath, key.PublicKeyPem, ownerOnly: false);

            output.WriteLine(Messages.KeyCreated(directory));
            output.WriteLine(Messages.KeyIdLine(key.KeyId));
            output.WriteLine(Messages.TrustedKeysHeader);
            output.WriteLine(
                $"new TrustedKey(\"{key.KeyId}\", Convert.FromBase64String(\"{Convert.ToBase64String(key.SubjectPublicKeyInfo)}\")),");
            output.WriteLine();
            output.WriteLine(Messages.KeygenBackupReminder);
            return ExitOk;
        }
        finally
        {
            Array.Clear(password);
            Array.Clear(confirm);
        }
    }

    private int Sign(Dictionary<string, string> options, bool allowEmptyRecipes)
    {
        string[] allowed = SignOptions;
        string packPath = Require(options, "--pack", allowed);
        string keyPath = Require(options, "--key", allowed);
        string outPath = Require(options, "--out", allowed);

        if (string.Equals(Path.GetFullPath(packPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new PackSignerException(Messages.SigWouldOverwritePack);
        }

        // نقرأ البايتات مرة واحدة ونوقّع تلك النسخة نفسها، فلا يتغير شيء بين التحقق والتوقيع.
        byte[] pack = ReadBytes(packPath);
        PackInfo info = PackFormat.Inspect(pack);
        int version = info.Version;

        // حزمة بلا وصفات = لا إصلاحات على الأجهزة؛ لا تُوقَّع إلا بقرار صريح.
        if (info.RecipeCount == 0 && !allowEmptyRecipes)
        {
            throw new PackSignerException(Messages.EmptyRecipesRefused);
        }

        string keyPem = ReadText(keyPath);

        char[] password = passwords.Read(Messages.PromptPassword);
        try
        {
            using var key = PackCrypto.LoadPrivateKey(keyPem, password);
            string sigJson = PackCrypto.Sign(pack, key);
            string keyId = PackCrypto.ComputeKeyId(key.ExportSubjectPublicKeyInfo());
            WriteReplace(outPath, Utf8NoBom.GetBytes(sigJson));
            output.WriteLine(Messages.Signed(Path.GetFullPath(outPath), version, keyId));
            return ExitOk;
        }
        finally
        {
            Array.Clear(password);
        }
    }

    private int Verify(Dictionary<string, string> options)
    {
        string[] allowed = VerifyOptions;
        string packPath = Require(options, "--pack", allowed);
        string sigPath = Require(options, "--sig", allowed);
        string pubPath = Require(options, "--pub", allowed);

        byte[] pack = ReadBytes(packPath);
        string sigJson = ReadText(sigPath);
        byte[] spki = PackCrypto.LoadPublicKey(ReadText(pubPath));

        SignatureCheck result = PackCrypto.Verify(pack, sigJson, spki);
        if (result != SignatureCheck.Valid)
        {
            error.WriteLine(result switch
            {
                SignatureCheck.Malformed => Messages.SignatureMalformed,
                SignatureCheck.KeyMismatch => Messages.SignatureKeyMismatch,
                _ => Messages.SignatureInvalid,
            });
            return ExitFailure;
        }

        // التوقيع صحيح؛ نتحقق أيضاً من الصيغة حتى لا يُعتمد ملف موقّع لكنه غير صالح.
        int version = PackFormat.Validate(pack);
        output.WriteLine(Messages.SignatureValid);
        output.WriteLine(Messages.KeyIdLine(PackCrypto.ComputeKeyId(spki)));
        output.WriteLine(Messages.PackVersionLine(version));
        return ExitOk;
    }

    private int Bump(string packPath)
    {
        byte[] pack = ReadBytes(packPath);
        (byte[] json, int oldVersion, int newVersion) = PackFormat.Bump(pack, time.GetUtcNow());
        WriteReplace(packPath, json);
        output.WriteLine(Messages.Bumped(oldVersion, newVersion));
        output.WriteLine(Messages.BumpResignReminder);
        return ExitOk;
    }

    private int Recipes(Dictionary<string, string> options)
    {
        string packPath = Require(options, "--pack", RecipesOptions);
        string fromPath = Require(options, "--from", RecipesOptions);

        byte[] pack = ReadBytes(packPath);
        byte[] export = ReadBytes(fromPath);
        (byte[] json, RecipesSummary summary) = PackFormat.ReplaceRecipes(pack, export);
        WriteReplace(packPath, json);

        output.WriteLine(Messages.RecipesReplaced(summary.Total, summary.Active, summary.Approved));
        output.WriteLine(Messages.SuspensionsMerged(summary.SuspendedAdded, summary.SuspendedTotal));
        foreach (string id in summary.AlsoSuspended)
        {
            output.WriteLine(Messages.RecipeAlsoSuspended(id));
        }

        output.WriteLine(Messages.RecipesResignReminder);
        return ExitOk;
    }

    private int UsageError(string message)
    {
        error.WriteLine(message);
        error.WriteLine();
        error.WriteLine(Messages.Usage);
        return ExitUsage;
    }

    private static Dictionary<string, string> ParseOptions(ReadOnlySpan<string> args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i];
            // أي محاولة لتمرير كلمة المرور معاملاً تُرفض صراحةً.
            if (name.Contains("pass", StringComparison.OrdinalIgnoreCase) || name is "-p" or "--pw")
            {
                throw new UsageException(Messages.PasswordOptionRefused);
            }

            if (!name.StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException(Messages.UnknownOption(name));
            }

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException(Messages.MissingValue(name));
            }

            if (!options.TryAdd(name, args[++i]))
            {
                throw new UsageException(Messages.DuplicateOption(name));
            }
        }

        return options;
    }

    private static string Require(Dictionary<string, string> options, string name, string[] allowed)
    {
        foreach (string key in options.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw new UsageException(Messages.UnknownOption(key));
            }
        }

        return options.TryGetValue(name, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new UsageException(Messages.MissingOption(name));
    }

    private static bool IsInsideGitWorkTree(string directory)
    {
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
        {
            string git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] ReadBytes(string path)
    {
        if (!File.Exists(path))
        {
            throw new PackSignerException(Messages.FileNotFound(path));
        }

        return Guard(path, () =>
        {
            var info = new FileInfo(path);
            if (info.Length > PackFormat.MaxPackBytes)
            {
                throw new PackSignerException(Messages.PackTooLarge);
            }

            return File.ReadAllBytes(path);
        });
    }

    private static string ReadText(string path)
    {
        byte[] bytes = ReadBytes(path);
        try
        {
            return Utf8NoBom.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new PackSignerException(Messages.FileError(path, "UTF-8"));
        }
    }

    /// <summary>
    /// إنشاء ملف جديد فقط (لا استبدال). المفتاح الخاص يُقيَّد بالمستخدم الحالي وحده:
    /// على ويندوز بقائمة صلاحيات محمية (بلا وراثة من المجلد) فيها المستخدم الحالي فقط،
    /// وعلى لينكس/ماك بصلاحية 600.
    /// </summary>
    private static void WriteNewFile(string path, string content, bool ownerOnly)
    {
        if (ownerOnly && OperatingSystem.IsWindows())
        {
            WriteNewOwnerOnlyFileWindows(path, content);
            return;
        }

        var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (ownerOnly && !OperatingSystem.IsWindows())
        {
            fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        Guard(path, () =>
        {
            using var stream = new FileStream(path, fileOptions);
            stream.Write(Utf8NoBom.GetBytes(content));
            stream.Flush(flushToDisk: true);
        });
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WriteNewOwnerOnlyFileWindows(string path, string content)
    {
        try
        {
            using var stream = new FileInfo(path).Create(
                FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, CurrentUserOnlySecurity(path));
            stream.Write(Utf8NoBom.GetBytes(content));
            stream.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PackSignerException(Messages.FileError(path, ex.Message));
        }
    }

    /// <summary>صلاحيات ملف: المستخدم الحالي فقط، تحكم كامل، بلا أي صلاحية موروثة من المجلد.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static FileSecurity CurrentUserOnlySecurity(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new PackSignerException(Messages.FileError(path, "no user SID"));
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }

    /// <summary>كتابة ذرّية: ملف مؤقت ثم نقل، فلا يبقى ملف نصف مكتوب عند أي انقطاع.</summary>
    private static void WriteReplace(string path, byte[] content)
    {
        string full = Path.GetFullPath(path);
        string temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
        Guard(path, () =>
        {
            try
            {
                File.WriteAllBytes(temp, content);
                File.Move(temp, full, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        });
    }

    private static void Guard(string path, Action action) => Guard(path, () => { action(); return 0; });

    private static T Guard<T>(string path, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PackSignerException(Messages.FileError(path, ex.Message));
        }
    }

    private sealed class UsageException(string message) : Exception(message);
}
