# نورو فيكس (NeuroFix)

خبير صيانة الكمبيوتر الذكي لويندوز: يفحص، يشخّص السبب، يصلح بأمان، يقيس النتيجة، ويتراجع إذا لزم.

> **⚠️ ليس مفتوح المصدر.** المستودع معروض للاطلاع فقط، وجميع الحقوق محفوظة — راجع [LICENSE](LICENSE).
> لا يُسمح بنسخ الكود أو استخدامه أو إعادة توزيعه أو بيعه دون إذن خطي.
>
> **Not open source.** Viewing only, all rights reserved — see [LICENSE](LICENSE).
>
> حزم المعرفة التي يقبلها التطبيق موقّعة بمفتاح خاص لا يوجد في هذا المستودع؛ أي نسخة معدّلة لن تتلقى تحديثات المعرفة الرسمية.

- وثيقة التصميم: `docs/superpowers/specs/2026-12-12-neurofix-design.md`
- خطط التنفيذ: `docs/superpowers/plans/`
- أين وصلنا: `PROGRESS.md`
- قواعد العمل: `CLAUDE.md`

## البناء
يُبنى ويُختبر تلقائياً على ويندوز عبر GitHub Actions (فحص `ci`).
محلياً على ويندوز: `dotnet build NeuroFix.slnx` ثم `dotnet test NeuroFix.slnx`.

## الأمان
هذه خطوات يدوية تُنفَّذ مرة واحدة من موقع GitHub (لا تُكتب في الكود):

1. **الفرع `main`:** العمل حالياً مباشرة على `main` بلا طلبات دمج (قبل النشر). لا تفعّل «Require a pull request before merging» الآن لأنه يمنع الدفع المباشر. يُعاد تفعيل الحماية قبل الإطلاق العام.
2. **فحص الأسرار:** من **Settings** ثم **Code security**، فعّل **Secret scanning** و**Push protection**.
3. **تنبيهات Dependabot:** من نفس صفحة **Code security**، فعّل **Dependabot alerts**.
