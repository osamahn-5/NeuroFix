export interface FlagsConfig {
  suspended: { brickIds: string[]; recipeIds: string[] };
  flags: Record<string, boolean>;
  minAppVersion: string;
}

export const DEFAULT_FLAGS: FlagsConfig = {
  suspended: { brickIds: [], recipeIds: [] },
  flags: {},
  minAppVersion: "0.1.0",
};

const ID = /^[a-z0-9][a-z0-9._-]{0,63}$/;
const VER = /^\d{1,4}\.\d{1,4}\.\d{1,4}$/;
const isObj = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);
const idList = (v: unknown): v is string[] =>
  Array.isArray(v) && v.length <= 500 && v.every((x) => typeof x === "string" && ID.test(x));

/** تحقق صارم من تعديل الأعلام؛ الحقول المحذوفة تبقى كما هي. */
export function applyFlagsUpdate(current: FlagsConfig, body: unknown): FlagsConfig | string {
  if (!isObj(body)) return "الجسم ليس كائناً";
  for (const k of Object.keys(body)) if (!["suspended", "flags", "minAppVersion"].includes(k)) return `حقل غير معروف: ${k.slice(0, 32)}`;
  const next: FlagsConfig = structuredClone(current);
  if (body["suspended"] !== undefined) {
    const s = body["suspended"];
    if (!isObj(s)) return "suspended";
    for (const k of Object.keys(s)) if (k !== "brickIds" && k !== "recipeIds") return `suspended.${k.slice(0, 32)}`;
    if (s["brickIds"] !== undefined) {
      if (!idList(s["brickIds"])) return "suspended.brickIds";
      next.suspended.brickIds = [...new Set(s["brickIds"])];
    }
    if (s["recipeIds"] !== undefined) {
      if (!idList(s["recipeIds"])) return "suspended.recipeIds";
      next.suspended.recipeIds = [...new Set(s["recipeIds"])];
    }
  }
  if (body["flags"] !== undefined) {
    const f = body["flags"];
    if (!isObj(f) || Object.keys(f).length > 100) return "flags";
    const out: Record<string, boolean> = {};
    for (const [k, v] of Object.entries(f)) {
      if (!ID.test(k) || typeof v !== "boolean") return "flags";
      out[k] = v;
    }
    next.flags = out;
  }
  if (body["minAppVersion"] !== undefined) {
    if (typeof body["minAppVersion"] !== "string" || !VER.test(body["minAppVersion"])) return "minAppVersion";
    next.minAppVersion = body["minAppVersion"];
  }
  return next;
}

export async function loadFlags(kv: KVNamespace): Promise<FlagsConfig> {
  const stored = await kv.get<Partial<FlagsConfig>>("config", "json");
  return {
    suspended: {
      brickIds: stored?.suspended?.brickIds ?? [],
      recipeIds: stored?.suspended?.recipeIds ?? [],
    },
    flags: stored?.flags ?? {},
    minAppVersion: stored?.minAppVersion ?? DEFAULT_FLAGS.minAppVersion,
  };
}
