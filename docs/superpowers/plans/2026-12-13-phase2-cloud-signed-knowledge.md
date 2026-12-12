# م2: أساس السيرفر والمعرفة الموقّعة — خطة التنفيذ

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**الهدف:** لا يُنفَّذ على أي جهاز إلا ما هو موقّع بمفتاح المطوّر، ويمكن إيقاف أي لبنة أو وصفة من لوحة المطوّر خلال دقيقة، والقياس المجهول اختياري ونظيف.

**المعمارية:** «حزمة المعرفة» (`pack.json` + `pack.sig`) تُوقَّع على جهاز المطوّر بأداة `PackSigner` (ECDSA P-256/SHA-256 — مدمجة في .NET وWebCrypto، بلا مكتبات خارجية). السيرفر (Cloudflare Worker + D1 + KV + R2) يخزّنها ويتحقق من توقيعها قبل قبولها ويوزّعها، ويقدّم الأعلام وقائمة الإيقاف، ويستقبل القياس المجهول. العميل `NeuroFix.Cloud` يجلب ويتحقق ويخزّن، والتطبيق يرجع للحزمة المضمّنة عند أي فشل. اللوحة `admin/` خلف Cloudflare Access.

**التقنيات:** .NET 10، TypeScript، Cloudflare Workers (Wrangler 4)، D1، KV، R2، Hono، Vitest + `@cloudflare/vitest-pool-workers`.

**المواصفات:** `docs/superpowers/specs/2026-12-13-neurofix-v2-review-and-design.md` (5.1، 5.2، 5.10، 5.11، 9) + الأمان في `2026-12-12-neurofix-design.md`.

## القيود العامة
- كل قيود المراحل السابقة سارية (CLAUDE.md، الفصحى في نصوص التطبيق، لا أسرار في المستودع، TreatWarningsAsErrors).
- **التحقق:** .NET عبر CI (افتح PR مسودة عبر `curl -X POST https://api.github.com/repos/osamahn-5/NeuroFix/pulls`، ثم تابع `/actions/workflows/451299383/runs?branch=<b>&per_page=1`). **TypeScript يُختبر محلياً** (`npm` يعمل في بيئة الوكيل) بـ `npm test`، وأضف خطوة `server`/`admin` إلى CI فقط في المهمة المالكة لـ `ci.yml` (Task F).
- **المفتاح الخاص لا يدخل المستودع ولا السيرفر أبداً.** في الاختبارات: مفاتيح تُولَّد أثناء الاختبار فقط.
- **صيغة التوقيع (ثابتة):** التوقيع على **بايتات `pack.json` كما هي** (لا إعادة تنسيق)، ECDSA P-256 + SHA-256، صيغة IEEE P1363 (r||s، 64 بايت)، مخزّنة Base64 في `pack.sig` كـ JSON: `{"keyId":"<8 hex>","alg":"ES256","sig":"<base64>"}`. `keyId` = أول 8 حروف hex من SHA-256 للمفتاح العام بصيغة SubjectPublicKeyInfo DER.
- **القياس المجهول:** الحقول المسموحة فقط (5.7): `installId` (عشوائي)، `appVersion`، `packVersion`، `windowsBuild` (رقم البناء فقط)، `arch`، `hardwareClass` (`laptop|desktop|unknown`)، `problemSignature` (معرّفات قواعد/أسباب فقط)، `recipeId|brickIds[]`، `recipeVersion`، `metricKey`، `before`، `after`، `outcome` (`improved|no_change|worse|inconclusive|failed|rolled_back`)، `at` (مقرّب لليوم). **أي حقل آخر = رفض الطلب كاملاً.**

## محور المراجعة
1. **حزمة معدّلة بايتاً واحداً، أو موقّعة بمفتاح غير موثوق، أو أقدم من المثبتة** ← يرفضها العميل ويبقى على الحالية؛ ويرفضها السيرفر عند الرفع (Tasks A, C).
2. **السيرفر غير متاح أو يعيد JSON معطوباً** ← التطبيق يعمل بالحزمة المخزّنة أو المضمّنة دون خطأ ظاهر (Tasks A, D).
3. **قياس مجهول يحوي حقلاً إضافياً (مثلاً `userName`) أو مساراً** ← رفض كامل 400 من السيرفر، والعميل لا يبنيه أصلاً (Tasks C, D).
4. **طلب لوحة بلا ترويسة Cloudflare Access أو بتوقيع JWT خاطئ** ← 401 (Task C).
5. **لبنة موقوفة في قائمة الإيقاف ضمن خطة** ← ترفض الخطة كاملة قبل أي تنفيذ، ويظهر سبب بالفصحى (Task F).

---

## الملكية والتوازي

| المهمة | النموذج | المجلدات المملوكة | يعتمد على |
|---|---|---|---|
| A صيغة الحزمة والتحقق على الجهاز | Opus | `src/NeuroFix.Core/Knowledge/**`, `tests/NeuroFix.Core.Tests/Knowledge/**`, `src/NeuroFix.Core/Knowledge/baseline.pack.json` | — |
| B أداة التوقيع | Opus | `tools/NeuroFix.PackSigner/**`, `tests/NeuroFix.PackSigner.Tests/**` | — |
| C السيرفر | Sonnet | `server/**` | — |
| D عميل السحابة + الموافقة | Sonnet | `src/NeuroFix.Cloud/**`, `tests/NeuroFix.Cloud.Tests/**`, `src/NeuroFix.App/Pages/SettingsPage.*` + مفاتيحها في resw | — |
| E لوحة المطوّر | Sonnet | `admin/**` | واجهة C (العقد أدناه) |
| F التجميع + CI + مراجعة أمنية | Opus | `src/NeuroFix.Composition/**`, `.github/workflows/ci.yml`, ربط App | A–E |

A وB وC وD وE **بالتوازي**. العقود المشتركة أدناه حرفية.

### العقد 1: `pack.json` (الإصدار 1)
```json
{
  "format": 1,
  "version": 3,                       // عدد صحيح يتزايد دائماً؛ «الإرجاع» = حزمة جديدة بمحتوى قديم ورقم أعلى
  "createdAt": "2026-12-13T00:00:00Z",
  "minAppVersion": "0.1.0",
  "rules": [ /* بنفس صيغة RuleLoader الحالية حرفياً */ ],
  "recipes": [],                       // تُملأ في م3
  "suspended": { "brickIds": [], "recipeIds": [] },
  "notes": "نص حر للمطوّر"
}
```

### العقد 2: واجهة السيرفر (`/v1` للتطبيق، `/admin` للوحة)
| الطريقة | المسار | الوصف |
|---|---|---|
| POST | `/v1/install` | ← `{installId, token}` (token = HMAC-SHA256 لـ installId بسرّ السيرفر `INSTALL_HMAC_KEY`) |
| GET | `/v1/pack/latest` | ← `{version, packUrl, sigUrl}` |
| GET | `/v1/pack/{version}/pack.json` و`/pack.sig` | من R2 |
| GET | `/v1/flags` | ← `{suspended:{brickIds,recipeIds}, flags:{<key>:bool}, minAppVersion, ttlSeconds:60}` (من KV) |
| POST | `/v1/telemetry` | ترويسة `X-Install-Token`؛ مخطط صارم؛ حد 50 حدثاً/جهاز/يوم؛ 204 |
| GET | `/admin/overview` | أرقام مجمّعة (k ≥ 5، وإلا «<5») |
| GET/POST | `/admin/flags` | قراءة/تعديل الأعلام والإيقاف |
| POST | `/admin/packs` | رفع `pack.json` + `pack.sig`؛ يتحقق من التوقيع بالمفاتيح العامة في `TRUSTED_PUBLIC_KEYS` ومن أن `version` أكبر من الأحدث |
| GET | `/admin/packs` | القائمة |
| POST | `/admin/packs/{version}/activate` | جعلها «الأحدث» (للإرجاع: يُرفع أولاً إصدار جديد بمحتوى قديم) |
| GET | `/admin/audit` | سجل كل تغييرات اللوحة (من، متى، ماذا) |
| GET | `/admin/telemetry/by-brick` | لكل لبنة/وصفة: n، نجاح، تراجع، حسب بناء ويندوز (k ≥ 5) |

كل `/admin/*` يتطلب ترويسة `Cf-Access-Jwt-Assertion` صالحة (RS256 من `https://<team>.cloudflareaccess.com/cdn-cgi/access/certs`، و`aud` = `ACCESS_AUD`).

---

### Task A: حزمة المعرفة والتحقق على الجهاز (Opus)
**Interfaces — Produces (`NeuroFix.Core.Knowledge`):**
```csharp
public sealed record KnowledgePack(int Format, int Version, DateTimeOffset CreatedAt, string MinAppVersion,
    IReadOnlyList<DiagnosisRule> Rules, IReadOnlyList<JsonElement> Recipes, Suspensions Suspended, string? Notes);
public sealed record Suspensions(IReadOnlyList<string> BrickIds, IReadOnlyList<string> RecipeIds);
public sealed record TrustedKey(string KeyId, byte[] SubjectPublicKeyInfo);
public enum PackRejectReason { None, Malformed, UnknownKey, BadSignature, OlderVersion, UnsupportedFormat, AppTooOld }
public sealed record PackVerification(bool Ok, PackRejectReason Reason, KnowledgePack? Pack);
public static class PackVerifier {
    public static PackVerification Verify(ReadOnlySpan<byte> packJson, string sigJson, IReadOnlyList<TrustedKey> keys, int installedVersion, string appVersion); }
public interface ISuspensionSource { Suspensions Current { get; } }
public sealed class KnowledgeStore { // يدير الحالية + السابقة + المضمّنة على القرص
    public KnowledgeStore(string directory, IReadOnlyList<TrustedKey> keys, string appVersion);
    public KnowledgePack Current { get; }                       // دائماً غير فارغة (المضمّنة كحد أدنى)
    public PackVerification TryInstall(byte[] packJson, string sigJson); }
public static class BaselinePack { public static KnowledgePack Load(); } // مورد مضمّن، موثوق لأنه جزء من التطبيق الموقّع
```
- انقل `src/NeuroFix.Sections.Performance/Rules/performance.rules.json` حرفياً إلى `rules` في `baseline.pack.json` (مورد مضمّن في Core)، **ولا تحذف** الملف القديم (Task F يحوّل الاستخدام).
- `TrustedKeys.cs`: قائمة فارغة الآن مع تعليق: «يضيف المطوّر مفتاحه العام هنا بعد `PackSigner keygen`».
- [ ] اختبارات: `Valid_pack_verifies`, `One_byte_change_fails`, `Unknown_key_rejected`, `Older_or_equal_version_rejected`, `Malformed_json_rejected_without_throw`, `Unsupported_format_rejected`, `App_too_old_rejected`, `Store_falls_back_to_previous_then_baseline`, `Baseline_contains_performance_rules` (5 قواعد). المفاتيح تُولَّد بـ `ECDsa.Create(ECCurve.NamedCurves.nistP256)` داخل الاختبار.
- [ ] فرع `task/p2-a-pack`، PR، CI أخضر.

### Task B: `NeuroFix.PackSigner` (Opus)
سطر أوامر .NET (`net10.0`، `OutputType=Exe`) يعمل على جهاز المطوّر:
- `keygen --out <dir>`: يولّد P-256؛ يكتب `private.key.pem` (PKCS#8 **مشفّر بكلمة مرور** تُطلب تفاعلياً مرتين، `PbeEncryptionAlgorithm.Aes256Cbc`، تكرارات ≥ 600000) و`public.key.pem` ويطبع `keyId` وسطر C# جاهز للصقه في `TrustedKeys.cs`.
- `sign --pack pack.json --key private.key.pem --out pack.sig`: يطلب كلمة المرور، يتحقق أن `pack.json` JSON صالح بالصيغة 1، يوقّع البايتات كما هي، ثم **يتحقق من توقيعه** قبل الكتابة.
- `verify --pack --sig --pub`.
- `bump --pack`: يزيد `version` ويحدّث `createdAt` (يعيد كتابة الملف بتنسيق ثابت).
- رسائل بالعربية الفصحى. لا يقبل كلمة المرور كمعامل سطر أوامر (لا تظهر في سجل الأوامر)؛ للاختبارات فقط متغير بيئة `NEUROFIX_SIGNER_TEST_PASSWORD`.
- `README.md` في المجلد يشرح لمبتدئ: أين يحفظ المفتاح، والنسخة الاحتياطية المشفّرة، وماذا يفعل إن ضاع.
- [ ] اختبارات: `Keygen_then_sign_then_verify`, `Wrong_password_fails`, `Signature_matches_PackVerifier_format` (اختبر الصيغة: 64 بايت P1363، keyId 8 hex)، `Refuses_invalid_pack_json`, `Bump_increments_version`.
- [ ] فرع `task/p2-b-signer`، PR، CI أخضر.

### Task C: السيرفر `server/` (Sonnet)
- Worker بـ TypeScript + Hono، `wrangler.jsonc` بالروابط: `DB` (D1)، `FLAGS` (KV)، `PACKS` (R2)، وأسرار: `INSTALL_HMAC_KEY`، `ACCESS_AUD`، `ACCESS_TEAM_DOMAIN`، `TRUSTED_PUBLIC_KEYS` (JSON). **معرّفات الموارد placeholders** — النشر الفعلي في Task F.
- `migrations/0001_init.sql`: `installs`، `telemetry_events` (الحقول المسموحة فقط)، `packs` (version, created_at, key_id, r2_key, active)، `audit_log` (at, actor_email, action, details_json)، `rate_counters`.
- التحقق من التوقيع بـ WebCrypto (`ECDSA`, `P-256`, `SHA-256`) — نفس صيغة العقد.
- مخطط القياس: تحقق يدوي صارم (نوع، طول، نمط، قيم مسموحة)؛ أي مفتاح غير معروف ← 400.
- تحقق JWT لـ Access (جلب الشهادات مع تخزين مؤقت، `aud`، `exp`، `iss`).
- كل تعديل في `/admin` يُكتب في `audit_log` مع بريد المستخدم من JWT.
- [ ] اختبارات (Vitest + pool-workers، محلياً): `install_returns_token`, `telemetry_rejects_unknown_field`, `telemetry_rejects_bad_token`, `telemetry_rate_limited`, `admin_requires_access_jwt`, `pack_upload_rejects_bad_signature`, `pack_upload_rejects_older_version`, `flags_roundtrip_and_audit_logged`, `overview_hides_groups_under_5`.
- [ ] `npm test` أخضر محلياً، فرع `task/p2-c-server`، PR (CI .NET لا يتأثر).

### Task D: `NeuroFix.Cloud` + شاشة الموافقة (Sonnet)
**Interfaces — Produces (`NeuroFix.Cloud`, net10.0):**
```csharp
public sealed record CloudOptions(Uri BaseUrl, TimeSpan Timeout);
public interface ICloudClient {
    Task<string?> EnsureInstallTokenAsync(CancellationToken ct);
    Task<FlagsSnapshot?> GetFlagsAsync(CancellationToken ct);
    Task<(byte[] Pack, string Sig)?> DownloadLatestPackAsync(int installedVersion, CancellationToken ct);
    Task<bool> SendTelemetryAsync(IReadOnlyList<TelemetryEvent> events, CancellationToken ct); }
public sealed record FlagsSnapshot(IReadOnlyList<string> SuspendedBrickIds, IReadOnlyList<string> SuspendedRecipeIds, IReadOnlyDictionary<string,bool> Flags, string MinAppVersion, DateTimeOffset FetchedAt);
public sealed record TelemetryEvent(/* الحقول المسموحة في القيود العامة حرفياً */);
public static class TelemetrySanitizer { public static TelemetryEvent? Build(/* مدخلات من نتيجة الخطة */); } // يرفض أي قيمة لا تطابق الأنماط
public interface IConsentStore { bool TelemetryEnabled { get; set; } } // افتراضياً false، يُحفظ محلياً
public sealed class CachedFlags { public FlagsSnapshot? Current { get; } public Task RefreshAsync(CancellationToken ct); } // تخزين مؤقت 60 ثانية + آخر قيمة معروفة على القرص؛ لا يعتمد على Task A (Task F يربطه بـ ISuspensionSource)
```
- كل أخطاء الشبكة تُبتلع وتُسجّل محلياً؛ لا استثناء يصل للواجهة.
- **صفحة الإعدادات:** مفتاح «مشاركة نتائج مجهولة لتحسين الإصلاحات» (مطفأ افتراضياً) + رابط «ماذا نرسل بالضبط؟» يعرض قائمة الحقول بالفصحى. النصوص في resw عربي + إنجليزي.
- [ ] اختبارات (HttpMessageHandler وهمي): `No_telemetry_when_consent_off`, `Sanitizer_rejects_paths_and_names`, `Network_failure_returns_null_not_throw`, `Flags_cached_for_60s_then_refetched`, `Last_known_flags_survive_restart`.
- [ ] فرع `task/p2-d-cloud`، PR، CI أخضر.

### Task E: لوحة المطوّر `admin/` (Sonnet)
- تطبيق ثابت (Vite + TypeScript، بلا إطار ثقيل)، **عربي RTL، فصحى**، بنفس ألوان التطبيق الداكنة. يُنشر على Cloudflare Pages خلف Access (لا تسجيل دخول خاص بنا).
- الصفحات: نظرة عامة · مفاتيح الإيقاف (لكل لبنة معروفة: تشغيل/إيقاف مع تأكيد) · الأعلام · الحزم (رفع `pack.json`+`pack.sig`، القائمة، تفعيل) · نتائج الإصلاحات (جدول by-brick مع n والنسب) · سجل التغييرات.
- `src/api.ts` يغلّف العقد 2 حرفياً؛ وضع `--mock` محلي ببيانات وهمية للتطوير.
- [ ] اختبارات Vitest لمنطق العرض (k<5 يظهر «أقل من 5»، تأكيد قبل الإيقاف، رفض رفع حزمة بلا توقيع في الواجهة).
- [ ] `npm run build` و`npm test` أخضر محلياً، فرع `task/p2-e-admin`، PR.

### Task F: التجميع + CI + النشر + مراجعة أمنية (Opus — بعد A–E)
1. `EngineDataSource`: القواعد من `KnowledgeStore.Current` بدل الملف المضمّن؛ الإيقاف من `CachedFlags` + `pack.suspended` يُطبَّق **قبل** `FixPlanValidator` (مفتاح `plan.suspended_brick`)؛ تحديث الحزمة والأعلام في الخلفية عند البدء وكل ساعة.
2. القياس: بعد كل خطة، إن كانت الموافقة مفعّلة، `TelemetrySanitizer.Build` ← إرسال مجمّع.
3. CI: وظائف `server` و`admin` (`npm ci && npm test && npm run build`) على ubuntu.
4. **النشر (بموافقة صاحب المشروع وقت التنفيذ):** إنشاء D1/KV/R2 والأسرار وتطبيق Access ونشر Worker وPages عبر أدوات Cloudflare.
5. مراجعة أمنية مستقلة لـ A وB وC وF (التوقيع، التحقق، Access، المخطط، حدود المعدل).
