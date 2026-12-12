# المرحلة 0: الأساس — خطة التنفيذ

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**الهدف:** هيكل حل .NET يُبنى ويُختبر آلياً على ويندوز في GitHub، مع العقود المشتركة لمحرك التشخيص ومكتبة الإصلاحات، وواجهة هيكلية عربية داكنة، وسجل تدقيق SQLite، وأساس أمان المستودع.

**المعمارية:** مكتبات `net10.0` متعددة المنصات (Core, Data, Presentation) تحمل المنطق والاختبارات؛ تطبيق WinUI 3 غير محزَّم (`net10.0-windows10.0.19041.0`) يحمل الواجهة فقط. كل التحقق يتم في GitHub Actions على `windows-latest` لأن بيئة الوكلاء لا تملك .NET.

**التقنيات:** .NET 10، C#، WinUI 3 (Windows App SDK)، xUnit، Microsoft.Data.Sqlite، GitHub Actions.

**المواصفات:** `docs/superpowers/specs/2026-12-12-neurofix-design.md`

## القيود العامة

- كل التواصل والتقارير والتعليقات المهمة ونصوص الواجهة **بالعربية**؛ أسماء الكود بالإنجليزية.
- لا مفاتيح أو أسرار في المستودع أبداً.
- الإصلاحات فقط عبر لبنات `IFixBrick` المسجّلة؛ لا تنفيذ أوامر نصية حرة، لا PowerShell مبني من مدخلات.
- بيانات الجهاز ومخرجات الذكاء الاصطناعي غير موثوقة دائماً.
- `Nullable` مفعّل، `TreatWarningsAsErrors=true`.
- إصدارات الحزم مركزية في `Directory.Packages.props` فقط.
- الدعم: ويندوز 10 (22H2) و11، 64-بت.
- **التحقق:** لا يوجد .NET في بيئة الوكيل. كل مهمة: ادفع فرعك، افتح PR إلى `main`، وانتظر نجاح فحص `ci` على PR (عبر `pull_request_read` بطريقة `get_status`/`get_check_runs`). خطوات «شغّل الاختبار» = نتيجة CI.
- `PROGRESS.md` يحدّثه المنسّق فقط (لتجنّب التعارض بين الوكلاء).
- عند الدفع: `git -c push.negotiate=true push -u origin <branch>`. إن ظهر HTTP 429: انتظر 5 ثوانٍ وأعد مرة واحدة فقط.

## محور المراجعة

1. **خطة إصلاح من الذكاء الاصطناعي بلبنة غير معروفة أو بمعاملات زائدة/ناقصة** ← تُرفض الخطة كاملة بمفتاح خطأ واضح، ولا تُنفّذ أي خطوة منها (Task 2).
2. **معامل نصي يحمل محاولة حقن** (`; rm`، `&&`، `\n`، أحرف تحكم، نص طويل جداً) ← يُرفض حتى لو لم يكن للمعامل Pattern (Task 2).
3. **خطة فارغة أو أكثر من 20 خطوة** ← تُرفض (Task 2).
4. **سجل التدقيق يُفتح على ملف غير موجود/مجلد غير موجود، أو يُستدعى قبل التهيئة** ← يُنشئ المجلد والجدول تلقائياً، ولا يفقد إدخالات عند إعادة الفتح (Task 4).
5. **مفتاح نص موجود في العربية ومفقود في الإنجليزية (أو العكس)** ← يفشل الاختبار (Task 3).

---

## الملفات

```
.editorconfig  .gitignore  global.json  Directory.Build.props  Directory.Packages.props
NeuroFix.slnx   README.md   PROGRESS.md
.github/workflows/ci.yml   .github/dependabot.yml   SECURITY.md
src/NeuroFix.Core/            Contracts/*.cs, Fixes/*.cs        (Task 1 هيكل، Task 2 محتوى)
src/NeuroFix.Data/            SqliteAuditLog.cs                 (Task 4)
src/NeuroFix.Presentation/    NavigationCatalog.cs              (Task 3)
src/NeuroFix.App/             WinUI 3 shell                     (Task 3)
tests/NeuroFix.Core.Tests/    (Task 1 هيكل، Task 2)
tests/NeuroFix.Data.Tests/    (Task 4)
tests/NeuroFix.Presentation.Tests/ (Task 3)
```

## التوازي

- **Task 1** أولاً (المنسّق).
- بعدها **بالتوازي:** Task 2 (Opus) · Task 3 (Sonnet) · Task 5 (Haiku).
- **Task 4** (Sonnet) بعد دمج Task 2 (يحتاج `IAuditLog` و`AuditEntry`).
- ملكية الملفات: Task 2 = `src/NeuroFix.Core/**`, `tests/NeuroFix.Core.Tests/**`. Task 3 = `src/NeuroFix.App/**`, `src/NeuroFix.Presentation/**`, `tests/NeuroFix.Presentation.Tests/**`، وسطر `Microsoft.WindowsAppSDK` في `Directory.Packages.props`، وإضافة مشاريعه إلى `NeuroFix.slnx`، وخطوة بناء App (x64) في `.github/workflows/ci.yml` إن لزم. Task 5 = `.github/dependabot.yml`, `SECURITY.md`, قسم الأمان في `README.md`. لا أحد غيرهم يلمس هذه الملفات في نفس الدفعة.

---

### Task 1: هيكل الحل والبناء الآلي (المنسّق)

**الملفات:** إنشاء `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.gitignore`, `NeuroFix.slnx`, `src/NeuroFix.Core/NeuroFix.Core.csproj`, `tests/NeuroFix.Core.Tests/NeuroFix.Core.Tests.csproj`, `tests/NeuroFix.Core.Tests/SmokeTests.cs`, `.github/workflows/ci.yml`, `README.md`, `PROGRESS.md`.

**Interfaces:**
- Produces: مشروع `NeuroFix.Core` (net10.0، RootNamespace `NeuroFix.Core`)، مشروع اختبار xUnit يُشغَّل بـ `dotnet test`، فحص CI باسم `ci` يعمل على push إلى `main` وعلى كل PR.

- [ ] كتابة `SmokeTests.Solution_builds()` بـ `Assert.True(true)`.
- [ ] `ci.yml`: `windows-latest`، `actions/setup-dotnet@v4` (`global-json-file: global.json`)، `dotnet restore`، `dotnet build -c Release --no-restore`، `dotnet test -c Release --no-build`.
- [ ] الدفع إلى `main` والتأكد أن CI أخضر.

---

### Task 2: العقود المشتركة ومكتبة الإصلاحات (Opus — حساس أمنياً)

**الملفات:**
- إنشاء: `src/NeuroFix.Core/Contracts/{Enums.cs, Evidence.cs, Cause.cs, IScanner.cs, IFixBrick.cs, FixPlan.cs, IAuditLog.cs}`
- إنشاء: `src/NeuroFix.Core/Fixes/{FixParameterValidator.cs, FixRegistry.cs, FixPlanValidator.cs}`
- اختبار: `tests/NeuroFix.Core.Tests/{FixParameterValidatorTests.cs, FixRegistryTests.cs, FixPlanValidatorTests.cs}`

**Interfaces (Produces — كل المراحل اللاحقة تعتمد عليها حرفياً):**
```csharp
namespace NeuroFix.Core.Contracts;
public enum FixLevel { Safe = 0, Medium = 1, Sensitive = 2 }
public enum Severity { Info, Low, Medium, High, Critical }
public enum SectionId { Performance, Gaming, Network, Hardware, Apps, Updates }
public enum ScanDepth { Light, Deep }
public enum ParamType { String, Int, Bool, Enum }

public sealed record Evidence(string Id, SectionId Section, string Kind, string Summary,
    IReadOnlyDictionary<string, string> Data, DateTimeOffset ObservedAt);   // دائماً غير موثوقة
public sealed record Cause(string Id, string TitleKey, double Confidence /*0..1*/, Severity Impact,
    IReadOnlyList<string> EvidenceIds, IReadOnlyList<string> SuggestedBrickIds);
public interface IScanner { SectionId Section { get; }
    Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct); }

public sealed record FixParameterSpec(string Name, ParamType Type, bool Required = true,
    IReadOnlyList<string>? AllowedValues = null, string? Pattern = null, int MaxLength = 256);
public sealed record ValidationResult(bool IsValid, string? ErrorKey)
    { public static ValidationResult Ok { get; } ; public static ValidationResult Fail(string key); }
public sealed record Snapshot(string BrickId, DateTimeOffset TakenAt, IReadOnlyDictionary<string, string> State);
public sealed record FixOutcome(bool Succeeded, string MessageKey, IReadOnlyDictionary<string, string>? Details = null);
public interface IFixBrick {
    string Id { get; } FixLevel Level { get; } bool RequiresAdmin { get; }
    IReadOnlyList<FixParameterSpec> Parameters { get; }
    Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct);
    Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct);
    Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct); }
public sealed record FixStep(string BrickId, IReadOnlyDictionary<string, string> Args);
public sealed record FixPlan(string Id, IReadOnlyList<FixStep> Steps, string ReasonKey);
public interface IFixRegistry { bool TryGet(string id, out IFixBrick? brick); IReadOnlyCollection<IFixBrick> All { get; } }

public enum AuditOutcome { Applied, Failed, RolledBack, Skipped, Rejected }
public sealed record AuditEntry(long Id, DateTimeOffset At, string PlanId, string BrickId,
    string ArgsJson, AuditOutcome Outcome, string ReasonKey, string? SnapshotJson);
public interface IAuditLog { Task InitializeAsync(CancellationToken ct);
    Task<long> AppendAsync(AuditEntry entry, CancellationToken ct);      // يتجاهل entry.Id ويعيد المعرّف الجديد
    Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct); } // الأحدث أولاً؛ لا تعديل ولا حذف

namespace NeuroFix.Core.Fixes;
public static class FixParameterValidator {
    public static ValidationResult Validate(IReadOnlyList<FixParameterSpec> specs, IReadOnlyDictionary<string, string> args); }
public sealed class FixRegistry : IFixRegistry { public FixRegistry(IEnumerable<IFixBrick> bricks); } // معرّف مكرر => ArgumentException
public sealed record PlanValidation(bool IsValid, string? ErrorKey, int? StepIndex, FixLevel Level, bool RequiresAdmin);
public static class FixPlanValidator {
    public const int MaxSteps = 20;
    public static PlanValidation Validate(FixPlan plan, IFixRegistry registry); }
```

**مفاتيح الأخطاء (ثابتة):** `param.unknown`, `param.missing`, `param.type`, `param.not_allowed`, `param.pattern`, `param.too_long`, `param.forbidden_chars`, `plan.empty`, `plan.too_many_steps`, `plan.unknown_brick`.

**قواعد `FixParameterValidator`:** اسم غير معرّف ← `param.unknown`؛ مطلوب مفقود ← `param.missing`؛ Int يُقرأ بـ `int.TryParse(..., InvariantCulture)`، Bool يقبل `true`/`false` فقط؛ Enum يجب أن يكون في AllowedValues؛ String مع AllowedValues يجب أن يكون منها؛ Pattern مطابقة كاملة (`^…$`) مع مهلة Regex 100ms؛ أي قيمة أطول من MaxLength ← `param.too_long`؛ **أي قيمة String تحتوي أحرف تحكم (`char.IsControl`) أو أياً من `` ; & | ` $ < > " `` ← `param.forbidden_chars` دائماً** (حتى بدون Pattern).

**قواعد `FixPlanValidator`:** فارغة ← `plan.empty`؛ > 20 ← `plan.too_many_steps`؛ لبنة غير مسجّلة ← `plan.unknown_brick` مع `StepIndex`؛ فشل معاملات ← مفتاح المعامل مع `StepIndex`. عند النجاح: `Level` = أعلى مستوى بين الخطوات، `RequiresAdmin` = أي خطوة تحتاجه. الرفض يشمل الخطة كاملة.

- [ ] كتابة اختبارات (تفشل) تغطي كل قاعدة أعلاه، منها:
  - `Unknown_parameter_is_rejected` ← `param.unknown`
  - `Injection_characters_rejected_without_pattern` مع القيم `"svc; rm -rf"`, `"a && b"`, `"x\ny"`, `"$(calc)"` ← كلها `param.forbidden_chars`
  - `Int_parsing_is_culture_invariant` (`"1,5"` ← `param.type`)
  - `Plan_with_unknown_brick_reports_step_index` (الخطوة 2 ← `StepIndex == 1`)
  - `Plan_level_is_max_of_steps` (Safe + Sensitive ← Sensitive)
  - `Plan_of_21_steps_rejected`, `Empty_plan_rejected`
  - `Registry_rejects_duplicate_ids`
  - استخدم لبنة وهمية `FakeBrick` داخل مشروع الاختبار فقط.
- [ ] دفع الفرع `task/2-contracts`، فتح PR، تأكيد فشل الاختبارات في CI قبل التنفيذ (أو ادفع التنفيذ مباشرة بعد الاختبارات في commit منفصل).
- [ ] التنفيذ حتى ينجح CI.

---

### Task 3: الواجهة الهيكلية العربية (Sonnet)

**الملفات:**
- إنشاء: `src/NeuroFix.Presentation/NeuroFix.Presentation.csproj` (net10.0)، `NavigationCatalog.cs`
- إنشاء: `src/NeuroFix.App/` — مشروع WinUI 3 غير محزّم (`WindowsPackageType=None`, `TargetFramework=net10.0-windows10.0.19041.0`, `Platforms=x64`, `RuntimeIdentifier=win-x64`)؛ `App.xaml`, `MainWindow.xaml`, `Pages/{HomePage, SectionPage, AssistantPage, LogPage, SettingsPage}.xaml`, `Strings/ar-SA/Resources.resw`, `Strings/en-US/Resources.resw`
- اختبار: `tests/NeuroFix.Presentation.Tests/{NavigationCatalogTests.cs, ResourceParityTests.cs}`
- تعديل: `Directory.Packages.props` (سطر `Microsoft.WindowsAppSDK` بأحدث إصدار مستقر — تحقق عبر Context7)، `NeuroFix.slnx`

**Interfaces:**
- Consumes: `SectionId` من Task 2 — **لا تنتظره**: عرّف `NavigationCatalog` بمعرّفات نصية، ولا تشر إلى `NeuroFix.Core`.
- Produces:
```csharp
namespace NeuroFix.Presentation;
public enum NavTarget { Home, Section, Assistant, Log, Settings }
public sealed record NavItem(string Key /* مفتاح نص الواجهة */, string Glyph, NavTarget Target, string? SectionKey);
public static class NavigationCatalog { public static IReadOnlyList<NavItem> Items { get; } }
```
- الترتيب الثابت للمفاتيح: `Nav_Home, Nav_Performance, Nav_Gaming, Nav_Network, Nav_Hardware, Nav_Apps, Nav_Updates, Nav_Assistant, Nav_Log, Nav_Settings`؛ `SectionKey` للأقسام الستة: `Performance, Gaming, Network, Hardware, Apps, Updates`.
- النصوص العربية: الرئيسية، الأداء والتخزين، الألعاب، الشبكة، الحرارة والعتاد، البرامج والانهيارات، التحديثات والتعريفات، المساعد الذكي، السجل، الإعدادات. + `Section_ComingSoon` = «فحص أساسي — التحليل المتقدم قريباً»، `App_Title` = «نورو فيكس».

**قرارات الواجهة:** `NavigationView` جانبي، `RequestedTheme="Dark"`، لون التمييز أزرق/أخضر، `FlowDirection=RightToLeft` عندما تبدأ لغة الواجهة بـ `ar` (الافتراضي العربية)، كل صفحة قسم تعرض العنوان + بطاقة «فحص أساسي — التحليل المتقدم قريباً». لا منطق تشخيص.

- [ ] اختبارات: `Items_are_in_fixed_order` (المفاتيح العشرة بالترتيب)، `Six_sections_have_section_keys`، `Every_key_exists_in_both_languages` (تقرأ ملفي resw من `src/NeuroFix.App/Strings/**` عبر مسار نسبي من جذر المستودع)، `Every_nav_key_has_arabic_text`.
- [ ] التنفيذ، فرع `task/3-shell`، PR، CI أخضر (بناء App ضمن CI).

---

### Task 4: سجل التدقيق SQLite (Sonnet — بعد دمج Task 2)

**الملفات:** إنشاء `src/NeuroFix.Data/NeuroFix.Data.csproj` (net10.0، يشير إلى Core، حزمة `Microsoft.Data.Sqlite`)، `SqliteAuditLog.cs`؛ اختبار `tests/NeuroFix.Data.Tests/SqliteAuditLogTests.cs`.

**Interfaces:**
- Consumes: `IAuditLog`, `AuditEntry`, `AuditOutcome` (Task 2).
- Produces: `public sealed class SqliteAuditLog : IAuditLog { public SqliteAuditLog(string databasePath); }`

**قرارات:** جدول `audit_log(id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL /*ISO-8601 UTC*/, plan_id, brick_id, args_json, outcome TEXT /*اسم الـenum*/, reason_key, snapshot_json NULL)`؛ استعلامات بمعاملات فقط؛ `InitializeAsync` ينشئ المجلد والجدول إن لم يوجدا؛ أي استدعاء قبل التهيئة يهيّئ تلقائياً؛ `RecentAsync` ترتيب `id DESC`؛ `limit` بين 1 و1000 (يُقصّ).

- [ ] اختبارات: `Append_then_recent_returns_newest_first`، `Creates_missing_directory`، `Survives_reopen` (كتابة، إغلاق، فتح كائن جديد، القراءة)، `Works_without_explicit_initialize`، `Args_with_quotes_are_stored_verbatim` (`"x'); DROP TABLE audit_log;--"`)، `Limit_is_clamped`.
- [ ] التنفيذ، فرع `task/4-audit-log`، PR، CI أخضر.

---

### Task 5: أساس أمان المستودع (Haiku)

**الملفات:** إنشاء `.github/dependabot.yml` (nuget + github-actions، أسبوعي)، `SECURITY.md` (عربي: كيف يُبلّغ عن ثغرة، ما الذي يعتبر حساساً)؛ تعديل `README.md` بقسم «الأمان» يشرح للمطوّر خطوات تفعيل: حماية الفرع `main` (يتطلب PR + نجاح `ci`)، Secret scanning، Push protection — كخطوات يدوية بالعربية البسيطة من إعدادات GitHub.

- [ ] كتابة الملفات، فرع `task/5-security`، PR، CI أخضر.
