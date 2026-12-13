/** مخطط القياس المجهول الصارم. أي مفتاح غير معروف = رفض كامل. */
export interface TelemetryEvent {
  installId: string;
  appVersion: string;
  packVersion: number;
  windowsBuild: number;
  arch: "x64" | "arm64" | "x86";
  hardwareClass: "laptop" | "desktop" | "unknown";
  problemSignature?: string;
  recipeId?: string;
  brickIds?: string[];
  recipeVersion?: number;
  metricKey?: string;
  before?: number;
  after?: number;
  outcome: "improved" | "no_change" | "worse" | "inconclusive" | "failed" | "rolled_back";
  at: string;
}

const ID = /^[a-z0-9][a-z0-9._-]{0,63}$/;
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const VERSION = /^\d{1,4}\.\d{1,4}\.\d{1,4}(-[0-9A-Za-z.]{1,16})?$/;
const DAY = /^\d{4}-\d{2}-\d{2}$/;
const REQUIRED = ["installId", "appVersion", "packVersion", "windowsBuild", "arch", "hardwareClass", "outcome", "at"];
const OPTIONAL = ["problemSignature", "recipeId", "brickIds", "recipeVersion", "metricKey", "before", "after"];
const ALLOWED = new Set([...REQUIRED, ...OPTIONAL]);
const ARCH = ["x64", "arm64", "x86"];
const HW = ["laptop", "desktop", "unknown"];
const OUTCOME = ["improved", "no_change", "worse", "inconclusive", "failed", "rolled_back"];

const isInt = (v: unknown, min: number, max: number): v is number =>
  typeof v === "number" && Number.isInteger(v) && v >= min && v <= max;
const isId = (v: unknown): v is string => typeof v === "string" && ID.test(v);
const isNum = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v) && Math.abs(v) < 1e12;

export type Parsed = { ok: true; event: TelemetryEvent } | { ok: false; error: string };

export function parseTelemetryEvent(raw: unknown): Parsed {
  if (raw === null || typeof raw !== "object" || Array.isArray(raw)) return { ok: false, error: "الحدث ليس كائناً" };
  const o = raw as Record<string, unknown>;
  for (const k of Object.keys(o)) if (!ALLOWED.has(k)) return { ok: false, error: `حقل غير مسموح: ${k.slice(0, 32)}` };
  for (const k of REQUIRED) if (o[k] === undefined) return { ok: false, error: `حقل مفقود: ${k}` };

  if (typeof o["installId"] !== "string" || !UUID.test(o["installId"])) return { ok: false, error: "installId" };
  if (typeof o["appVersion"] !== "string" || !VERSION.test(o["appVersion"])) return { ok: false, error: "appVersion" };
  if (!isInt(o["packVersion"], 0, 1_000_000)) return { ok: false, error: "packVersion" };
  if (!isInt(o["windowsBuild"], 10000, 99999)) return { ok: false, error: "windowsBuild" };
  if (typeof o["arch"] !== "string" || !ARCH.includes(o["arch"])) return { ok: false, error: "arch" };
  if (typeof o["hardwareClass"] !== "string" || !HW.includes(o["hardwareClass"])) return { ok: false, error: "hardwareClass" };
  if (typeof o["outcome"] !== "string" || !OUTCOME.includes(o["outcome"])) return { ok: false, error: "outcome" };
  if (typeof o["at"] !== "string" || !DAY.test(o["at"]) || Number.isNaN(Date.parse(o["at"]))) return { ok: false, error: "at" };
  if (o["problemSignature"] !== undefined && !isId(o["problemSignature"])) return { ok: false, error: "problemSignature" };
  if (o["recipeId"] !== undefined && !isId(o["recipeId"])) return { ok: false, error: "recipeId" };
  if (o["metricKey"] !== undefined && !isId(o["metricKey"])) return { ok: false, error: "metricKey" };
  if (o["recipeVersion"] !== undefined && !isInt(o["recipeVersion"], 0, 1_000_000)) return { ok: false, error: "recipeVersion" };
  if (o["before"] !== undefined && !isNum(o["before"])) return { ok: false, error: "before" };
  if (o["after"] !== undefined && !isNum(o["after"])) return { ok: false, error: "after" };
  if (o["brickIds"] !== undefined) {
    const b = o["brickIds"];
    if (!Array.isArray(b) || b.length > 20 || !b.every(isId)) return { ok: false, error: "brickIds" };
  }
  return { ok: true, event: o as unknown as TelemetryEvent };
}
