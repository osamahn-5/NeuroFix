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
