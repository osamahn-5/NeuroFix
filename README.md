# نورو فيكس (NeuroFix)

خبير صيانة الكمبيوتر الذكي لويندوز: يفحص، يشخّص السبب، يصلح بأمان، يقيس النتيجة، ويتراجع إذا لزم.

- وثيقة التصميم: `docs/superpowers/specs/2026-12-12-neurofix-design.md`
- خطط التنفيذ: `docs/superpowers/plans/`
- أين وصلنا: `PROGRESS.md`
- قواعد العمل: `CLAUDE.md`

## البناء
يُبنى ويُختبر تلقائياً على ويندوز عبر GitHub Actions (فحص `ci`).
محلياً على ويندوز: `dotnet build NeuroFix.slnx` ثم `dotnet test NeuroFix.slnx`.
