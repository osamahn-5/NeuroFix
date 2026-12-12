# نورو فيكس (NeuroFix)

خبير صيانة الكمبيوتر الذكي لويندوز: يفحص، يشخّص السبب، يصلح بأمان، يقيس النتيجة، ويتراجع إذا لزم.

- وثيقة التصميم: `docs/superpowers/specs/2026-12-12-neurofix-design.md`
- خطط التنفيذ: `docs/superpowers/plans/`
- أين وصلنا: `PROGRESS.md`
- قواعد العمل: `CLAUDE.md`

## البناء
يُبنى ويُختبر تلقائياً على ويندوز عبر GitHub Actions (فحص `ci`).
محلياً على ويندوز: `dotnet build NeuroFix.slnx` ثم `dotnet test NeuroFix.slnx`.

## الأمان
هذه خطوات يدوية تُنفَّذ مرة واحدة من موقع GitHub (لا تُكتب في الكود):

1. **حماية الفرع `main`:** من **Settings** ثم **Branches** (أو **Rules**)، أضف قاعدة للفرع `main`، وفعّل:
   - **Require a pull request before merging** (لا دمج مباشر).
   - **Require status checks to pass**، واختر فحص **`ci`**.
2. **فحص الأسرار:** من **Settings** ثم **Code security**، فعّل **Secret scanning** و**Push protection**.
3. **تنبيهات Dependabot:** من نفس صفحة **Code security**، فعّل **Dependabot alerts**.
