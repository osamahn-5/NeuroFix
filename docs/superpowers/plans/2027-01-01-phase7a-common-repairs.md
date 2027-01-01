# م7أ — مكتبة الإصلاحات الشائعة (الدفعة الأولى) — خطة التنفيذ

> **طريقة العمل:** وكيل واحد، مهمة واحدة في كل مرة، مباشرة على `main`، تحقق محلي بـ `./scripts/verify-local.sh` قبل كل دفع (راجع `CLAUDE.md`).

**الهدف:** إضافة ست وصفات لمشاكل شائعة جداً (الطباعة، الصوت، تحديثات ويندوز، الساعة) بلبنات مغلقة جديدة، مع كشف تلقائي ومقياس قبل/بعد وسيناريو مختبر لكل وصفة.

**البحث المرجعي:** `docs/research/2027-01-common-windows-problems.md` (التصنيف أ).

**المعمارية:** مشروع قسم جديد `src/NeuroFix.Sections.Repair` بنفس نمط قسم الأداء: فاحصات تُنتج أدلة، لبنات `IFixBrick` بمعاملات من قوائم مغلقة فقط، ومقاييس `IMetricSampler`. يُضاف `CompositeScanner` في `NeuroFix.Core/Diagnosis` ليجمع فاحصات الأقسام في فاحص واحد للمحرك والمختبر.

## القيود العامة
- لا أوامر حرة: أسماء الخدمات من قائمة مغلقة ثابتة في الكود؛ الأدوات الخارجية (w32tm) تُستدعى بمسار كامل من `System32` ومعاملات ثابتة لا تُبنى من مدخلات.
- كل لبنة تتطلب صلاحيات مدير تُسجّل في كتالوج المساعد المرفوع (`NeuroFix.Elevated`) وتمر بالمراجعة الأمنية المستقلة.
- بيانات الجهاز (أسماء الملفات في مجلد الطباعة، مخرجات الأدوات) غير موثوقة: لا تُعرض ولا تُرسل، تُعدّ فقط.
- المقاييس حقيقية فقط؛ لا أرقام تحسن تقديرية.
- نصوص الواجهة بالفصحى مع مقابل إنجليزي في ملفي resw.
- الوصفات الجديدة `version: 1` وحالتها `Proposed`، ولا تُعلَّم `legacy` (تمر بـ Canary بعد الاعتماد).

## مراكز الخطر (Review Focus)
1. خدمة غير موجودة على الجهاز (مثل الصوت على بعض النسخ): اللبنة ترجع «غير منطبق» ولا تفشل الخطة كلها بطريقة مضللة.
2. مسار مجلد الطباعة: يُحسب من واجهة المجلدات المعروفة لا من متغيرات البيئة، والحذف عبر `SafeDeleter` داخل الجذر فقط (لا روابط رمزية).
3. مزامنة الوقت بلا إنترنت أو مع حظر UDP 123: الفاحص يرجع «غير معروف» ولا يطلق القاعدة؛ اللبنة تفشل بمفتاح واضح.
4. التراجع عن استعادة الخدمة يعيد نوع التشغيل والحالة السابقين حرفياً من اللقطة، واللقطة تُعامل كبيانات غير موثوقة (تُقبل فقط قيم التعداد المعروفة).
5. لا تُغيّر أي خدمة خارج القائمة المغلقة حتى لو وصل اسمها في الوصفة أو الحزمة.

## جدول المهام

| المهمة | المجلدات | يعتمد على |
|---|---|---|
| R1 أساس القسم والفاحصات والمقاييس | `src/NeuroFix.Core/Diagnosis/CompositeScanner.cs`، `src/NeuroFix.Sections.Repair/**`، `tests/NeuroFix.Sections.Repair.Tests/**`، `NeuroFix.slnx` | — |
| R2 اللبنات والكتالوج والتركيب | `src/NeuroFix.Sections.Repair/Fixes/**`، `src/NeuroFix.Elevated/IElevatedBrickCatalog.cs`، `src/NeuroFix.Composition/EngineDataSource.cs`، `lab/NeuroFix.Lab/LabEngine.cs` | R1 |
| R3 القواعد والوصفات والنصوص | `src/NeuroFix.Core/Knowledge/baseline.pack.json` (قواعد فقط)، `lab/recipes/*.json`، ملفا resw في `src/NeuroFix.App/Strings` | R2 |
| R4 سيناريوهات المختبر | `lab/NeuroFix.Lab/Scenarios/**` | R3 |
| R5 مراجعة أمنية مستقلة + تشغيل المختبر حتى النجاح | — | R4 |

## R1 — الأساس
- `CompositeScanner(IEnumerable<IScanner>)` : `IScanner` — يجمع أدلة الفاحصات بالترتيب؛ فشل فاحص واحد لا يُسقط الباقين (يُتجاهل دليله مع سجل داخلي). اختبارات: الجمع، العزل عند الاستثناء، الإلغاء.
- `IServiceControl` (واجهة قابلة للحقن): `TryQuery(name, out ServiceSnapshot)`، `TrySetStartType(name, ServiceStartMode)`، `TryStart(name, timeout)`، `TryStop(name, timeout)`. تنفيذ حقيقي عبر `System.ServiceProcess.ServiceController` و`ChangeServiceConfig` (advapi32) لنوع التشغيل.
- `RepairServices` : القائمة المغلقة ومجموعاتها ونوع التشغيل الافتراضي لكل خدمة:
  - `print`: `Spooler` (Automatic)
  - `audio`: `AudioEndpointBuilder` ثم `Audiosrv` (Automatic)
  - `update`: `wuauserv` (Manual)، `BITS` (Manual)، `CryptSvc` (Automatic)
  - `time`: `W32Time` (Manual)
- فاحصات:
  - `ServiceStateScanner` → دليل `service.group` لكل مجموعة: `group`، `present` (هل الخدمات موجودة)، `down` (true إن كانت أي خدمة موجودة معطّلة أو متوقفة بينما نوعها الافتراضي Automatic، أو معطّلة إن كان الافتراضي Manual).
  - `SpoolQueueScanner` → دليل `print.queue`: `accessible`، `staleFiles` (ملفات .SPL/.SHD أقدم من 10 دقائق).
  - `TimeOffsetScanner` → دليل `time.offset`: `known`، `offsetSeconds` (قيمة مطلقة مقربة) عبر عميل SNTP صغير (`time.windows.com`، مهلة ثانيتان، محاولة واحدة). يعمل في الفحص العميق فقط.
- مقاييس: `svc.print_down`، `svc.audio_down`، `svc.update_down`، `svc.time_down` (علم 0/1)، `print.stale_files` (عدد)، `time.offset_s` (ثوانٍ).

## R2 — اللبنات
- `repair.restore_service_group` (مدير، Medium): معامل `group` (enum: print/audio/update/time). يعيد كل خدمة موجودة في المجموعة إلى نوع تشغيلها الافتراضي إن كانت Disabled، ثم يشغّل الخدمات التي نوعها Automatic. اللقطة: نوع التشغيل والحالة لكل خدمة. التراجع: يعيدها كما كانت.
- `repair.clear_print_queue` (مدير، Medium): يوقف Spooler، يحذف ملفات .SPL/.SHD فقط من `System32\spool\PRINTERS` عبر `SafeDeleter`، ثم يعيد Spooler لحالته. غير قابل للتراجع (المهام العالقة تُحذف) — `rollbackPolicy: none`.
- `repair.resync_time` (مدير، Safe): يضمن تشغيل W32Time ثم يستدعي `%System32%\w32tm.exe /resync /force` بمعاملات ثابتة ومهلة 60 ثانية. غير قابل للتراجع (لا معنى لإعادة ساعة خاطئة).
- `RepairFixCatalog.CreateAdminBricks()`؛ تضاف إلى `IElevatedBrickCatalog` وإلى `EngineDataSource.CreateDefault` وإلى `LabEngine.CreateReal` (مع `CompositeScanner` ومقاييس القسم).

## R3 — القواعد والوصفات
قواعد (قسم Hardware/Updates/Network) ووصفات:
- `repair.print_service_down` ← `recipe.repair.print_service` (verify: `svc.print_down` أقل أفضل)
- `repair.print_queue_stuck` ← `recipe.repair.print_queue` (verify: `print.stale_files`)
- `repair.audio_service_down` ← `recipe.repair.audio_service`
- `repair.update_services_down` ← `recipe.repair.update_services`
- `repair.time_service_down` ← `recipe.repair.time_service`
- `repair.clock_off` (offsetSeconds ≥ 120) ← `recipe.repair.clock_resync` (verify: `time.offset_s`)
نصوص `Cause_Repair_*` بالفصحى والإنجليزية.

## R4 — السيناريوهات
لكل وصفة سيناريو يحفظ الحالة الأصلية، يفتعل العطل (تعطيل/إيقاف الخدمات، ملفات طباعة قديمة وهمية، تأخير الساعة 10 دقائق)، يتحقق من الإصلاح والتراجع، ويعيد الجهاز في `CleanupAsync` دائماً.
