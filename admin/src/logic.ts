import type { Count, FlagsState, Suspended } from "./types";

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
};
export function actionLabel(a: string): string {
  return ACTIONS[a] ?? a;
}

export function formatDate(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return new Intl.DateTimeFormat("ar-EG-u-nu-latn", { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" }).format(d) + " UTC";
}
