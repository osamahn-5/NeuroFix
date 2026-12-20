# نشر السيرفر ولوحة المطوّر

السيرفر ولوحة المطوّر يعملان في Worker واحد اسمه `neurofix` على حساب Cloudflare الخاص بصاحب المشروع:

- `https://neurofix.neurofix.workers.dev/v1/*` — واجهة التطبيق (عامة).
- `https://neurofix.neurofix.workers.dev/admin/*` — واجهة اللوحة (محمية بـ Cloudflare Access).
- `https://neurofix.neurofix.workers.dev/dash/` — لوحة المطوّر (محمية بـ Cloudflare Access، بريد المطوّر فقط، رمز لمرة واحدة عبر البريد).

## خطوات البناء
```
cd admin && npm ci && npx vite build --base /dash/ --outDir ../server/deploy/dist-admin
cd ../server && npm ci
node deploy/build-dash.mjs deploy/dist-admin
npx esbuild deploy/entry.ts --bundle --format=esm --minify --platform=neutral --target=es2022 \
  --main-fields=module,main --conditions=workerd,worker,browser --outfile=deploy/out/worker.js
```
ثم يُرفع `deploy/out/worker.js` مع الربطات الموجودة في `wrangler.jsonc`.
عند إعادة الرفع يجب الإبقاء على السر `INSTALL_HMAC_KEY` (خيار `keep_bindings: ["secret_text"]` في واجهة Cloudflare)، وإلا تبطل توكنات الأجهزة المسجّلة.

## الأمان
- السر الوحيد `INSTALL_HMAC_KEY` مولَّد عشوائياً داخل Cloudflare ولم يُكتب في أي ملف أو محادثة.
- `TRUSTED_PUBLIC_KEYS` فارغ حتى يولّد المطوّر مفتاح التوقيع على جهازه بـ `tools/NeuroFix.PackSigner`؛ تُضاف القيمة العامة فقط.
- كوكي Access مضبوط على `SameSite=Lax` و`HttpOnly`، ومدة الجلسة 12 ساعة.
- لا توجد قاعدة Rate Limiting من Cloudflare لأن `workers.dev` بلا نطاق خاص؛ الحد الحالي داخل الـWorker (10 تسجيلات/ساعة لكل بصمة عنوان، 50 حدثاً/يوم لكل جهاز). عند ربط نطاق خاص تُضاف قاعدة WAF.

## م3: الوصفات والمختبر

### قاعدة البيانات (D1)
الترحيل الجديد `migrations/0002_recipes.sql` يضيف جداول `recipes` و`recipe_state_history` و`lab_runs` و`lab_token_uses`،
ومحفّزات تمنع تعديل السجل التاريخي أو حذفه، وتمنع الاعتماد أو التفعيل دون المرور بالحالات الصحيحة.
يُطبَّق **مرة واحدة قبل** رفع الـWorker الجديد (وإلا فشلت مسارات `/admin/recipes` و`/lab/results`):
```
cd server && npx wrangler d1 migrations apply neurofix --remote
```
الترحيل إضافي فقط (لا يمس جداول `0001`)، ولا تراجع عنه إلا بحذف الجداول يدوياً.

الترحيل `migrations/0003_suspension_origins_legacy_active.sql` (يُطبَّق بالأمر نفسه، قبل رفع الـWorker) يضيف جدول `recipe_suspension_origins`
(مصدر كل إيقاف وصفة: من الوصفة أو يدوي)، ويضيّق محفّز `Active` ليقبل `LabPassed ← Active` للوصفات الخمس القديمة بالإصدار 1 فقط.
المعرّفات الموقوفة في KV قبل هذا الترحيل تُعامل كإيقاف يدوي (تُرفع من صفحة الأعلام فقط).

### متغيرات المختبر (`vars` في `wrangler.jsonc` — ليست أسراراً)
| المتغير | القيمة | المعنى |
|---|---|---|
| `LAB_OIDC_AUDIENCE` | `neurofix-lab` | جمهور رمز GitHub OIDC الذي يطلبه المختبر |
| `LAB_REPOSITORY_ID` | `1494094481` | المعرّف الرقمي للمستودع (`gh api repos/osamahn-5/NeuroFix --jq .id`)؛ يمنع مستودعاً أُعيد تسميته أو نسخة بالاسم نفسه |
| `LAB_REPOSITORY` | `osamahn-5/NeuroFix` | اسم المستودع |
| `LAB_WORKFLOW_REF` | `osamahn-5/NeuroFix/.github/workflows/lab.yml@refs/heads/main` | سير العمل الوحيد المسموح له بالرفع، ومن `main` فقط |

لا يلزم أي سرّ في GitHub ولا في Cloudflare للمختبر: الهوية رمز OIDC قصير العمر يصدره GitHub نفسه.
مسار `/lab/results` **يجب أن يبقى خارج** تطبيق Cloudflare Access (Access يغطي `/admin/*` و`/dash/*` فقط)،
وإلا رُفضت نتائج المختبر. بعد النشر: شغّل `lab.yml` يدوياً على `main` (يختبر الصورتين `windows-2022` و`windows-2025`)
وتأكد من ظهور الوصفات الخمس بحالة «اجتازت المختبر» في اللوحة.

### دورة نشر الوصفات إلى الأجهزة
السيرفر **لا يوقّع أبداً** ولا يملك المفتاح الخاص؛ التوقيع على جهاز المطوّر فقط:

1. **الاعتماد في اللوحة:** شاشة الوصفة ← «اعتماد» بنسبة Canary (5 أو 25 أو 100) مع كتابة معرّف الوصفة للتأكيد،
   أو «تفعيل وصفة قديمة» للوصفات الخمس من م1.
2. **التصدير:** زر «تصدير للحزمة» في صفحة «الوصفات» ينزّل `export.json` (= `GET /admin/recipes/export`:
   الوصفات `Approved`/`Active` بحالتها ونسبتها، وقائمة الموقوفة).
3. **دمج الوصفات في الحزمة** (على جهاز المطوّر):
   ```
   dotnet run --project tools/NeuroFix.PackSigner -- recipes --pack pack.json --from export.json
   ```
   يستبدل `recipes` في الحزمة بما في التصدير، ويضيف الموقوفة إلى `suspended.recipeIds`، ويرفض أي وصفة معطوبة قبل الكتابة.
4. **رفع رقم الإصدار:**
   ```
   dotnet run --project tools/NeuroFix.PackSigner -- bump --pack pack.json
   ```
5. **التوقيع:**
   ```
   dotnet run --project tools/NeuroFix.PackSigner -- sign --pack pack.json --key <private.key.pem> --out pack.sig
   ```
   يرفض حزمة بلا وصفات إلا مع `--allow-empty-recipes` (حزمة بلا وصفات = لا إصلاحات على الأجهزة).
6. **الرفع:** صفحة «الحزم» في اللوحة ← `pack.json` + `pack.sig`. السيرفر يرفض (422 `recipe_state_mismatch` مع المعرّفات)
   أي حزمة فيها وصفة ليست `Approved`/`Active` في D1، أو بتعريف مختلف، أو بنسبة Canary مختلفة — عندها أعد التصدير من الخطوة 2.
7. **التفعيل:** «تفعيل» الإصدار الجديد في صفحة «الحزم»؛ الأجهزة تجلبه خلال ساعة.

**الإيقاف الطارئ** لا يحتاج حزمة جديدة: «إيقاف» الوصفة في اللوحة يضيفها فوراً إلى `suspended.recipeIds` في الأعلام،
والأجهزة ترفض أي خطة منها قبل التنفيذ. ثم تُدرج في الحزمة التالية عبر الخطوة 3.

### بصمة الوصفة
السيرفر يحسب SHA-256 على بايتات UTF-8 لنص الوصفة كما رفعه المختبر، والمختبر يرفع بايتات ملف `lab/recipes/<id>.json`
حرفياً (بلا إعادة تسلسل). لذلك `.gitattributes` يضبط `lab/recipes/** -text` (لا تحويل CRLF على ويندوز)، والملفات بلا BOM.
أي تعديل على ملف وصفة = بصمة جديدة: يجب رفع `version` معه وإلا رفض السيرفر بـ 409 `definition_changed`.
المتجه المشترك للاختبار: `tests/fixtures/recipe-fingerprint/` (يتحقق منه `NeuroFix.Lab.Tests` و`server/test/fingerprint.test.ts`).
