# م3: الوصفات + المختبر أ + الاعتماد — خطة التنفيذ

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (single agent, one task at a time — no subagents, no parallel work) to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**الهدف:** لا يُنفَّذ على أي جهاز إصلاحٌ إلا عبر «وصفة» موقّعة داخل حزمة المعرفة، اجتازت المختبر الآلي (حقن عطل ← اكتشاف ← تنفيذ ← تحقق ← تراجع مُتحقَّق منه) واعتمدها المطوّر من اللوحة؛ ولا تنتقل وصفة إلى `Approved` دون `LabPassed`.

**المعمارية:** الوصفة = بيانات JSON داخل `pack.json` (`recipes[]`) تشير إلى لبنات موجودة فقط. على الجهاز: `RecipeSelector` يختار الوصفات المناسبة للأسباب والأدلة وحالة الوصفة، و`RecipeCompiler` يحوّلها إلى `FixPlan` (القوالب تُملأ من الأدلة ثم تمر على `FixParameterValidator`)، و`RecipeRunner` يقيس قبل/بعد وينفّذ عبر `PlanExecutor`/`Elevated` الحاليين ويطبّق سياسة التراجع. المختبر أ = مشروع `lab/NeuroFix.Lab` يعمل **فقط** على أجهزة GitHub المؤقتة (`windows-2022` و`windows-2025`) ويرفع نتائجه إلى السيرفر بهوية GitHub OIDC (بلا أي سرّ). السيرفر يحفظ الوصفات وحالاتها وتاريخها غير القابل للتعديل في D1، ولوحة المطوّر تعرض شاشة الاعتماد. **التوقيع يبقى على جهاز المطوّر؛ السيرفر لا يوقّع أبداً.**

**التقنيات:** .NET 10، TypeScript، Hono، Cloudflare Workers + D1 + KV + R2، Vitest + `@cloudflare/vitest-pool-workers`، Vite، GitHub Actions (OIDC).

**المواصفات:** `docs/superpowers/specs/2026-12-13-neurofix-design-v2.md` — الأقسام 5.2، 5.3، 5.4، 6.1، 6.3، 8.1، 8.2، 8.4، 10.1، 10.2، 14.3، والصف «م3» في 18. (سياسة «الملاذ الأخير» 13.3 للسياق فقط — الوكيل في م4.)

## القيود العامة
- كل قيود المراحل السابقة سارية (CLAUDE.md، الفصحى في نصوص التطبيق واللوحة، لا أسرار في المستودع، `TreatWarningsAsErrors`).
- **التحقق:** .NET عبر CI بعد الدفع إلى `main` (تابع `/actions/workflows/451299383/runs?branch=main&per_page=1`، وللمختبر سير `lab.yml`). TypeScript محلياً بـ `npm test` و`npx tsc --noEmit` قبل الدفع ثم في وظائف CI القائمة. اجمع العمل قبل الدفع لتوفير الدقائق (انظر CLAUDE.md).
- **وكيل واحد ومهمة واحدة في كل مرة، مباشرة على `main`** (لا فروع ولا طلبات دمج)، ورسائل الإيداع بالعربية. الترتيب: 0 ← A ← B ← C ← D ← E ← F. عبارات «فرع …، PR» و«بالتوازي» أدناه ملغاة: المقصود «CI أخضر على `main`».
- **الوصفة لا تملك إلا الإشارة إلى لبنات مسجّلة**؛ قيم المعاملات من الأدلة غير موثوقة وتمر على `FixParameterValidator` ثم `FixPlanValidator` كالمعتاد. لا دمج نصوص (لا `"C:\\" + {{x}}`): العنصر النائب يملأ قيمة المعامل كاملة أو لا شيء.
- **مستوى الوصفة و`RequiresAdmin` يُحسبان من لبناتها** (أعلى مستوى بين اللبنات؛ `true` إن احتاجت لبنة واحدة صلاحيات مدير) ولا يُكتبان في JSON.
- **قاعدة العميل:** لا ينفّذ إلا `Active`، أو `Approved` إذا كان الجهاز ضمن Canary. الجهاز ضمن Canary فقط إن وافق على المشاركة وله `installId`؛ `CanaryGate`: أول 4 بايتات (big-endian) من SHA-256 لـ UTF-8 `installId + ":" + recipeId`، باقي القسمة على 100 `<` `canaryPercent`. نسب Canary المسموحة: `5`، `25`، `100` فقط.
- **حقن الأعطال في المختبر فقط:** على جهاز GitHub مؤقت، والسيناريوهات كود في المستودع يُراجع. `NeuroFix.Lab` لا يشير إليه أي مشروع في `src/` ولا يُشحن مع التطبيق.
- **السيرفر لا يوقّع أبداً** ولا يملك المفتاح الخاص. الحزمة تصل للأجهزة فقط بعد توقيعها على جهاز المطوّر ورفعها، والسيرفر يرفض رفع حزمة تخالف حالات D1.
- **`Active` محظور في م3** (يحتاج نتائج ميدانية — م6) إلا الاستثناء المحدد للوصفات القديمة (العقد 5).

## محور المراجعة
1. **قيمة من الأدلة خبيثة** (اسم عنصر إقلاع بطول 300، أو فيه `..\`، أو `;`، أو `{{item.name}}` حرفياً) ← الخطوة تُهمل وحدها ولا تُنفّذ، ولا تُبنى قيمة بالدمج (Task A: `Template_value_from_evidence_is_validated_not_trusted`).
2. **تشغيل `NeuroFix.Lab` على جهاز ليس جهاز GitHub مؤقتاً** (المطوّر نقر عليه مرتين، أو CI ذاتي الاستضافة) ← يرفض قبل لمس أي شيء برمز خروج 3 ورسالة بالفصحى (Task E: `Guard_refuses_outside_github_hosted_runner`).
3. **رفع نتائج مختبر برمز OIDC من طلب دمج، أو فرع غير `main`، أو سير عمل آخر، أو مستودع آخر، أو رمز مستعمل سابقاً، أو منتهٍ** ← 401 ولا تتغير أي حالة (Task C: `lab_upload_rejects_*`).
4. **رفع حزمة فيها وصفة ليست `Approved/Active` في D1، أو بخطوات معدّلة، أو بنسبة Canary مختلفة** ← 422 مع قائمة المعرّفات، ولا تُحفظ الحزمة (Task C: `pack_upload_rejects_recipe_state_mismatch`).
5. **قياس بلا تغيير حقيقي** (أساس صفري، أو قياسات ناقصة، أو خطة فارغة بعد التصفية) ← النتيجة `Inconclusive`/عدم تشغيل، ولا تُحسب نجاحاً لا في الجهاز ولا في المختبر (Task A: `Empty_compiled_plan_is_not_run`، Task E: `Inconclusive_verdict_fails_lab`).

---

## الملكية والتوازي

| المهمة | النموذج | المجلدات المملوكة | يعتمد على |
|---|---|---|---|
| 0 العقود وبيانات الوصفات (المنسّق) | Opus | `src/NeuroFix.Core/Contracts/**`، `src/NeuroFix.Core/Execution/ElevationEnvelope.cs`، `lab/recipes/**`، `tests/fixtures/recipes/**`، `tests/NeuroFix.Core.Tests/Contracts/**` | — (تُدمج أولاً) |
| A محرك الوصفات + الحزمة + أداة التوقيع | Opus | `src/NeuroFix.Core/{Recipes,Knowledge,Measurement}/**`، `tests/NeuroFix.Core.Tests/{Recipes,Knowledge,Measurement}/**`، `tools/NeuroFix.PackSigner/**`، `tests/NeuroFix.PackSigner.Tests/**` | 0 |
| B مقاييس الأداء ودليل «أساسي» | Sonnet | `src/NeuroFix.Sections.Performance/{Metrics/**,Scanners/StartupScanner.cs}`، `tests/NeuroFix.Sections.Performance.Tests/{Metrics/**,Scanners/StartupScanner*}` | 0 |
| C السيرفر: دورة الاعتماد + استقبال المختبر | Opus | `server/**` عدا `server/deploy/**` | 0 (البيانات المشتركة) |
| D لوحة المطوّر: الوصفات وشاشة الاعتماد | Sonnet | `admin/**` | العقد 4 |
| E المختبر أ | Opus | `lab/**` عدا `lab/recipes/**`، `tests/NeuroFix.Lab.Tests/**`، `.github/workflows/lab.yml`، `NeuroFix.slnx` | 0؛ يُدمج بعد A وB |
| F التجميع + النشر + مراجعة أمنية | Opus | `src/NeuroFix.Composition/**`، `tests/NeuroFix.Composition.Tests/**`، `src/NeuroFix.App/**`، `server/deploy/**` | A–E |

بعد Task 0: **A ثم B ثم C ثم D ثم E ثم F، واحدة تلو الأخرى** (وكيل واحد). E يبرمج مقابل واجهات A وB الحرفية أدناه، وقد صارت موجودة عند الوصول إليه. العقود التالية حرفية.

### العقد 1: الوصفة في JSON (`lab/recipes/<id>.json` وداخل `pack.json`)
```json
{
  "id": "recipe.perf.clean_user_temp",          // ^recipe(\.[a-z0-9_]+){2,4}$، ≤ 80
  "version": 1,                                  // صحيح ≥ 1؛ أي تغيير في التعريف = رقم جديد
  "problemIds": ["perf.disk_full", "perf.temp_large"],   // 1..10 معرّفات قواعد
  "titleAr": "…", "explanationAr": "…", "risksAr": "…",  // ≤ 120 / 2000 / 1000 حرف، غير فارغة
  "preconditions": [                             // 0..10؛ كلها يجب أن تتحقق (AND)
    { "evidenceKind": "temp.size", "where": [ { "field": "scope", "op": "Eq", "value": "user_temp" },
                                             { "field": "bytes", "op": "Gte", "value": "104857600" } ] }
  ],                                             // «يوجد دليل واحد من هذا النوع تتحقق فيه كل شروط where»
  "steps": [                                     // 1..20
    { "brickId": "perf.clean_temp", "args": { "scope": "user" } },
    { "brickId": "perf.disable_startup",
      "forEach": { "evidenceKind": "startup.item", "where": [ … ], "max": 10 },   // max 1..20، ومجموع max+الخطوات ≤ 20
      "args": { "name": "{{item.name}}" } }
  ],
  "verify": { "metric": "temp.user_mb", "direction": "LowerIsBetter", "threshold": 0.10 },  // 0.05..0.50
  "rollbackPolicy": "none",                      // auto | ask | none
  "applicability": { "minWindowsBuild": 19045, "maxWindowsBuild": null, "arch": ["x64"], "excludeBuilds": [] },
  "provenance": { "sources": [ { "kind": "internal", "ref": "م1: لبنة مراجعة أمنياً", "url": null } ], "evidenceScore": null }
}
```
- قيم `args`: إما نص حرفي لا يحوي `{{`، أو **بالضبط** `{{item.<field>}}` (داخل `forEach` فقط) أو `{{evidence.<kind>.<field>}}` (أول دليل من النوع). `field`/`kind`: `^[A-Za-z][A-Za-z0-9_.]{0,40}$`. غير ذلك = وصفة معطوبة.
- `op` من `Op` الحالي (`Gt, Gte, Lt, Lte, Eq, Exists`) بنفس دلالة `RuleEngine`.
- `provenance.sources[].kind`: `internal | r1 | r2 | r3 | r4 | hypothesis`؛ `url` إما `null` أو `https://…` ≤ 500.
- **داخل `pack.json` فقط** يُضاف حقلان: `"status": "Approved" | "Active"`، و`"canaryPercent": 5|25|100` (إلزامي مع `Approved`، ممنوع مع `Active`). أي حقل مجهول أو مكرر في أي مستوى = وصفة معطوبة = **الحزمة كلها مرفوضة** (كالقواعد).
- **الوصفات الخمس** (Task 0 تكتبها، `version: 1`، `threshold: 0.10`، `applicability` كما أعلاه):

| المعرّف | problemIds | الشرط المسبق | الخطوات | verify | rollbackPolicy |
|---|---|---|---|---|---|
| `recipe.perf.clean_user_temp` | disk_full, temp_large | `temp.size` scope=user_temp، bytes ≥ 104857600 | `perf.clean_temp` scope=user | `temp.user_mb` LowerIsBetter | none |
| `recipe.perf.clean_system_temp` | disk_full, temp_large | `temp.size` scope=windows_temp، bytes ≥ 104857600 | `perf.clean_system_temp` scope=windows_temp؛ ثم scope=update_cache | `temp.system_mb` LowerIsBetter | none |
| `recipe.perf.disable_startup_user` | startup_heavy | — | forEach `startup.item` (enabled=true، essential=false، location=HKCU_Run) ← `perf.disable_startup`؛ وخطوة ثانية مثلها لـ location=StartupFolder؛ max 10 لكل منهما | `startup.enabled_count` LowerIsBetter | auto |
| `recipe.perf.disable_startup_machine` | startup_heavy | — | forEach (location=HKLM_Run) ← `perf.disable_startup_machine`، max 10 | `startup.enabled_count` LowerIsBetter | auto |
| `recipe.perf.power_plan_balanced` | power_saver | `power.plan` scheme=PowerSaver | `perf.set_power_plan` scheme=balanced | `power.saver_active` LowerIsBetter | auto |

(معرّفات القواعد بالكامل: `perf.disk_full`، `perf.temp_large`، `perf.startup_heavy`، `perf.power_saver`.)

### العقد 2: مفاتيح المقاييس (Task B ينتجها، A وE وF يستهلكونها)
`temp.user_mb` (مجلد %TEMP% للمستخدم)، `temp.system_mb` (Windows\Temp + SoftwareDistribution\Download)، `startup.enabled_count` (عناصر الإقلاع المفعّلة غير الأساسية بكل المواقع)، `power.saver_active` (1 إن كانت الخطة النشطة PowerSaver وإلا 0) — كلها `LowerIsBetter`. والقائمتان الحاليتان `disk.free_mb` و`memory.used_mb` باقيتان.

### العقد 3: نتائج المختبر — `POST /lab/results`
ترويسة `Authorization: Bearer <GitHub OIDC JWT>` (جمهور `neurofix-lab`). الجسم ≤ 256 KB:
```json
{ "format": 1, "image": "windows-2022",                 // ^windows-20(22|25)$
  "appCommit": "<40 hex>",                               // يجب أن يساوي ادعاء sha في الرمز
  "results": [ {                                         // 1..50
    "recipeId": "…", "version": 1,
    "definition": "<نص ملف lab/recipes/<id>.json كما هو>",  // ≤ 32 KB
    "definitionSha256": "<64 hex>",                      // يعيد السيرفر حسابه على بايتات UTF-8؛ اختلاف = 400
    "computed": { "level": "Safe|Medium|Sensitive", "requiresAdmin": false, "brickIds": ["…"] },
    "checks": { "detect": "pass|fail", "apply": "pass|fail", "verify": "pass|fail",
                "rollback": "pass|fail|not_reversible", "sideEffects": "pass|fail" },
    "metric": { "key": "…", "before": 0.0, "after": 0.0, "verdict": "Improved|NoChange|Worse|Inconclusive" },
    "durationMs": 0,
    "failureKey": null } ] }                             // null أو ^lab\.[a-z_]{1,60}$ — لا نص حر
```
**ناجح** = كل الفحوص `pass` (و`rollback` = `not_reversible` مقبول فقط إن كان `rollbackPolicy` = `none`) و`verdict` = `Improved`. أي مفتاح مجهول = 400.

**التحقق من الرمز (Task C):** RS256 فقط؛ مفاتيح `https://token.actions.githubusercontent.com/.well-known/jwks` (تخزين مؤقت ساعة + جلب قسري لـ kid مجهول مرة/دقيقة كحد أقصى، كنمط `access.ts`)؛ `iss` = `https://token.actions.githubusercontent.com`؛ `aud` = `LAB_OIDC_AUDIENCE`؛ `exp`/`nbf`/`iat` بسماح 60 ثانية؛ `repository_id` = `LAB_REPOSITORY_ID`؛ `repository` = `LAB_REPOSITORY`؛ `workflow_ref` = `LAB_WORKFLOW_REF` حرفياً (`osamahn-5/NeuroFix/.github/workflows/lab.yml@refs/heads/main`)؛ `ref` = `refs/heads/main`؛ `event_name` ∈ {`push`, `workflow_dispatch`, `schedule`}؛ `runner_environment` = `github-hosted`؛ `jti` لم يُستعمل (جدول `lab_token_uses`). الفاعل في السجل: `lab:<run_id>/<run_attempt>`. **القيم الأربع متغيرات `vars` عادية في `wrangler.jsonc` (ليست أسراراً)**، فلا يحتاج أحد لضبط أسرار GitHub.

### العقد 4: واجهة اللوحة الجديدة (خلف Access كبقية `/admin/*`)
| الطريقة | المسار | الوصف |
|---|---|---|
| GET | `/admin/recipes` | `[{recipeId, version, state, canaryPercent, titleAr, updatedAt, latestLab: {passed, at} \| null}]` |
| GET | `/admin/recipes/:id/:version` | `{definition (كائن), definitionSha256, state, canaryPercent, legacyEligible, history: [{fromState, toState, canaryPercent, actor, reason, at}], labRuns: [{image, appCommit, runRef, passed, checks, metric, computed, failureKey, at}]}` |
| POST | `/admin/recipes/:id/:version/transition` | `{to, canaryPercent?, reason (1..500), confirmId}` ← 200 `{state, canaryPercent}`؛ 400 `confirm_mismatch`؛ 409 `transition_not_allowed` \| `lab_not_passed` \| `field_stats_required` \| `state_changed` |
| POST | `/admin/recipes/:id/:version/activate-legacy` | `{reason, confirmId}` ← نفس الردود |
| GET | `/admin/recipes/export` | `{recipes: [تعريف + status + canaryPercent؟ لكل Approved/Active], suspendedRecipeIds: [...]}` |

`confirmId` يجب أن يساوي `recipeId` حرفياً (تأكيد مكتوب). كل انتقال يُكتب في `audit_log` وفي `recipe_state_history`.

### العقد 5: آلة حالات الوصفة (السيرفر هو المرجع)
| من | إلى | الفاعل | الشرط |
|---|---|---|---|
| (جديدة) | Proposed | lab | أول رفع لهذا `(id, version)`؛ إن وُجد بنفس المعرّف والإصدار وبصمة مختلفة ← 409 `definition_changed` |
| Proposed، NeedsRetest | InLab | lab | أول نتيجة على هذه البصمة |
| InLab | LabPassed | lab | آخر نتيجة لكل صورة مطلوبة (`windows-2022`، `windows-2025`) على نفس البصمة ناجحة |
| LabPassed، Approved، Active | NeedsRetest | lab | نتيجة فاشلة من `main` (لا إيقاف تلقائي؛ تنبيه في اللوحة) |
| LabPassed | Approved | admin | آخر النتائج ناجحة لكل صورة على البصمة نفسها **والإيداع نفسه** (`app_commit`)؛ `canaryPercent` ∈ {5,25,100}؛ **لا يرفع إيقاف KV أبداً** (مراجعة أمنية م3) |
| Approved | Approved | admin | تغيير نسبة Canary |
| Approved | Active | — | **م3: دائماً 409 `field_stats_required`** (م6) |
| LabPassed | Active | admin | `activate-legacy` فقط: المعرّف من الخمس أعلاه، `version` = 1 |
| Approved، Active | Suspended | admin | يضيف المعرّف إلى `suspended.recipeIds` في KV فوراً |
| Suspended | NeedsRetest | admin | قرار المطوّر؛ إيقاف KV يبقى |
| (إيقاف KV) | رفع الإيقاف | admin | إجراء مستقل `POST /admin/recipes/:id/lift-suspension {reason, confirmId}` مع تدقيق؛ فقط لإيقاف مصدره انتقال `Suspended` (لا اليدوي من `/admin/flags`)، وفقط إن كانت الحزمة الموقّعة النشطة لا تحوي الوصفة أو تحوي إصداراً أحدث من أعلى إصدار موقوف (ترحيل `0003`) |
| Proposed، InLab، LabPassed، NeedsRetest | Rejected | admin | سبب إلزامي؛ `Rejected` نهائية |

---

### Task 0: العقود وبيانات الوصفات (المنسّق — Opus، يُدمج قبل الجميع)
**Files:** Modify `src/NeuroFix.Core/Contracts/FixPlan.cs`، `src/NeuroFix.Core/Execution/ElevationEnvelope.cs`؛ Create `src/NeuroFix.Core/Contracts/Recipes.cs`، `lab/recipes/*.json` (5)، `tests/fixtures/recipes/{valid,invalid}/*.json`، `tests/NeuroFix.Core.Tests/Contracts/RecipeContractTests.cs`.

**Interfaces — Produces (`NeuroFix.Core.Contracts`):**
```csharp
public sealed record FixPlan(string Id, IReadOnlyList<FixStep> Steps, string ReasonKey, string? RecipeId = null);
public enum RecipeStatus { Proposed, InLab, LabPassed, Approved, Active, Suspended, Rejected, NeedsRetest }
public enum RollbackPolicy { Auto, Ask, None }
public sealed record RecipeCondition(string Field, Op Op, string? Value);
public sealed record EvidenceMatch(string EvidenceKind, IReadOnlyList<RecipeCondition> Where);
public sealed record RecipeForEach(string EvidenceKind, IReadOnlyList<RecipeCondition> Where, int Max);
public sealed record RecipeStep(string BrickId, IReadOnlyDictionary<string, string> Args, RecipeForEach? ForEach);
public sealed record RecipeVerify(string Metric, Direction Direction, double Threshold);
public sealed record RecipeApplicability(int MinWindowsBuild, int? MaxWindowsBuild, IReadOnlyList<string> Arch, IReadOnlyList<int> ExcludeBuilds);
public sealed record Recipe(string Id, int Version, IReadOnlyList<string> ProblemIds, IReadOnlyList<EvidenceMatch> Preconditions,
    IReadOnlyList<RecipeStep> Steps, RecipeVerify Verify, RollbackPolicy RollbackPolicy, RecipeApplicability Applicability,
    RecipeStatus Status, int? CanaryPercent);
public sealed record DeviceContext(int WindowsBuild, string Arch, string? InstallId, bool CanaryEligible);
public sealed record CompiledRecipe(Recipe Recipe, FixPlan Plan, FixLevel Level, bool RequiresAdmin);
public enum RecipeOutcome { Improved, NoChange, RolledBack, NeedsUserDecision, RollbackUnavailable, Failed, Rejected }
public sealed record RecipeRunResult(string RecipeId, int Version, string PlanId, RecipeOutcome Outcome,
    PlanResult Execution, Comparison? Comparison, string? ReasonKey);
/// ينفّذ خطط دفعة واحدة: المحلية عبر PlanExecutor لكل خطة، وخطوات المدير لكل الخطط في طلب رفع صلاحيات واحد.
public interface IRecipePlanExecutor {
    Task<IReadOnlyList<PlanResult>> ExecuteAsync(IReadOnlyList<FixPlan> plans, CancellationToken ct); // بنفس الترتيب
    Task<PlanResult> RollbackAsync(string planId, CancellationToken ct); }
```
(النصوص العربية في الوصفة و`provenance` يتحقق منها المحلّل ولا تدخل `Recipe` — الجهاز لا يحتاجها.)

- [ ] **Step 1:** اختبارات فاشلة: `FixPlan_without_recipe_id_keeps_old_shape`، `Elevation_envelope_roundtrips_plan_with_recipe_id`، `Elevation_envelope_rejects_unknown_field_still`، `Five_lab_recipes_exist_with_contract_ids` (يقرأ `lab/recipes/*.json` ويتحقق من المعرّفات الخمسة وحقول العقد 1 بـ `JsonDocument` فقط).
- [ ] **Step 2:** نفّذ العقود أعلاه، واجعل `ElevationEnvelope` يقبل `RecipeId` (اختياري، null أو ≤ 80 حرفاً بنمط المعرّف) دون أن يخفف رفض الحقول المجهولة.
- [ ] **Step 3:** اكتب الوصفات الخمس حسب جدول العقد 1 (نصوص `titleAr/explanationAr/risksAr` بالفصحى، مصدر `internal`)، و`tests/fixtures/recipes/valid/` (نسخ من الخمس + واحدة `Approved` بـ `canaryPercent: 25`) و`invalid/` (ملف لكل خطأ: حقل مجهول، مفتاح مكرر، قالب بدمج نص `"x{{item.name}}"`، `{{item.x}}` خارج `forEach`، `canaryPercent: 10`، `Active` مع `canaryPercent`، `threshold: 0.9`، مجموع max > 20، `brickId` فارغ، `rollbackPolicy: "maybe"`). هذه الملفات يستهلكها محلّل C# (A) ومحقق TypeScript (C) معاً.
- [ ] **Step 4:** CI أخضر، فرع `task/p3-0-contracts`، دمج قبل بدء المهام الأخرى.

### Task A: محرك الوصفات + الحزمة + أداة التوقيع (Opus)
**Files:** Create `src/NeuroFix.Core/Recipes/{RecipeParser,RecipeSelector,RecipeCompiler,RecipeRunner,CanaryGate,ConditionMatcher,RecipeKeys}.cs`؛ Modify `src/NeuroFix.Core/Knowledge/{KnowledgePack,PackParser}.cs`، `baseline.pack.json`، `src/NeuroFix.Core/Measurement/BeforeAfter.cs`، `tools/NeuroFix.PackSigner/{Cli,PackFormat,Messages}.cs` + csproj؛ Tests تحت `tests/NeuroFix.Core.Tests/{Recipes,Knowledge,Measurement}/` و`tests/NeuroFix.PackSigner.Tests/`.

**Interfaces — Consumes:** عقود Task 0. **Produces (`NeuroFix.Core.Recipes`):**
```csharp
public enum RecipeRejectReason { None, Malformed, UnknownField, BadTemplate, BadStatus, LimitsExceeded }
public static class RecipeParser { public static RecipeRejectReason TryParse(JsonElement el, bool inPack, out Recipe? recipe); }
public static class RecipeSelector {
    public static IReadOnlyList<Recipe> Select(IReadOnlyList<Recipe> recipes, IReadOnlyList<Cause> causes,
        IReadOnlyList<Evidence> evidence, DeviceContext device, Suspensions suspended); } // الترتيب: Active قبل Approved، ثم المعرّف
public static class RecipeCompiler {
    public static CompiledRecipe? Compile(Recipe recipe, IReadOnlyList<Evidence> evidence, IFixRegistry registry, string planId); } // null = لا خطوات صالحة أو لبنة غير مسجّلة
public static class CanaryGate { public static bool IsIncluded(string installId, string recipeId, int percent); }
public sealed class RecipeRunner {
    public RecipeRunner(IRecipePlanExecutor executor, IReadOnlyDictionary<string, IMetricSampler> samplers, TimeProvider time, TimeSpan sampleGap);
    public Task<IReadOnlyList<RecipeRunResult>> RunBatchAsync(IReadOnlyList<CompiledRecipe> batch, CancellationToken ct);
    public Task<RecipeRunResult> RollbackAsync(RecipeRunResult run, CancellationToken ct); } // للمختبر: تراجع صريح بعد نجاح
// Measurement: إضافة
public static Comparison Compare(Metric m, IReadOnlyList<double> before, IReadOnlyList<double> after, double threshold); // القديمة تستدعيها بـ Threshold
// Knowledge: KnowledgePack.Recipes يصبح IReadOnlyList<Recipe>
```
- `RunBatchAsync`: يرفض (`Rejected` + مفتاح) أي وصفة مقياسها بلا `IMetricSampler` أو باتجاه يخالف `Metric.Direction` للمقياس؛ يأخذ `BeforeAfter.Samples` قياسات لكل مقياس مطلوب **قبل** ← `executor.ExecuteAsync` لكل الخطط مرة واحدة ← قياسات **بعد** ← حكم لكل وصفة بعتبتها ← `Worse` مع `Auto` = `executor.RollbackAsync(planId)` (فشل/لا شيء للتراجع = `RollbackUnavailable`)، و`Worse` أو `Inconclusive` مع `Ask` = `NeedsUserDecision`، و`None` لا يتراجع أبداً. خطة فشلت أثناء التنفيذ = `Failed` (المنفّذ تراجع عنها أصلاً). كل `PlanId` فريد و`FixPlan.RecipeId` = معرّف الوصفة.
- `RecipeSelector`: الحالة (Active، أو Approved مع `CanaryEligible` و`InstallId` و`CanaryGate`)، ثم الإيقاف، ثم `problemIds` ∩ معرّفات الأسباب، ثم `applicability`، ثم الشروط المسبقة. `ConditionMatcher` يستخرج منطق المقارنة من `RuleEngine` حرفياً (داخلي مشترك) ولا يغيّر سلوك القواعد.
- `RecipeParser(inPack: false)` (ملفات `lab/recipes` وتصدير السيرفر قبل الدمج): `status`/`canaryPercent` ممنوعان، والنتيجة `Status = Proposed` و`CanaryPercent = null`. `inPack: true`: `status` إلزامي ∈ {Approved, Active}.
- `PackParser`: يحلّل `recipes[]` بـ `RecipeParser(inPack: true)`؛ أي رفض = `PackRejectReason.Malformed`؛ معرّف مكرر = Malformed. `baseline.pack.json`: الوصفات الخمس من `lab/recipes` بحالة `Active` (مضمّنة في تطبيق موقّع وتعكس ما شُحن في م1).
- **PackSigner:** يضيف `ProjectReference` إلى Core، وأمر `recipes --pack pack.json --from export.json`: يستبدل `recipes` بما في `export.json` (العقد 4، `/admin/recipes/export`)، ويدمج `suspendedRecipeIds` في `suspended.recipeIds` بلا تكرار، ويتحقق من كل وصفة بـ `RecipeParser(inPack: true)` قبل الكتابة، ويطبع ملخصاً بالفصحى. وأمر `sign` يرفض حزمة `recipes` فيها فارغة إلا مع `--allow-empty-recipes` (حزمة بلا وصفات = لا إصلاحات على الأجهزة).

- [ ] **Step 1: اختبارات فاشلة** (بدائل وهمية للمنفّذ والمقاييس واللبنات):
  - Parser: `All_valid_fixtures_parse`، `Every_invalid_fixture_rejected` (يمر على `tests/fixtures/recipes/invalid/*`)، `Pack_with_one_bad_recipe_rejected_whole`، `Duplicate_recipe_id_in_pack_rejected`، `Baseline_contains_five_active_recipes_equal_to_lab_files` (مقارنة دلالية لكل وصفة مع ملفها في `lab/recipes` بعد حذف `status`).
  - Selector: `Approved_runs_only_inside_canary`، `Approved_never_runs_without_consent_or_install_id`، `Suspended_recipe_not_selected`، `Proposed_InLab_LabPassed_never_selected`، `Applicability_build_and_arch_respected`، `Precondition_needs_single_evidence_matching_all_where`.
  - Compiler: `Template_value_from_evidence_is_validated_not_trusted` (اسم بطول 300، و`..\\x`، و`a;b`، و`{{item.name}}` حرفياً ← الخطوة تُهمل)، `ForEach_respects_max_and_where`، `Unregistered_brick_returns_null`، `Level_and_admin_computed_from_bricks` (لبنة Medium + Safe ← Medium)، `Plan_carries_recipe_id`.
  - Runner: `Worse_with_auto_rolls_back_only_that_recipe`، `Worse_with_none_never_rolls_back`، `Inconclusive_with_ask_needs_user_decision`، `Empty_compiled_plan_is_not_run`، `Unknown_metric_rejected_before_any_execution`، `Direction_mismatch_rejected`، `Custom_threshold_used`.
  - CanaryGate: `Deterministic_and_matches_reference_vector` (المتجه: `installId="00000000-0000-4000-8000-000000000000"`، `recipeId="recipe.perf.power_plan_balanced"`؛ احسب الدلو مرة يدوياً من التعريف في القيود العامة وثبّته في الاختبار)، `Percent_100_includes_all_0_none`.
  - PackSigner: `Recipes_command_replaces_and_merges_suspensions`، `Recipes_command_refuses_invalid_recipe`، `Sign_refuses_empty_recipes_without_flag`.
- [ ] **Step 2:** شغّلها وتأكد أنها تفشل.
- [ ] **Step 3:** نفّذ الواجهات أعلاه. اختبار `KnowledgeStoreTests.Baseline...Recipes` الحالي (`Assert.Empty`) يُحدّث ليتوقع الخمس.
- [ ] **Step 4:** CI أخضر، فرع `task/p3-a-recipes`، PR.

### Task B: مقاييس الأداء ودليل «أساسي» (Sonnet)
**Files:** Create `src/NeuroFix.Sections.Performance/Metrics/{PerformanceMetrics,TempSizeSampler,StartupCountSampler,PowerSaverSampler}.cs`؛ Modify `Scanners/StartupScanner.cs`؛ Tests `tests/NeuroFix.Sections.Performance.Tests/Metrics/*`، `StartupScannerTests`.

**Interfaces — Produces:**
```csharp
public static class PerformanceMetricKeys { public const string TempUserMb = "temp.user_mb", TempSystemMb = "temp.system_mb",
    StartupEnabledCount = "startup.enabled_count", PowerSaverActive = "power.saver_active"; }
public static class PerformanceMetrics { public static IReadOnlyList<IMetricSampler> CreateAll(); } // الأربعة بجذور النظام الحقيقية
```
- كل مقياس يقبل مصدر بيانات قابلاً للحقن (نفس نمط `FreeDiskSampler(Func<long>)` ومصادر الفاحصات الحالية) ويعيد استخدام منطق `TempSizeScanner`/`StartupScanner`/`PowerPlanScanner` دون نسخه.
- `startup.item` يضيف الحقل `essential` = `Fmt.B(EssentialStartup.IsEssential(name))` (لازم لشرط `where` في وصفتي الإقلاع).
- [ ] اختبارات: `Temp_user_mb_from_injected_sizes`، `Temp_system_mb_sums_windows_temp_and_update_cache`، `Startup_count_excludes_essential_and_disabled`، `Power_saver_active_is_1_only_for_power_saver`، `Startup_item_has_essential_field`، `All_metric_directions_lower_is_better`.
- [ ] CI أخضر، فرع `task/p3-b-metrics`، PR.

### Task C: السيرفر — دورة الاعتماد واستقبال المختبر (Opus)
**Files:** Create `server/migrations/0002_recipes.sql`، `server/src/{recipes,recipe-schema,lab,oidc}.ts`، `server/test/{recipes,lab}.test.ts`؛ Modify `server/src/{index,env}.ts`، `server/wrangler.jsonc` (متغيرات `LAB_*` بقيم placeholder: `LAB_REPOSITORY_ID: "0"` يملؤه F).

- **D1 (`0002_recipes.sql`):** `recipes(recipe_id, version, definition_json, definition_sha256, state CHECK(8 حالات), canary_percent CHECK(IN (5,25,100)) NULL, created_at, updated_at, PK(recipe_id, version))`؛ `recipe_state_history(id, recipe_id, version, from_state, to_state, canary_percent, actor, reason, at)`؛ `lab_runs(id, recipe_id, version, definition_sha256, image, app_commit, run_ref, passed, checks_json, metric_json, computed_json, failure_key, at)`؛ `lab_token_uses(jti PRIMARY KEY, at)`. **محفّزات (دفاع ثانٍ تحت منطق التطبيق):** منع `UPDATE`/`DELETE` على `recipe_state_history` و`lab_runs` (`RAISE(ABORT, 'append_only')`)؛ `INSERT` في `recipes` بحالة غير `Proposed` ممنوع؛ `UPDATE` إلى `Approved` من غير `LabPassed`/`Approved` ممنوع؛ إلى `Active` من غير `Approved`/`LabPassed` ممنوع.
- **الانتقال ذرّي:** `DB.batch([UPDATE recipes … WHERE recipe_id=? AND version=? AND state=<المتوقعة>, INSERT history…, INSERT audit_log…])`؛ صفر صفوف محدّثة = 409 `state_changed` (نقرتان متزامنتان لا تعتمدان مرتين). آلة الحالات دالة واحدة `transition(from, to, actor, ctx)` مبنية على جدول العقد 5.
- **`recipe-schema.ts`:** يطابق محلّل C# على ملفات `tests/fixtures/recipes` نفسها. مقارنة «نفس التعريف» = مساواة عميقة لقيم JSON (ترتيب المفاتيح لا يهم) بعد حذف `status` و`canaryPercent`.
- **`oidc.ts`:** التحقق كما في العقد 3 حرفياً، بـ WebCrypto (`RSASSA-PKCS1-v1_5`, `SHA-256`)، ويُعاد استخدام أدوات `bytes.ts`. `/lab/*` **خارج** وسيط Access، وحجمه مقيّد بـ `readLimited`.
- **`POST /admin/packs` (تعديل):** قبل الحفظ، كل وصفة في الحزمة: صالحة المخطط، وموجودة في D1 بنفس `(id, version)` وتعريف مساوٍ، و`status` = حالتها في D1 ∈ {Approved, Active}، و`canaryPercent` مطابق؛ وإلا 422 `{error: "recipe_state_mismatch", recipeIds}`.
- [ ] **اختبارات (pool-workers؛ رموز OIDC تُوقَّع بمفتاح RSA يُولَّد في الاختبار وJWKS وهمي عبر `fetchMock`):** `lab_upload_accepts_main_push_token_and_registers_proposed_then_inlab`، `lab_upload_rejects_pull_request_event`، `lab_upload_rejects_other_ref`، `lab_upload_rejects_other_workflow_ref`، `lab_upload_rejects_other_repository_id`، `lab_upload_rejects_replayed_jti`، `lab_upload_rejects_expired_or_wrong_aud_or_alg_none`، `lab_upload_rejects_sha_mismatch_and_unknown_field`، `lab_passes_only_when_both_images_passed_same_sha`، `lab_failure_on_main_moves_approved_to_needs_retest`، `definition_changed_same_version_409`، `approve_requires_lab_passed` (من كل حالة أخرى ← 409)، `approve_requires_confirm_id_and_valid_canary`، `active_blocked_with_field_stats_required`، `activate_legacy_only_for_five_ids_from_lab_passed`، `suspend_adds_kv_and_reapprove_removes`، `concurrent_approve_second_gets_409`، `history_is_append_only_at_db_level` (UPDATE مباشر يفشل)، `db_trigger_blocks_approved_without_labpassed`، `pack_upload_rejects_recipe_state_mismatch`، `pack_upload_accepts_matching_recipes`، `export_returns_only_approved_and_active`، `schema_matches_shared_fixtures`، `every_transition_audited`.
- [ ] `npm test` و`npx tsc --noEmit` أخضر محلياً، فرع `task/p3-c-server`، PR (وظيفة `server` في CI خضراء).

### Task D: لوحة المطوّر — الوصفات وشاشة الاعتماد (Sonnet)
**Files:** Modify `admin/src/{api,types,mock,logic,main}.ts`؛ Create `admin/src/views/recipes.ts`؛ Tests `admin/tests/recipes.test.ts`.
- صفحة «الوصفات»: جدول بالحالات (بأسماء عربية: مقترحة، قيد الاختبار، اجتازت المختبر، معتمدة (Canary)، منشورة، موقوفة، مرفوضة، تحتاج إعادة اختبار) مع تنبيه بارز لكل `NeedsRetest`، وزر «تصدير للحزمة» ينزّل `export.json` مع شرح بالفصحى لخطوات `PackSigner recipes` ثم `bump` ثم `sign` ثم الرفع.
- **شاشة الاعتماد** (`#recipe/<id>/<version>`): الشرح، المصادر (روابط `https` فقط، `rel="noopener noreferrer"`)، الأدلة (الشروط المسبقة بصياغة مقروءة)، الخطوات (اللبنة + المعاملات/القوالب)، المستوى وصلاحيات المدير **من آخر نتيجة مختبر** (`computed`)، جدول نتائج المختبر (الصورة، الإيداع المختصر، كل فحص، القياس قبل/بعد، التاريخ)، المخاطر، سجل الحالات. الأزرار حسب الحالة فقط (منطق `allowedActions(state, legacyEligible)` في `logic.ts`): اعتماد (اختيار نسبة 5/25/100 + سبب + **كتابة معرّف الوصفة** للتأكيد)، رفض، إيقاف، إلغاء الإيقاف، تغيير النسبة، «تفعيل وصفة قديمة».
- كل نص من الخادم يُعرض بـ `textContent` (عبر `h()`)؛ لا `innerHTML` لأي بيانات.
- [ ] اختبارات: `allowed_actions_per_state` (جدول العقد 5)، `approve_disabled_until_typed_id_matches`، `approve_requires_canary_choice`، `only_https_source_links_rendered`، `state_labels_arabic`، `needs_retest_alert_shown`، `api_wraps_contract_4_paths`.
- [ ] `npm run build` و`npm test` أخضر، فرع `task/p3-d-admin`، PR.

### Task E: المختبر أ (Opus)
**Files:** Create `lab/NeuroFix.Lab/NeuroFix.Lab.csproj` (`net10.0-windows`، Exe، يشير إلى Core وSections.Performance)، `lab/NeuroFix.Lab/{Program,LabSafetyGuard,LabPlanExecutor,LabRunner,LabResultWriter,LabUploader}.cs`، `lab/NeuroFix.Lab/Scenarios/{ILabScenario,UserTempScenario,SystemTempScenario,StartupUserScenario,StartupMachineScenario,PowerSaverScenario}.cs`، `lab/README.md`، `.github/workflows/lab.yml`، `tests/NeuroFix.Lab.Tests/**`؛ Modify `NeuroFix.slnx`.

**Interfaces — Consumes:** A (`RecipeParser`, `RecipeSelector`, `RecipeCompiler`, `RecipeRunner`)، B (`PerformanceMetrics.CreateAll`)، `PerformanceFixCatalog.CreateAll`، `PerformanceScanner`، `RuleEngine`، `BaselinePack` (للقواعد). **Produces:**
```csharp
public interface ILabScenario { string RecipeId { get; }
    Task InjectAsync(CancellationToken ct); Task<bool> VerifyFixedAsync(CancellationToken ct);
    Task<bool> VerifyRolledBackAsync(CancellationToken ct); Task<bool> SideEffectsCleanAsync(CancellationToken ct);
    Task CleanupAsync(CancellationToken ct); }
public static class LabSafetyGuard { public static bool IsDisposableRunner(IReadOnlyDictionary<string, string?> env, IReadOnlyList<string> args); }
```
- **الحارس:** يتطلب كلها: `GITHUB_ACTIONS=true`، `CI=true`، `RUNNER_ENVIRONMENT=github-hosted`، `ImageOS` يبدأ بـ `win`، ووسيط `--disposable-runner`. وإلا خروج برمز 3 ورسالة فصحى، **قبل** إنشاء أي سيناريو.
- **التدفق لكل وصفة (من `lab/recipes/*.json`، مقروءة كنص لحساب SHA-256 على بايتاتها):** `Inject` ← فحص حقيقي + `RuleEngine` + `RecipeSelector` (بحالة `Active` مؤقتاً داخل المختبر) يجب أن يختارها (`detect`) ← `RecipeCompiler` ← `RecipeRunner.RunBatchAsync([الوصفة])` (`apply` + `verify`: الحكم `Improved` و`VerifyFixedAsync`) ← إن كانت `rollbackPolicy` ≠ `none`: `RecipeRunner.RollbackAsync` ثم `VerifyRolledBackAsync` (`rollback`)، وإلا `not_reversible` مع تأكيد أن اللبنة أعادت `fix.not_reversible` ← `SideEffectsCleanAsync` ← `Cleanup` دائماً في `finally`. `LabPlanExecutor` ينفّذ كل اللبنات (العادية والمدير) داخل العملية عبر `PlanExecutor` بسجل تدقيق في الذاكرة (جهاز CI يعمل بصلاحيات مدير؛ المختبر يختبر الوصفات لا قناة `Elevated`).
- **السيناريوهات** (أسماء ومسارات ثابتة في الكود، لا مدخلات): ملفات مؤقتة قديمة (تواريخ قبل 72 ساعة لأن `SafeDeleter` يحمي الأحدث من 24 ساعة) بحجم يكفي لتشغيل `perf.temp_large` (≥ 1 GiB عبر `SetLength`) + ملف حديث يجب أن يبقى + ملف حارس خارج المجلد المؤقت؛ 3 قيم Run وهمية تشير إلى `%WINDIR%\System32\notepad.exe` (HKCU، وHKLM للسيناريو الآلي) + عنصر أساسي حارس يجب أن يبقى مفعّلاً؛ تفعيل خطة PowerSaver بـ `PowerSetActiveScheme` بالـ GUID الثابت (لا `powercfg` ولا سطر أوامر)، والتحقق بعد التراجع أنها عادت PowerSaver، واستعادة الخطة الأصلية في `Cleanup`. **إن تعذّر حقن العطل على الصورة = فشل (`lab.inject_unsupported`) لا تخطٍّ.**
- **الرفع:** `LabUploader` يطلب الرمز من `ACTIONS_ID_TOKEN_REQUEST_URL` + `&audience=neurofix-lab` بترويسة `ACTIONS_ID_TOKEN_REQUEST_TOKEN`، ولا يطبع الرمز أبداً، ويرسل العقد 3 إلى `<server>/lab/results` (https مطلق فقط). فشل الرفع لا يُفشل نتيجة الانحدار لكنه يُفشل الوظيفة.
- **`lab.yml`:** `on: push (main)، pull_request، workflow_dispatch، schedule (أسبوعياً)`؛ `permissions: contents: read` على مستوى السير، و`id-token: write` في الوظيفة فقط؛ `strategy.matrix.image`: عند `push`/`pull_request` صورة واحدة فقط `[windows-2025]`، وعند `schedule` (أسبوعياً) و`workflow_dispatch` الصورتان `[windows-2022, windows-2025]` (قرار صاحب المشروع لتوفير الدقائق؛ ابنِ المصفوفة بتعبير `fromJSON` حسب `github.event_name`) و`runs-on: ${{ matrix.image }}`؛ يبني ويشغّل `dotnet run --project lab/NeuroFix.Lab -c Release -- run --disposable-runner --image ${{ matrix.image }} --out results.json`؛ **أي وصفة فاشلة = الوظيفة حمراء** (انحدار يمنع الدمج)؛ خطوة الرفع فقط `if: github.event_name != 'pull_request' && github.ref == 'refs/heads/main'`. ثبّت الإجراءات الخارجية على نفس إصدارات `ci.yml`.
- [ ] **اختبارات (`tests/NeuroFix.Lab.Tests`، تعمل في `ci` العادي بلا حقن):** `Guard_refuses_outside_github_hosted_runner` (كل متغير ناقص على حدة، و`self-hosted`، وبلا الوسيط)، `Every_lab_recipe_has_exactly_one_scenario`، `No_src_project_references_lab` (يقرأ ملفات csproj في `src/`)، `Result_json_matches_contract_3_and_has_no_free_text`، `Inconclusive_verdict_fails_lab`، `Rollback_not_reversible_allowed_only_for_policy_none`، `Uploader_never_logs_token_and_requires_https`، `Cleanup_runs_even_when_runner_throws` (سيناريو وهمي).
- [ ] CI و`lab.yml` أخضران على PR (الخمس تنجح على الصورتين)، فرع `task/p3-e-lab`، PR يُدمج بعد A وB.

### Task F: التجميع + النشر + مراجعة أمنية (Opus — بعد A–E)
1. **Composition:** `EngineDataSource` يستبدل `PlanBuilder` بـ: `RecipeSelector.Select(KnowledgeStore.Current.Recipes, causes, evidence, device, suspensions)` ← `RecipeCompiler` ← `RecipeRunner.RunBatchAsync`. `DeviceContext`: بناء ويندوز من `Environment.OSVersion.Version.Build`، والمعمارية من `RuntimeInformation.OSArchitecture` بأحرف صغيرة (`x64`/`arm64`)، و`installId` و`CanaryEligible` = موافقة المشاركة مفعّلة. `ProductionRecipePlanExecutor : IRecipePlanExecutor`: الخطوات العادية لكل خطة عبر `PlanExecutor`، وخطوات المدير **لكل الخطط في طلب UAC واحد** (لاحقة `-admin` كما الآن). `RecipeIdOf = p => p.RecipeId`. المقاييس: الحالية + `PerformanceMetrics.CreateAll()`. `NeedsUserDecision` يظهر في صفحة النتيجة برسالة فصحى مع زر التراجع الموجود؛ `RollbackUnavailable` بنص «التراجع يحتاج صلاحيات مدير». القياس المجهول يحمل `recipeId`/`recipeVersion`. احذف `PlanBuilder` واختباراته بعد اختبار تكافؤ: `Recipe_path_matches_legacy_plan_for_same_evidence` (نفس اللبنات والمعاملات لسيناريوهات الأدلة الحالية).
2. **اختبارات Composition:** `Suspended_recipe_rejects_whole_plan` (الآن فعّال)، `Pack_without_recipes_yields_no_fixes_and_no_crash`، `Approved_recipe_ignored_without_consent`، `Admin_steps_of_two_recipes_share_one_elevation`.
3. **النشر (بموافقة صاحب المشروع وقت التنفيذ):** `wrangler d1 migrations apply` لـ `0002`؛ ملء `LAB_REPOSITORY_ID` من `gh api repos/osamahn-5/NeuroFix --jq .id`؛ التأكد أن تطبيق Access يغطي `/admin/*` و`/dash/*` فقط وأن `/lab/results` خارجه؛ نشر Worker واللوحة؛ تشغيل `lab.yml` يدوياً على `main` والتأكد أن الوصفات الخمس صارت `LabPassed` في اللوحة.
4. **مراجعة أمنية مستقلة** لـ A (القوالب، المحلل، العقد مع `Elevated`)، وC (OIDC، المحفزات، فحص الحزمة)، وE (الحارس، الحقن، الرمز)، وF.
5. توثيق في `server/deploy/deploy.md`: دورة «تصدير ← `PackSigner recipes` ← `bump` ← `sign` ← رفع».

---

## قرارات صاحب المشروع (2026-12-20) ✅
1. **الوصفات الخمس القديمة (من م1):** ✅ تُنقل `LabPassed ← Active` مباشرة عبر «تفعيل وصفة قديمة» بعد نجاح المختبر وبتأكيد المطوّر في اللوحة (مسموح فقط للوصفات المعلَّمة `legacy` من م1؛ أي وصفة جديدة تمر بـ Canary 5→25→100).
2. **دقائق GitHub:** ✅ صورة واحدة (`windows-2025`) عند كل دفع وطلب دمج، والصورتان أسبوعياً وعند التشغيل اليدوي. لذلك `LabPassed` (يتطلب الصورتين على نفس البصمة) يتحقق بعد التشغيل الأسبوعي أو بتشغيل يدوي من اللوحة/GitHub. حد الصرف في GitHub يبقى 0 (لا دفع تلقائي).
