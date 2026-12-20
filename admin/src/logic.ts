import type { CanaryPercent, Count, FlagsState, LabCheck, LiftBlock, RecipeCondition, RecipeState, RecipeStepDef, Suspended, SuspensionItem } from "./types";

export const K_THRESHOLD = 5;

/** يعرض عدّاداً مجمّعاً: الأقل من 5 يظهر «أقل من 5». */
export function formatCount(c: Count | null | undefined): string {
  if (c === null || c === undefined) return "—";
  if (c === "<5") return "أقل من 5";
  if (typeof c === "number" && c < K_THRESHOLD) return "أقل من 5";
  return new Intl.NumberFormat("ar-EG-u-nu-latn").format(c);
}

/** عزل اتجاه من اليسار لليمين (LRI … PDI): يبقى «9%» كما هو داخل نص عربي RTL ولا يظهر «%9». */
export const LRI = "\u2066";
export const PDI = "\u2069";
export function ltr(text: string): string {
  return `${LRI}${text}${PDI}`;
}

/** نسبة مئوية؛ تُخفى إذا أي من الطرفين تحت حد الخصوصية. الرقم و% معزولان باتجاه LTR. */
export function formatRatio(part: Count, total: Count): string {
  if (typeof part !== "number" || typeof total !== "number") return "—";
  if (total < K_THRESHOLD || total === 0) return "—";
  return ltr(`${Math.round((part / total) * 100)}%`);
}

/** رسالة التأكيد قبل تغيير حالة لبنة/وصفة. */
export function confirmMessage(id: string, title: string, suspend: boolean): string {
  return suspend
    ? `سيتوقف تنفيذ «${title}» (${id}) على كل الأجهزة خلال دقيقة تقريباً، وسترفض أي خطة تحتويه. هل تريد المتابعة؟`
    : `سيعاد تفعيل «${title}» (${id}) على كل الأجهزة. هل تريد المتابعة؟`;
}

/** يعيد حالة الأعلام بعد تبديل إيقاف لبنة (دون تعديل الأصل). */
export function withBrickSuspended(state: FlagsState, id: string, suspend: boolean): FlagsState {
  const set = new Set(state.suspended.brickIds);
  if (suspend) set.add(id);
  else set.delete(id);
  const suspended: Suspended = { ...state.suspended, brickIds: [...set].sort() };
  return { ...state, suspended };
}

export function withFlag(state: FlagsState, key: string, value: boolean): FlagsState {
  return { ...state, flags: { ...state.flags, [key]: value } };
}

export interface PackFilesCheck {
  ok: boolean;
  error?: string;
  version?: number;
  keyId?: string;
}

/** تحقق واجهة سريع قبل الرفع (السيرفر يتحقق من التوقيع فعلياً). لا يستبدل التحقق الأمني. */
export function validatePackFiles(packText: string | null, sigText: string | null): PackFilesCheck {
  if (!packText) return { ok: false, error: "اختر ملف pack.json." };
  if (!sigText) return { ok: false, error: "لا يمكن رفع حزمة بلا توقيع. اختر ملف pack.sig الناتج عن أداة التوقيع." };
  let pack: unknown;
  try {
    pack = JSON.parse(packText);
  } catch {
    return { ok: false, error: "ملف pack.json ليس JSON صالحاً." };
  }
  let sig: unknown;
  try {
    sig = JSON.parse(sigText);
  } catch {
    return { ok: false, error: "ملف pack.sig ليس JSON صالحاً." };
  }
  const p = pack as { format?: unknown; version?: unknown };
  if (p.format !== 1 || !Number.isInteger(p.version) || (p.version as number) < 1) {
    return { ok: false, error: "صيغة الحزمة غير مدعومة: يجب أن يكون format = 1 وversion عدداً صحيحاً موجباً." };
  }
  const s = sig as { keyId?: unknown; alg?: unknown; sig?: unknown };
  if (
    typeof s.keyId !== "string" ||
    !/^[0-9a-f]{8}$/.test(s.keyId) ||
    s.alg !== "ES256" ||
    typeof s.sig !== "string" ||
    s.sig.length === 0
  ) {
    return { ok: false, error: "ملف pack.sig ناقص: يلزم keyId (8 خانات hex) وalg = ES256 وsig." };
  }
  return { ok: true, version: p.version as number, keyId: s.keyId };
}

const ACTIONS: Record<string, string> = {
  "flags.update": "تعديل الأعلام",
  "suspend.brick": "إيقاف لبنة",
  "resume.brick": "إعادة تفعيل لبنة",
  "pack.upload": "رفع حزمة",
  "pack.activate": "تفعيل حزمة",
  "recipe.transition": "تغيير حالة وصفة",
  "recipe.activate_legacy": "تفعيل وصفة قديمة",
};
export function actionLabel(a: string): string {
  return ACTIONS[a] ?? a;
}

export function formatDate(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return new Intl.DateTimeFormat("ar-EG-u-nu-latn", { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" }).format(d) + " UTC";
}

// ───── الوصفات (م3) ─────


export const STATE_LABELS: Record<RecipeState, string> = {
  Proposed: "مقترحة",
  InLab: "قيد الاختبار",
  LabPassed: "اجتازت المختبر",
  Approved: "معتمدة (Canary)",
  Active: "منشورة",
  Suspended: "موقوفة",
  Rejected: "مرفوضة",
  NeedsRetest: "تحتاج إعادة اختبار",
};
export const stateLabel = (s: string): string => (s in STATE_LABELS ? STATE_LABELS[s as RecipeState] : s);

export const STATE_TONE: Record<RecipeState, "green" | "red" | "amber" | "blue" | "muted"> = {
  Proposed: "muted",
  InLab: "blue",
  LabPassed: "blue",
  Approved: "amber",
  Active: "green",
  Suspended: "red",
  Rejected: "red",
  NeedsRetest: "amber",
};

/** النسب المسموحة لوصفة جديدة: 5 ← 25 ← 100 فقط (قرار صاحب المشروع). */
export const CANARY_CHOICES: CanaryPercent[] = [5, 25, 100];

export type RecipeAction = "approve" | "changeCanary" | "reject" | "suspend" | "unsuspend" | "activateLegacy";

/** الأزرار المسموحة لكل حالة (جدول العقد 5؛ الفاعل admin). السيرفر هو المرجع النهائي. */
export function allowedActions(state: RecipeState, legacyEligible: boolean): RecipeAction[] {
  switch (state) {
    case "Proposed":
    case "InLab":
    case "NeedsRetest":
      return ["reject"];
    case "LabPassed":
      return legacyEligible ? ["approve", "activateLegacy", "reject"] : ["approve", "reject"];
    case "Approved":
      return ["changeCanary", "suspend"];
    case "Active":
      return ["suspend"];
    case "Suspended":
      return ["unsuspend"];
    default:
      return [];
  }
}

export const ACTION_LABELS: Record<RecipeAction, string> = {
  approve: "اعتماد",
  changeCanary: "تغيير النسبة",
  reject: "رفض",
  suspend: "إيقاف",
  unsuspend: "إلغاء الإيقاف",
  activateLegacy: "تفعيل وصفة قديمة",
};

/** زر التأكيد يُفعَّل فقط حين يطابق المكتوب معرّف الوصفة حرفياً، ومعه سبب غير فارغ (≤ 500). */
export function confirmIdMatches(typed: string, recipeId: string): boolean {
  return typed === recipeId;
}
export function reasonValid(reason: string): boolean {
  const t = reason.trim();
  return t.length >= 1 && t.length <= 500;
}
/** جاهزية نموذج الاعتماد/تغيير النسبة: نسبة مختارة من القائمة المسموحة + سبب + معرّف مطابق. */
export function approveReady(f: { canary: number | null; reason: string; typedId: string }, recipeId: string): boolean {
  return f.canary !== null && (CANARY_CHOICES as number[]).includes(f.canary) && reasonValid(f.reason) && confirmIdMatches(f.typedId, recipeId);
}
/** جاهزية بقية الإجراءات (رفض، إيقاف، إلغاء إيقاف، تفعيل قديمة). */
export function actionReady(f: { reason: string; typedId: string }, recipeId: string): boolean {
  return reasonValid(f.reason) && confirmIdMatches(f.typedId, recipeId);
}

/** روابط المصادر: https فقط (≤ 500)؛ غير ذلك يُعرض نصاً بلا رابط. */
export function safeSourceUrl(url: string | null | undefined): string | null {
  if (typeof url !== "string" || url.length === 0 || url.length > 500) return null;
  try {
    const u = new URL(url);
    return u.protocol === "https:" && u.hostname !== "" ? u.href : null;
  } catch {
    return null;
  }
}

const OP_LABELS: Record<string, string> = {
  Eq: "=",
  Gt: ">",
  Gte: "≥",
  Lt: "<",
  Lte: "≤",
  Exists: "موجود",
};
export function describeCondition(c: RecipeCondition): string {
  if (c.op === "Exists") return `${c.field} موجود`;
  const v = c.value ?? "";
  return ltr(`${c.field} ${OP_LABELS[c.op] ?? c.op} ${v}`);
}
export function describePrecondition(p: { evidenceKind: string; where?: RecipeCondition[] }): string {
  const conds = (p.where ?? []).map(describeCondition);
  return conds.length === 0
    ? `يوجد دليل من النوع ${ltr(p.evidenceKind)}`
    : `يوجد دليل من النوع ${ltr(p.evidenceKind)} تتحقق فيه كل الشروط: ${conds.join("، ")}`;
}
export function describeStepArgs(s: RecipeStepDef): string[] {
  return Object.entries(s.args ?? {}).map(([k, v]) => ltr(`${k} = ${v}`));
}
export function describeForEach(s: RecipeStepDef): string | null {
  const f = s.forEach;
  if (!f) return null;
  const conds = (f.where ?? []).map(describeCondition);
  return `لكل عنصر من ${ltr(f.evidenceKind)} (حتى ${f.max})${conds.length ? ` بشرط: ${conds.join("، ")}` : ""}`;
}

export const CHECK_LABELS: Record<LabCheck, string> = { pass: "نجح", fail: "فشل", not_reversible: "لا يُعكس" };
export const LEVEL_LABELS: Record<string, string> = { Safe: "آمن", Medium: "متوسط", Sensitive: "حساس" };
export const ROLLBACK_POLICY_LABELS: Record<string, string> = { auto: "تلقائي", ask: "بسؤال المستخدم", none: "بلا تراجع" };
export const VERDICT_LABELS: Record<string, string> = { Improved: "تحسّن", NoChange: "بلا تغيّر", Worse: "ساء", Inconclusive: "غير حاسم" };
export const SOURCE_KIND_LABELS: Record<string, string> = {
  internal: "داخلي",
  r1: "بحث 1",
  r2: "بحث 2",
  r3: "بحث 3",
  r4: "بحث 4",
  hypothesis: "فرضية",
};
export const shortCommit = (c: string): string => c.slice(0, 7);

/** عدد الوصفات التي تحتاج إعادة اختبار (للتنبيه البارز). */
export function needsRetestIds(rows: { recipeId: string; state: RecipeState }[]): string[] {
  return rows.filter((r) => r.state === "NeedsRetest").map((r) => r.recipeId);
}

export function fmtNumber(n: number): string {
  return ltr(new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 }).format(n));
}
export function fmtPercent(fraction: number): string {
  return ltr(`${Math.round(fraction * 100)}%`);
}
export function fmtCanary(p: number | null): string {
  return p === null ? "—" : ltr(`${p}%`);
}

// ───── رفع إيقاف الأجهزة (إجراء صريح مستقل) ─────

/** شرح القاعدة بالفصحى كما تُعرض فوق قائمة الإيقافات. */
export const LIFT_RULE_AR =
  "لا يُرفع إيقاف وصفة عن الأجهزة تلقائياً أبداً، حتى لو اعتمدت إصداراً جديداً منها. يُسمح بالرفع فقط إذا كان الإيقاف ناتجاً عن إجراء «إيقاف» على الوصفة (لا إيقافاً يدوياً من صفحة الأعلام)، وكانت الحزمة الموقّعة النشطة لا تحوي الإصدار الموقوف: إما لا تحوي الوصفة أصلاً، أو تحوي إصداراً أحدث منه. السبب: الأجهزة التي ما زالت تحمل حزمة فيها الإصدار الموقوف ستعود إلى تنفيذه فوراً عند رفع الإيقاف، مهما كانت نسبة Canary للإصدار الجديد.";

export const LIFT_BLOCK_LABELS: Record<LiftBlock, string> = {
  not_suspended: "الوصفة غير موقوفة على الأجهزة.",
  manual_suspension: "إيقاف يدوي من صفحة الأعلام: يُرفع من الصفحة نفسها فقط.",
  not_recipe_suspension: "مصدر الإيقاف غير معروف (أُضيف قبل تسجيل المصادر): يُعامل كإيقاف يدوي ويُرفع من صفحة الأعلام فقط.",
  no_active_pack: "لا توجد حزمة موقّعة نشطة بعد. وقّع حزمة جديدة وفعّلها أولاً.",
  pack_contains_suspended_version: "الحزمة النشطة ما زالت تحوي الإصدار الموقوف (أو أقدم منه). صدّر الوصفات ووقّع حزمة جديدة فيها إصدار أحدث أو بلا هذه الوصفة، ثم فعّلها.",
};

/** وصف حالة إيقاف واحد لصف الجدول. */
export function describeSuspension(i: SuspensionItem): string {
  const origin = i.manual ? "يدوي" : i.suspendedVersion !== null ? `من الوصفة (حتى الإصدار ${i.suspendedVersion})` : "غير معروف";
  const inPack = i.packRecipeVersion === null ? "غير موجودة في الحزمة النشطة" : `الإصدار ${i.packRecipeVersion} في الحزمة النشطة`;
  return `المصدر: ${origin} · ${inPack}`;
}

/** زر «رفع الإيقاف» يظهر فقط حين يسمح السيرفر (السيرفر هو المرجع ويعيد التحقق عند التنفيذ). */
export function canLift(i: SuspensionItem): boolean {
  return i.liftable && i.blockedBy === null && !i.manual && i.suspendedVersion !== null;
}
