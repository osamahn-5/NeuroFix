using NeuroFix.Core.Recipes;

namespace NeuroFix.PackSigner;

/// <summary>كل رسائل الأداة الموجّهة للمطوّر، بالعربية الفصحى.</summary>
internal static class Messages
{
    public const string Usage =
        """
        أداة توقيع حزم المعرفة لتطبيق «نورو فيكس».

        الأوامر:
          keygen --out <مجلد>
              يولّد مفتاح توقيع جديداً (P-256). يُحفظ المفتاح الخاص مشفّراً بكلمة مرور تُطلب منك مرتين.
          sign --pack <pack.json> --key <private.key.pem> --out <pack.sig>
              يتحقق من صحة الحزمة، ثم يوقّعها كما هي بايتاً ببايت، ثم يتحقق من التوقيع قبل حفظه.
          verify --pack <pack.json> --sig <pack.sig> --pub <public.key.pem>
              يتحقق من أن التوقيع صحيح وأنه صادر عن هذا المفتاح العام.
          bump --pack <pack.json>
              يزيد رقم الإصدار واحداً ويحدّث تاريخ الإنشاء. بعده يجب التوقيع من جديد.
          recipes --pack <pack.json> --from <export.json>
              يستبدل وصفات الحزمة بالوصفات المعتمدة المصدَّرة من لوحة المطوّر، ويضيف الوصفات الموقوفة
              إلى قائمة الإيقاف. تُفحص كل وصفة قبل الكتابة. بعده: bump ثم sign ثم الرفع.

        خيار إضافي للأمر sign:
          --allow-empty-recipes
              يسمح بتوقيع حزمة بلا وصفات. انتبه: حزمة بلا وصفات تعني ألا تُنفَّذ أي إصلاحات على الأجهزة.

        ملاحظة: لا تُقبل كلمة المرور معاملاً في سطر الأوامر حتى لا تُحفظ في سجل الأوامر.
        """;

    public const string PasswordOptionRefused =
        "لا تُقبل كلمة المرور معاملاً في سطر الأوامر حتى لا تُحفظ في سجل الأوامر. ستُطلب منك عند الحاجة.";

    public const string PromptNewPassword = "أدخل كلمة مرور جديدة لحماية المفتاح الخاص: ";
    public const string PromptConfirmPassword = "أعد إدخال كلمة المرور للتأكيد: ";
    public const string PromptPassword = "أدخل كلمة مرور المفتاح الخاص: ";
    public const string PasswordsDoNotMatch = "كلمتا المرور غير متطابقتين. لم يُنشأ أي مفتاح.";
    public const string NeedsInteractiveConsole =
        "تتطلب كلمة المرور نافذة أوامر تفاعلية. شغّل الأداة مباشرة من الطرفية.";
    public const string KeyNotEncrypted =
        "ملف المفتاح الخاص غير مشفّر أو ليس بالصيغة المتوقعة (ENCRYPTED PRIVATE KEY). لن يُستخدم.";
    public const string WrongPasswordOrBadKey =
        "تعذّر فتح المفتاح الخاص: كلمة المرور غير صحيحة أو الملف تالف.";
    public const string NotP256 = "المفتاح ليس من نوع ECDSA P-256. هذه الأداة لا تقبل إلا P-256.";
    public const string PublicKeyInvalid = "ملف المفتاح العام غير صالح (يُتوقع PUBLIC KEY بصيغة PEM).";

    public const string SelfVerifyFailed =
        "فشل التحقق الذاتي من التوقيع بعد إنشائه. لم يُكتب أي ملف.";
    public const string SignatureMalformed = "ملف التوقيع غير صالح أو لا يطابق الصيغة المعتمدة.";
    public const string SignatureKeyMismatch = "التوقيع صادر عن مفتاح آخر غير هذا المفتاح العام.";
    public const string SignatureInvalid = "التوقيع غير صحيح: الحزمة عُدّلت بعد التوقيع أو التوقيع تالف.";
    public const string SignatureValid = "التوقيع صحيح.";

    public const string PackEmpty = "ملف الحزمة فارغ.";
    public const string PackTooLarge = "ملف الحزمة أكبر من الحد المسموح (5 ميغابايت).";
    public const string PackHasBom =
        "ملف الحزمة يبدأ بعلامة ترتيب البايتات (BOM). احفظه بترميز UTF-8 دون BOM.";
    public const string PackNotJson = "ملف الحزمة ليس JSON صالحاً.";
    public const string PackDuplicateProperty = "ملف الحزمة يحتوي خاصية مكرّرة داخل الكائن نفسه.";
    public const string PackNotObject = "يجب أن يكون جذر الحزمة كائن JSON.";
    public const string PackBadFormat = "قيمة format يجب أن تساوي 1.";
    public const string PackBadVersion = "قيمة version يجب أن تكون عدداً صحيحاً موجباً.";
    public const string PackBadCreatedAt = "قيمة createdAt يجب أن تكون تاريخاً بصيغة ISO 8601.";
    public const string PackBadMinAppVersion = "قيمة minAppVersion يجب أن تكون رقم إصدار مثل 0.1.0.";
    public const string PackBadRules = "قيمة rules يجب أن تكون مصفوفة كائنات.";
    public const string PackBadRecipes = "قيمة recipes يجب أن تكون مصفوفة.";
    public const string PackBadSuspended =
        "قيمة suspended يجب أن تكون كائناً فيه brickIds وrecipeIds فقط، وكلاهما مصفوفة نصوص غير فارغة.";
    public const string PackBadNotes = "قيمة notes يجب أن تكون نصاً أو null.";
    public const string PackVersionOverflow = "بلغ رقم الإصدار الحد الأقصى ولا يمكن زيادته.";
    public const string EmptyRecipesRefused =
        "الحزمة لا تحتوي أي وصفة، أي أن الأجهزة لن تنفّذ أي إصلاح بعد تثبيتها. لم يُوقَّع شيء. "
        + "إن كان هذا مقصوداً فأعد الأمر مع الخيار --allow-empty-recipes.";

    public const string ExportNotJson = "ملف التصدير ليس JSON صالحاً (أو يبدأ بعلامة BOM).";
    public const string ExportDuplicateProperty = "ملف التصدير يحتوي خاصية مكرّرة داخل الكائن نفسه.";
    public const string ExportBadShape =
        "ملف التصدير يجب أن يكون كائناً فيه recipes (مصفوفة) وsuspendedRecipeIds (مصفوفة) كما تصدّره لوحة المطوّر.";
    public const string ExportBadSuspended = "قائمة suspendedRecipeIds في ملف التصدير تحتوي معرّفاً غير صالح.";
    public const string RecipesResignReminder =
        "لم يتغير رقم الإصدار. الخطوات التالية: bump ثم sign ثم رفع الحزمة من لوحة المطوّر.";

    public const string KeyFilesExist =
        "يوجد مفتاح في هذا المجلد مسبقاً. لن يُستبدل حتى لا يضيع مفتاحك الحالي. اختر مجلداً آخر.";
    public const string OutputInsideGitRepo =
        "المجلد المختار داخل مستودع git. المفتاح الخاص لا يدخل أي مستودع أبداً. اختر مجلداً خارجه.";
    public const string SigWouldOverwritePack = "مسار ملف التوقيع هو نفسه مسار الحزمة.";

    public const string KeygenBackupReminder =
        """
        مهم:
          - احفظ نسخة احتياطية من private.key.pem في مكان آمن خارج الجهاز (مثل ذاكرة USB في مكان مغلق).
          - لا ترفع المفتاح الخاص إلى GitHub أو السيرفر أبداً، ولا ترسله لأحد.
          - لا تنسَ كلمة المرور: لا يمكن استرجاعها، ومن دونها لا يمكن استخدام المفتاح.
        """;
    public const string BumpResignReminder = "تذكير: التوقيع القديم لم يعد صالحاً. وقّع الحزمة من جديد بالأمر sign.";

    public static string PasswordTooShort(int min) =>
        $"كلمة المرور قصيرة. يجب ألا تقل عن {Num(min)} حرفاً.";

    public static string UnknownCommand(string command) => $"أمر غير معروف: {command}";
    public static string UnknownOption(string option) => $"خيار غير معروف: {option}";
    public static string MissingOption(string option) => $"الخيار {option} مطلوب.";
    public static string MissingValue(string option) => $"الخيار {option} يحتاج إلى قيمة.";
    public static string DuplicateOption(string option) => $"الخيار {option} مكرّر.";
    public static string FileNotFound(string path) => $"الملف غير موجود: {path}";
    public static string FileError(string path, string detail) => $"تعذّر الوصول إلى الملف: {path} ({detail})";
    public static string PackMissingProperty(string name) => $"الخاصية المطلوبة غير موجودة في الحزمة: {name}";
    public static string PackUnknownProperty(string name) => $"خاصية غير معروفة في الحزمة (الصيغة 1): {name}";

    public static string KeyCreated(string directory) => $"أُنشئ المفتاح في: {directory}";
    public static string KeyIdLine(string keyId) => $"معرّف المفتاح (keyId): {keyId}";
    public const string TrustedKeysHeader = "الصق السطر التالي في TrustedKeys.cs:";
    public static string Signed(string path, int version, string keyId) =>
        $"وُقّعت الحزمة (الإصدار {Num(version)}) بالمفتاح {keyId} وحُفظ التوقيع في: {path}";
    public static string Bumped(int oldVersion, int newVersion) =>
        $"رُفع رقم الإصدار من {Num(oldVersion)} إلى {Num(newVersion)}.";
    public static string PackVersionLine(int version) => $"إصدار الحزمة: {Num(version)}";

    public static string PackBadRecipe(int index, RecipeRejectReason reason) =>
        $"الوصفة رقم {Num(index + 1)} في الحزمة غير صالحة: {Reason(reason)}";

    public static string PackDuplicateRecipe(string id) => $"الوصفة {id} مكرّرة في الحزمة.";

    public static string ExportBadRecipe(int index, RecipeRejectReason reason) =>
        $"الوصفة رقم {Num(index + 1)} في ملف التصدير غير صالحة: {Reason(reason)}. لم يُكتب أي ملف.";

    public static string ExportDuplicateRecipe(string id) => $"الوصفة {id} مكرّرة في ملف التصدير. لم يُكتب أي ملف.";

    public static string ExportUnknownProperty(string name) => $"خاصية غير معروفة في ملف التصدير: {name}";

    public static string RecipesReplaced(int total, int active, int approved) =>
        $"استُبدلت وصفات الحزمة: {Num(total)} وصفة ({Num(active)} منشورة، و{Num(approved)} معتمدة ضمن Canary).";

    public static string SuspensionsMerged(int added, int total) =>
        $"أُضيف {Num(added)} معرّف إلى قائمة الوصفات الموقوفة، فأصبح فيها {Num(total)}.";

    public static string RecipeAlsoSuspended(string id) =>
        $"تنبيه: الوصفة {id} معتمدة في ملف التصدير لكنها ما زالت في قائمة الإيقاف داخل الحزمة، فلن تُنفَّذ. "
        + "أزلها من suspended.recipeIds يدوياً إن كانت أُعيد اعتمادها.";

    private static string Reason(RecipeRejectReason reason) => reason switch
    {
        RecipeRejectReason.UnknownField => "تحتوي حقلاً غير معروف",
        RecipeRejectReason.BadTemplate => "قالب معامل غير صالح (يجب أن يملأ القالب القيمة كاملة)",
        RecipeRejectReason.BadStatus => "الحالة يجب أن تكون Approved مع canaryPercent من 5 أو 25 أو 100، أو Active بلا canaryPercent",
        RecipeRejectReason.LimitsExceeded => "تتجاوز أحد الحدود المسموحة (عدد الخطوات أو الطول أو العتبة)",
        _ => "بنيتها لا تطابق العقد",
    };

    private static string Num(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>خطأ متوقَّع برسالة جاهزة للعرض للمطوّر.</summary>
internal sealed class PackSignerException(string message) : Exception(message);
