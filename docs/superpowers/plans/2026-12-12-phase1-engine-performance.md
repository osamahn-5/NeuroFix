# المرحلة 1: المحرك + قسم الأداء والتخزين — خطة التنفيذ

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**الهدف:** المستخدم يفتح التطبيق، يرى مؤشر صحة حقيقياً، يفحص الأداء والتخزين، يرى «السبب المرجح» بثقة، يوافق على خطة إصلاح من لبنات المكتبة، تُنفَّذ (مع لقطة وتراجع وسجل)، ويرى قياساً حقيقياً قبل/بعد.

**المعمارية:** المنطق كله في مكتبات قابلة للاختبار (Core: محرك الترجيح، المنفّذ، القياس). الفاحصات واللبنات الخاصة بويندوز في `NeuroFix.Sections.Performance` (`net10.0-windows`). اللبنات التي تحتاج صلاحيات مدير تُنفَّذ فقط داخل `NeuroFix.Elevated` المُشغّل عبر UAC، والذي **يعيد التحقق من الخطة بنفسه** ولا يثق بمن استدعاه. الواجهة تتبع تصميم «شاشات المرحلة 1» المعتمد.

**التقنيات:** .NET 10، WinUI 3، System.Text.Json، xUnit، P/Invoke عبر `LibraryImport`.

**المواصفات:** `docs/superpowers/specs/2026-12-12-neurofix-design.md` (الأقسام 3، 4، 5، 7)، والتصميم المرئي: artifact «نورو فيكس — شاشات المرحلة 1».

## القيود العامة
- كل قيود المرحلة 0 سارية (العربية، لا أسرار، لا أوامر حرة، TreatWarningsAsErrors، الحزم مركزية، `PROGRESS.md` للمنسّق فقط).
- **التحقق:** لا يوجد .NET محلياً. GitHub API يعمل عبر `curl` بدون رمز: نتائج CI عبر `https://api.github.com/repos/osamahn-5/NeuroFix/actions/workflows/451299383/runs?branch=<branch>&per_page=1` ثم `/actions/runs/{id}/jobs` و`/actions/jobs/{id}/logs` (`-L`). كرّر حتى يصبح أخضر.
- أي كود ويندوز فقط: `[SupportedOSPlatform("windows")]` أو مشروع `net10.0-windows`. P/Invoke بـ `LibraryImport` (يتطلب `AllowUnsafeBlocks`).
- **ممنوع** `Process.Start` لأي أداة نظام بمعاملات مبنية من نصوص (powercfg، cmd، powershell). استخدم الـ API مباشرة.
- **حذف الملفات:** فقط داخل مجلدات مسموحة صراحة، ملفات أقدم من 24 ساعة، لا تتبع روابط (reparse points)، لا تحذف المجلد الجذر، تتجاهل الملفات المقفلة بصمت.
- الأرقام المعروضة مقاسة فعلاً؛ ما لم يُقس يُعرض «بانتظار القياس».

## محور المراجعة
1. **مستخدم/برنامج خبيث يشغّل `NeuroFix.Elevated` بخطة معدّلة** ← يعيد التحقق من الخطة كاملة ضد سجله الخاص، يرفض أي لبنة غير مسجلة أو معامل غير صالح، ولا ينفّذ إلا لبنات `RequiresAdmin` (Task 1).
2. **فشل الخطوة 3 من 4** ← تراجع عن 2 ثم 1 بالترتيب العكسي، وتسجيل كل شيء، والخطوة 4 لا تُنفّذ (Task 2).
3. **مجلد مؤقت فيه رابط رمزي/junction يشير إلى `C:\Users`** ← لا يُتبع ولا يُحذف شيء خارجه (Task 5).
4. **قاعدة تشخيص تشير لدليل غير موجود أو بيانات غير رقمية** ← تُتجاهل القاعدة بلا استثناء، ولا ينهار المحرك (Task 3).
5. **قياس واحد متذبذب بعد الإصلاح** ← لا تراجع تلقائي إلا إذا ساءت 3 قياسات فوق العتبة (Task 2).

---

## الملفات والملكية

| المهمة | النموذج | المجلدات المملوكة | يعتمد على |
|---|---|---|---|
| 1 المساعد بصلاحيات مدير | Opus | `src/NeuroFix.Elevated/**`, `tests/NeuroFix.Elevated.Tests/**`, `src/NeuroFix.Core/Execution/ElevationEnvelope.cs` | — |
| 2 منفّذ الخطط والقياس | Sonnet | `src/NeuroFix.Core/Execution/**` (عدا ElevationEnvelope.cs), `src/NeuroFix.Core/Measurement/**`, `tests/NeuroFix.Core.Tests/Execution/**`, `tests/NeuroFix.Core.Tests/Measurement/**` | — |
| 3 محرك الترجيح ومؤشر الصحة | Sonnet | `src/NeuroFix.Core/Diagnosis/**`, `tests/NeuroFix.Core.Tests/Diagnosis/**` | — |
| 4 فاحصات الأداء والتخزين | Sonnet | `src/NeuroFix.Sections.Performance/Scanners/**`, `.../Rules/performance.rules.json`, `tests/NeuroFix.Sections.Performance.Tests/Scanners/**` | — |
| 5 لبنات إصلاح الأداء | Opus | `src/NeuroFix.Sections.Performance/Fixes/**`, `tests/NeuroFix.Sections.Performance.Tests/Fixes/**` | — |
| 6 الواجهة | Sonnet | `src/NeuroFix.App/**`, `src/NeuroFix.Presentation/**`, `tests/NeuroFix.Presentation.Tests/**` | **موافقة صاحب المشروع على التصميم** + 2،3 |
| 7 التجميع والمراجعة الأمنية | Opus | ربط كل شيء + مراجعة | الكل |

- المهام 1–5 **بالتوازي**. Task 4 تنشئ مشروع `NeuroFix.Sections.Performance` وملف csproj الاختبار؛ Task 5 تضيف مجلدها فقط داخله (إن لم يكن المشروع موجوداً بعد في فرعها، تنشئه بنفس الشكل حرفياً — انظر أدناه — ويحل المنسّق التعارض).
- إضافة المشاريع إلى `NeuroFix.slnx`: كل مهمة تضيف سطر مشروعها فقط.

**شكل مشروع `NeuroFix.Sections.Performance` (موحّد):** `net10.0-windows`، `RootNamespace=NeuroFix.Sections.Performance`، `AllowUnsafeBlocks=true`، يشير إلى `NeuroFix.Core`. الاختبارات: `tests/NeuroFix.Sections.Performance.Tests` (`net10.0-windows`).

---

### Task 1: `NeuroFix.Elevated` — المساعد بصلاحيات مدير (Opus، حساس)

**Interfaces — Produces:**
```csharp
namespace NeuroFix.Core.Execution;
// ما يُرسل للمساعد: الخطة فقط. لا أوامر، لا مسارات تنفيذ.
public sealed record ElevationRequest(int Version /*=1*/, FixPlan Plan, string RequestId /*Guid N*/);
public sealed record ElevationStepResult(int StepIndex, string BrickId, AuditOutcome Outcome, string MessageKey, string? SnapshotJson);
public sealed record ElevationResponse(string RequestId, bool Accepted, string? RejectKey, IReadOnlyList<ElevationStepResult> Steps);
public static class ElevationEnvelope {
    public static string Serialize(ElevationRequest r);  public static ElevationRequest? TryDeserialize(string json); // null عند أي خلل، حد 64KB
    public static string Serialize(ElevationResponse r); public static ElevationResponse? TryDeserializeResponse(string json); }
```
```csharp
namespace NeuroFix.Elevated;
public interface IElevatedBrickCatalog { IFixRegistry CreateRegistry(); } // اللبنات المسجلة داخل المساعد فقط
public sealed class ElevatedRunner {
    public ElevatedRunner(IElevatedBrickCatalog catalog, IAuditLog log, TimeProvider time);
    public Task<ElevationResponse> RunAsync(string requestJson, CancellationToken ct); }
```

**قرارات:**
- التشغيل: `NeuroFix.Elevated.exe --request <path> --response <path>`؛ المساران يجب أن يكونا داخل `%LOCALAPPDATA%\NeuroFix\ipc\` (يُرفض غير ذلك، بعد `Path.GetFullPath`)، والملف ≤ 64KB.
- `RunAsync`: فك JSON ← `FixPlanValidator.Validate` ضد سجل المساعد ← رفض إن وُجدت خطوة `RequiresAdmin == false` (`elevated.not_admin_step`) ← تنفيذ عبر `PlanExecutor` من Task 2 **إذا كان مدمجاً**، وإلا تنفيذ تسلسلي بسيط: Capture ← Apply ← عند فشل: Rollback للسابقة عكسياً. كل خطوة تُسجّل في `IAuditLog`.
- مفاتيح الرفض: `elevated.bad_request`, `elevated.bad_path`, `elevated.too_large`, `elevated.not_admin_step` + مفاتيح `FixErrorKeys`.
- `app.manifest` بـ `requireAdministrator`. المشروع `net10.0-windows`، `OutputType=Exe`.
- في هذه المرحلة `IElevatedBrickCatalog` الفعلي يسجّل لبنات Task 5 التي `RequiresAdmin` (يُربط في Task 7؛ الآن واجهة + تنفيذ فارغ).

- [ ] اختبارات (`ElevatedRunnerTests`, `ElevationEnvelopeTests`): `Rejects_malformed_json`, `Rejects_oversized_request`, `Rejects_unknown_brick_and_runs_nothing`, `Rejects_plan_with_non_admin_step`, `Runs_valid_plan_and_logs_each_step`, `Rolls_back_previous_steps_on_failure`, `Roundtrip_preserves_plan`, `Path_outside_ipc_folder_rejected` (لدالة `IpcPaths.IsAllowed(string path, string ipcRoot)`).
- [ ] تنفيذ، فرع `task/p1-1-elevated`، CI أخضر.

### Task 2: منفّذ الخطط والقياس قبل/بعد (Sonnet)

**Interfaces — Produces:**
```csharp
namespace NeuroFix.Core.Execution;
public sealed record StepResult(int StepIndex, string BrickId, AuditOutcome Outcome, string MessageKey);
public sealed record PlanResult(string PlanId, bool Succeeded, bool RolledBack, string? RejectKey, IReadOnlyList<StepResult> Steps);
public sealed class PlanExecutor {
    public PlanExecutor(IFixRegistry registry, IAuditLog log, TimeProvider time);
    public Task<PlanResult> ExecuteAsync(FixPlan plan, CancellationToken ct);           // يتحقق أولاً؛ رفض = لا تنفيذ + سجل Rejected
    public Task<PlanResult> RollbackAsync(string planId, CancellationToken ct); }       // من اللقطات المحفوظة في السجل، عكسياً

namespace NeuroFix.Core.Measurement;
public enum Direction { LowerIsBetter, HigherIsBetter }
public sealed record Metric(string Key, string UnitKey, Direction Direction);
public interface IMetricSampler { Metric Metric { get; } Task<double> SampleAsync(CancellationToken ct); }
public enum Verdict { Improved, NoChange, Worse, Inconclusive }
public sealed record Comparison(Metric Metric, double Before, double After, double ChangePercent, Verdict Verdict);
public static class BeforeAfter {
    public const int Samples = 3; public const double Threshold = 0.10;   // 10%
    public static Task<IReadOnlyList<double>> SampleAsync(IMetricSampler s, int count, TimeSpan gap, TimeProvider t, CancellationToken ct);
    public static Comparison Compare(Metric m, IReadOnlyList<double> before, IReadOnlyList<double> after); }
```
**قرارات:** الحكم بالوسيط (median)؛ `Worse` فقط إذا ساء الوسيط فوق العتبة **وكل** القياسات بعد أسوأ من وسيط قبل؛ أقل من 3 قياسات ← `Inconclusive`. اللقطة تُحفظ JSON في `AuditEntry.SnapshotJson`. لبنة تعيد `RollbackAsync` بـ `fix.not_reversible` تُسجّل `Skipped` ولا تُعتبر فشلاً.

- [ ] اختبارات (FakeBrick قابل للبرمجة): `Rejected_plan_runs_nothing_and_logs_rejected`, `Failure_at_step3_rolls_back_2_then_1_and_skips_4`, `Exception_in_apply_treated_as_failure`, `Rollback_by_plan_id_uses_logged_snapshots_in_reverse`, `Single_noisy_sample_is_not_worse`, `Three_consistently_worse_samples_is_worse`, `Fewer_than_three_samples_inconclusive`, `Higher_is_better_direction_respected`.
- [ ] تنفيذ، فرع `task/p1-2-executor`، CI أخضر.

### Task 3: محرك الترجيح ومؤشر الصحة (Sonnet)

**Interfaces — Produces:**
```csharp
namespace NeuroFix.Core.Diagnosis;
public enum Op { Gt, Gte, Lt, Lte, Eq, Exists }
public sealed record Condition(string EvidenceKind, string Field, Op Op, string? Value, double Weight); // Weight 0..1
public sealed record DiagnosisRule(string Id, SectionId Section, string TitleKey, Severity Impact,
    IReadOnlyList<Condition> Conditions, double MinScore, IReadOnlyList<string> SuggestedBrickIds);
public static class RuleLoader { public static IReadOnlyList<DiagnosisRule> Load(string json); } // قاعدة معطوبة تُتجاهل؛ JSON معطوب كلياً = قائمة فارغة
public static class RuleEngine {
    public static IReadOnlyList<Cause> Evaluate(IReadOnlyList<Evidence> evidence, IReadOnlyList<DiagnosisRule> rules, IFixRegistry registry); }
public enum HealthBand { Excellent, Good, NeedsAttention, Critical }
public sealed record HealthScore(int Score, HealthBand Band, int Issues, int Critical);
public static class HealthCalculator { public static HealthScore Compute(IReadOnlyList<Cause> causes); }
```
**قرارات:** الثقة = مجموع أوزان الشروط المتحققة ÷ مجموع كل الأوزان؛ السبب يظهر إذا الثقة ≥ MinScore. مقارنة الأرقام بـ `double.TryParse(InvariantCulture)`؛ فشل التحويل = الشرط غير متحقق. `SuggestedBrickIds` تُصفّى لتبقى فقط المسجّلة في `registry`. الترتيب: Impact تنازلياً ثم الثقة. الصحة: 100 − (Critical 25، High 12، Medium 6، Low 2) × الثقة، حد أدنى 0؛ الحزم: ≥90 ممتاز، ≥70 جيد، ≥45 يحتاج انتباه، غير ذلك حرج.

- [ ] اختبارات: `Confidence_is_weighted_fraction`, `Below_min_score_not_reported`, `Non_numeric_value_does_not_match`, `Unknown_brick_ids_are_filtered`, `Broken_rule_skipped_others_loaded`, `Malformed_json_returns_empty`, `Ordered_by_impact_then_confidence`, `Health_bands_boundaries` (90→Excellent, 89→Good, 70, 69, 45, 44).
- [ ] تنفيذ، فرع `task/p1-3-diagnosis`، CI أخضر.

### Task 4: فاحصات الأداء والتخزين (Sonnet)

**Interfaces — Consumes:** `IScanner`, `Evidence`. **Produces:** `PerformanceScanner : IScanner` (Section = Performance) يجمع الأدلة التالية بأنواع (`Kind`) وحقول (`Data`) ثابتة:

| Kind | Data |
|---|---|
| `perf.cpu` | `usagePercent` (متوسط 3 عينات بفاصل 500ms عبر `GetSystemTimes`) |
| `perf.memory` | `usedPercent`, `totalMb`, `usedMb` (`GlobalMemoryStatusEx`) |
| `disk.volume` | `drive`, `freeMb`, `totalMb`, `usedPercent`, `isSystem` (`DriveInfo`، الثابتة فقط) |
| `startup.items` | `count`, `nonEssentialCount`, + دليل `startup.item` لكل عنصر: `name`, `location` (HKCU_Run, HKLM_Run, StartupFolder), `enabled` |
| `temp.size` | `bytes`, `fileCount` للمجلدات: `%TEMP%`, `%WINDIR%\Temp`, `%WINDIR%\SoftwareDistribution\Download` (المجلد غير المتاح = 0 دون خطأ) |
| `power.plan` | `scheme` (`PowerSaver`/`Balanced`/`HighPerformance`/`Other`) عبر `PowerGetActiveScheme` |
| `process.top` | أعلى 5 عمليات ذاكرة: `name`, `workingSetMb` |

- `ScanDepth.Light` = cpu + memory + disk فقط.
- «غير أساسي» = ليس في قائمة صغيرة ثابتة لأسماء أساسية (`SecurityHealth`, `RtkAudUService`, برامج التعريف المعروفة) — القائمة في ملف `EssentialStartup.cs`.
- ملف القواعد `Rules/performance.rules.json` (EmbeddedResource) بصيغة Task 3، 4 قواعد على الأقل: `perf.disk_full` (usedPercent ≥ 90 للقرص النظامي → brick `perf.clean_temp`)، `perf.startup_heavy` (nonEssentialCount ≥ 3 → `perf.disable_startup`)، `perf.power_saver` (scheme = PowerSaver → `perf.set_power_plan`)، `perf.memory_pressure` (usedPercent ≥ 85).
- كل فاحص فرعي في ملف خاص، بواجهة صغيرة قابلة للتبديل لأجل الاختبار؛ الاختبارات التي تلمس النظام الحقيقي تعمل في CI ويندوز وتتحقق من الشكل لا القيم.

- [ ] اختبارات: `Light_scan_has_only_cpu_memory_disk`, `Deep_scan_has_all_kinds`, `Missing_temp_folder_counts_zero`, `Rules_file_loads_four_rules` (عبر `RuleLoader` إن كان مدمجاً، وإلا تحقق JSON صالح)، `Real_scan_on_windows_returns_values_in_range` (0..100).
- [ ] تنفيذ، فرع `task/p1-4-scanners`، CI أخضر.

### Task 5: لبنات إصلاح الأداء (Opus، حساس)

**Produces** (كلها `IFixBrick`، المعرّفات ثابتة):

| Id | Level | Admin | Parameters | Apply | Rollback |
|---|---|---|---|---|---|
| `perf.clean_temp` | Safe | false | `scope`: Enum [`user`] | حذف ملفات أقدم من 24 ساعة داخل `%TEMP%` فقط | `fix.not_reversible` |
| `perf.clean_system_temp` | Safe | true | `scope`: Enum [`windows_temp`,`update_cache`] | نفس القواعد داخل `%WINDIR%\Temp` أو `SoftwareDistribution\Download` | `fix.not_reversible` |
| `perf.disable_startup` | Safe | false (HKCU) / true (HKLM) — لبنتان: `perf.disable_startup` و`perf.disable_startup_machine` | `name`: String, Pattern `^[\w .\-()]{1,100}$` | كتابة قيمة التعطيل في `...\Explorer\StartupApproved\Run` (أو `StartupFolder`) | إعادة القيمة السابقة من اللقطة (أو حذف ما أضفناه) |
| `perf.set_power_plan` | Medium | false | `scheme`: Enum [`balanced`,`high_performance`] | `PowerSetActiveScheme` بالـ GUID المعروف | إعادة GUID السابق |

**قرارات:** `SafeDeleter` مشترك: يحسب المسار الكامل، يرفض أي مسار خارج الجذر المسموح، يتخطى `FileAttributes.ReparsePoint` (ملفات ومجلدات)، لا يحذف الجذر، يعيد `{deletedFiles, freedBytes, skipped}` في `FixOutcome.Details`. العنصر غير الموجود في الإقلاع ← `fix.target_not_found` (فشل بلا تغيير).

- [ ] اختبارات (مجلد مؤقت حقيقي على CI ويندوز): `Deletes_only_old_files_inside_root`, `Never_follows_junction_outside_root` (أنشئ junction عبر `Directory.CreateSymbolicLink` أو تخطَّ الاختبار بـ `Skip` موثّق إن لم تتوفر الصلاحية)، `Locked_file_skipped_silently`, `Root_folder_never_deleted`, `Disable_startup_then_rollback_restores_exact_bytes` (على مفتاح HKCU تجريبي `Software\NeuroFixTests\...` عبر حقن جذر المفتاح)، `Unknown_startup_item_fails_without_change`, `Power_plan_rollback_restores_previous` (عبر واجهة مُحقنة لا تمس النظام).
- [ ] تنفيذ، فرع `task/p1-5-fixes`، CI أخضر.

### Task 6: الواجهة (Sonnet — بعد موافقة صاحب المشروع على التصميم)

الصفحات حسب التصميم المعتمد: الرئيسية (مؤشر الصحة، العدادات، «السبب المرجح الآن»، «ماذا تغيّر مؤخراً» كـ«قريباً»)، الأداء والتخزين (4 بطاقات قياس، تحليل سبب البطء، المشاكل بمستوياتها)، حوار خطة الإصلاح (الخطوات، المستوى، تنبيه UAC، «تجربة جافة»)، النتيجة قبل/بعد (مع «بانتظار القياس»)، السجل (جدول + تصفية + تراجع). منطق العرض في `NeuroFix.Presentation` (ViewModels قابلة للاختبار بدون WinUI). التفاصيل تُكتب بعد الموافقة.

### Task 7: التجميع + مراجعة أمنية مستقلة (Opus)
ربط: فحص ← قواعد ← أسباب ← خطة ← (`PlanExecutor` للخطوات العادية، `NeuroFix.Elevated` لخطوات المدير في دفعة واحدة) ← قياس ← سجل. ثم مراجعة أمنية مستقلة لـ Task 1 و5 و7 قبل الدمج النهائي.
