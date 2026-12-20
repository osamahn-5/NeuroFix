// مخطط الوصفة (العقد 1) — مطابق لمحلّل C# (RecipeParser) على ملفات tests/fixtures/recipes نفسها.
// كل قيمة هنا غير موثوقة: أي حقل مجهول أو مكرر أو قيمة خارج الحدود = وصفة معطوبة.

export type Json = null | boolean | number | string | Json[] | { [k: string]: Json };
type Obj = { [k: string]: Json };

export const RECIPE_STATES = ["Proposed", "InLab", "LabPassed", "Approved", "Active", "Suspended", "Rejected", "NeedsRetest"] as const;
export type RecipeState = (typeof RECIPE_STATES)[number];
export const CANARY_PERCENTS: readonly number[] = [5, 25, 100];

/** الوصفات الخمس القديمة (م1): وحدها يجوز لها LabPassed → Active عبر activate-legacy، وبالإصدار 1 فقط. */
export const LEGACY_RECIPE_IDS: ReadonlySet<string> = new Set([
  "recipe.perf.clean_user_temp",
  "recipe.perf.clean_system_temp",
  "recipe.perf.disable_startup_user",
  "recipe.perf.disable_startup_machine",
  "recipe.perf.power_plan_balanced",
]);

export const RECIPE_ID_RE = /^recipe(\.[a-z0-9_]+){2,4}$/;
const SIMPLE_ID_RE = /^[a-z0-9][a-z0-9_.]{0,63}$/;
const FIELD_RE = /^[A-Za-z][A-Za-z0-9_.]{0,40}$/;
const ARG_KEY_RE = /^[A-Za-z][A-Za-z0-9_]{0,40}$/;
const ITEM_TEMPLATE_RE = /^\{\{item\.[A-Za-z][A-Za-z0-9_.]{0,40}\}\}$/;
const EVIDENCE_TEMPLATE_RE = /^\{\{evidence\.[A-Za-z][A-Za-z0-9_.]{0,40}\.[A-Za-z][A-Za-z0-9_.]{0,40}\}\}$/;
const OPS = new Set(["Gt", "Gte", "Lt", "Lte", "Eq", "Exists"]);
const DIRECTIONS = new Set(["LowerIsBetter", "HigherIsBetter"]);
const ROLLBACK = new Set(["auto", "ask", "none"]);
const ARCHES = new Set(["x64", "arm64", "x86"]);
const SOURCE_KINDS = new Set(["internal", "r1", "r2", "r3", "r4", "hypothesis"]);
const MAX_TOTAL_STEPS = 20;

// ───────────── محلّل JSON صارم (يرفض المفاتيح المكررة) ─────────────

class StrictJson {
  private i = 0;
  constructor(private readonly s: string) {}

  parse(): Json {
    const v = this.value(0);
    this.ws();
    if (this.i !== this.s.length) throw new Error("trailing");
    return v;
  }

  private ws(): void {
    while (this.i < this.s.length) {
      const c = this.s.charCodeAt(this.i);
      if (c === 0x20 || c === 0x09 || c === 0x0a || c === 0x0d) this.i++;
      else break;
    }
  }

  private value(depth: number): Json {
    if (depth > 64) throw new Error("depth");
    this.ws();
    const c = this.s[this.i];
    if (c === "{") return this.object(depth);
    if (c === "[") return this.array(depth);
    if (c === '"') return this.string();
    if (this.s.startsWith("true", this.i)) return (this.i += 4), true;
    if (this.s.startsWith("false", this.i)) return (this.i += 5), false;
    if (this.s.startsWith("null", this.i)) return (this.i += 4), null;
    return this.number();
  }

  private object(depth: number): Obj {
    this.i++;
    const out: Obj = {};
    const seen = new Set<string>();
    this.ws();
    if (this.s[this.i] === "}") return this.i++, out;
    for (;;) {
      this.ws();
      if (this.s[this.i] !== '"') throw new Error("key");
      const k = this.string();
      if (seen.has(k)) throw new Error("duplicate_key");
      seen.add(k);
      this.ws();
      if (this.s[this.i++] !== ":") throw new Error("colon");
      // defineProperty: لا يتأثر بمفتاح "__proto__".
      Object.defineProperty(out, k, { value: this.value(depth + 1), enumerable: true, writable: true, configurable: true });
      this.ws();
      const d = this.s[this.i++];
      if (d === "}") return out;
      if (d !== ",") throw new Error("comma");
    }
  }

  private array(depth: number): Json[] {
    this.i++;
    const out: Json[] = [];
    this.ws();
    if (this.s[this.i] === "]") return this.i++, out;
    for (;;) {
      out.push(this.value(depth + 1));
      this.ws();
      const d = this.s[this.i++];
      if (d === "]") return out;
      if (d !== ",") throw new Error("comma");
    }
  }

  private string(): string {
    const start = this.i;
    this.i++;
    for (;;) {
      const c = this.s.charCodeAt(this.i);
      if (Number.isNaN(c)) throw new Error("eof");
      if (c < 0x20) throw new Error("control");
      if (c === 0x22) break;
      if (c === 0x5c) {
        const e = this.s[this.i + 1];
        if (e === "u") {
          if (!/^[0-9a-fA-F]{4}$/.test(this.s.slice(this.i + 2, this.i + 6))) throw new Error("escape");
          this.i += 6;
          continue;
        }
        if (e === undefined || !'"\\/bfnrt'.includes(e)) throw new Error("escape");
        this.i += 2;
        continue;
      }
      this.i++;
    }
    this.i++;
    // الشكل تحقّق منه أعلاه، فـ JSON.parse هنا يفك الهروب فقط.
    return JSON.parse(this.s.slice(start, this.i)) as string;
  }

  private number(): number {
    const m = /^-?(0|[1-9]\d*)(\.\d+)?([eE][+-]?\d+)?/.exec(this.s.slice(this.i, this.i + 64));
    if (!m) throw new Error("token");
    this.i += m[0].length;
    const n = Number(m[0]);
    if (!Number.isFinite(n)) throw new Error("number");
    return n;
  }
}

/** JSON صارم: مفتاح مكرر في أي مستوى أو نص زائد = null. */
export function parseStrictJson(text: string): Json | undefined {
  try {
    return new StrictJson(text).parse();
  } catch {
    return undefined;
  }
}

// ───────────── التحقق من الوصفة ─────────────

const isObj = (v: unknown): v is Obj => v !== null && typeof v === "object" && !Array.isArray(v);
const isInt = (v: unknown, min: number, max: number): v is number => typeof v === "number" && Number.isInteger(v) && v >= min && v <= max;
const isText = (v: unknown, max: number): v is string => typeof v === "string" && v.trim().length > 0 && v.length <= max;

/** المفاتيح بالضبط: كل المطلوب موجود ولا شيء خارج المسموح. */
function keysOk(o: Obj, required: string[], optional: string[] = []): boolean {
  for (const r of required) if (!Object.hasOwn(o, r)) return false;
  for (const k of Object.keys(o)) if (!required.includes(k) && !optional.includes(k)) return false;
  return true;
}

function conditionOk(c: unknown): boolean {
  if (!isObj(c) || !keysOk(c, ["field", "op", "value"])) return false;
  if (typeof c["field"] !== "string" || !FIELD_RE.test(c["field"])) return false;
  if (typeof c["op"] !== "string" || !OPS.has(c["op"])) return false;
  const v = c["value"];
  if (v === null) return c["op"] === "Exists";
  return typeof v === "string" && v.length <= 200;
}

function whereOk(w: unknown): boolean {
  return Array.isArray(w) && w.length <= 10 && w.every(conditionOk);
}

function argValueOk(v: unknown, inForEach: boolean): boolean {
  if (typeof v !== "string" || v.length > 260) return false;
  if (!v.includes("{{")) return true;
  // العنصر النائب يملأ القيمة كاملة أو لا شيء: لا دمج نصوص.
  if (ITEM_TEMPLATE_RE.test(v)) return inForEach;
  return EVIDENCE_TEMPLATE_RE.test(v);
}

function stepOk(s: unknown): { ok: boolean; weight: number } {
  const bad = { ok: false, weight: 0 };
  if (!isObj(s) || !keysOk(s, ["brickId", "args"], ["forEach"])) return bad;
  if (typeof s["brickId"] !== "string" || !SIMPLE_ID_RE.test(s["brickId"])) return bad;
  let weight = 1;
  const fe = s["forEach"];
  const inForEach = fe !== undefined;
  if (inForEach) {
    if (!isObj(fe) || !keysOk(fe, ["evidenceKind", "where", "max"])) return bad;
    if (typeof fe["evidenceKind"] !== "string" || !FIELD_RE.test(fe["evidenceKind"])) return bad;
    if (!whereOk(fe["where"]) || !isInt(fe["max"], 1, MAX_TOTAL_STEPS)) return bad;
    weight = fe["max"];
  }
  const args = s["args"];
  if (!isObj(args) || Object.keys(args).length > 10) return bad;
  for (const [k, v] of Object.entries(args)) {
    if (!ARG_KEY_RE.test(k) || !argValueOk(v, inForEach)) return bad;
  }
  return { ok: true, weight };
}

function provenanceOk(p: unknown): boolean {
  if (!isObj(p) || !keysOk(p, ["sources", "evidenceScore"])) return false;
  const es = p["evidenceScore"];
  if (es !== null && !(typeof es === "number" && es >= 0 && es <= 100)) return false;
  const src = p["sources"];
  if (!Array.isArray(src) || src.length < 1 || src.length > 20) return false;
  return src.every((s) => {
    if (!isObj(s) || !keysOk(s, ["kind", "ref", "url"])) return false;
    if (typeof s["kind"] !== "string" || !SOURCE_KINDS.has(s["kind"])) return false;
    if (!isText(s["ref"], 300)) return false;
    const u = s["url"];
    if (u === null) return true;
    if (typeof u !== "string" || u.length > 500 || !u.startsWith("https://")) return false;
    try {
      return new URL(u).protocol === "https:";
    } catch {
      return false;
    }
  });
}

function applicabilityOk(a: unknown): boolean {
  if (!isObj(a) || !keysOk(a, ["minWindowsBuild", "maxWindowsBuild", "arch", "excludeBuilds"])) return false;
  if (!isInt(a["minWindowsBuild"], 0, 1_000_000)) return false;
  const max = a["maxWindowsBuild"];
  if (max !== null && !(isInt(max, 0, 1_000_000) && max >= a["minWindowsBuild"])) return false;
  const arch = a["arch"];
  if (!Array.isArray(arch) || arch.length < 1 || arch.length > 3 || !arch.every((x) => typeof x === "string" && ARCHES.has(x))) return false;
  const ex = a["excludeBuilds"];
  return Array.isArray(ex) && ex.length <= 50 && ex.every((x) => isInt(x, 0, 1_000_000));
}

export interface RecipeDefinition {
  id: string;
  version: number;
  titleAr: string;
  rollbackPolicy: "auto" | "ask" | "none";
  brickIds: string[];
  status?: "Approved" | "Active";
  canaryPercent?: number;
  raw: Obj;
}

const TOP_REQUIRED = [
  "id", "version", "problemIds", "titleAr", "explanationAr", "risksAr",
  "preconditions", "steps", "verify", "rollbackPolicy", "applicability", "provenance",
];

/**
 * يتحقق من وصفة مفكوكة. inPack=false: ملفات lab/recipes (status وcanaryPercent ممنوعان).
 * inPack=true: داخل pack.json (status ∈ {Approved, Active}؛ canaryPercent إلزامي مع Approved وممنوع مع Active).
 */
export function validateRecipe(v: unknown, inPack: boolean): RecipeDefinition | null {
  if (!isObj(v) || !keysOk(v, inPack ? [...TOP_REQUIRED, "status"] : TOP_REQUIRED, inPack ? ["canaryPercent"] : [])) return null;
  const id = v["id"];
  if (typeof id !== "string" || id.length > 80 || !RECIPE_ID_RE.test(id)) return null;
  if (!isInt(v["version"], 1, 1_000_000)) return null;
  const pids = v["problemIds"];
  if (!Array.isArray(pids) || pids.length < 1 || pids.length > 10 || !pids.every((p) => typeof p === "string" && SIMPLE_ID_RE.test(p))) return null;
  if (!isText(v["titleAr"], 120) || !isText(v["explanationAr"], 2000) || !isText(v["risksAr"], 1000)) return null;

  const pre = v["preconditions"];
  if (!Array.isArray(pre) || pre.length > 10) return null;
  for (const p of pre) {
    if (!isObj(p) || !keysOk(p, ["evidenceKind", "where"])) return null;
    if (typeof p["evidenceKind"] !== "string" || !FIELD_RE.test(p["evidenceKind"]) || !whereOk(p["where"])) return null;
  }

  const steps = v["steps"];
  if (!Array.isArray(steps) || steps.length < 1 || steps.length > MAX_TOTAL_STEPS) return null;
  let total = 0;
  for (const s of steps) {
    const r = stepOk(s);
    if (!r.ok) return null;
    total += r.weight;
  }
  if (total > MAX_TOTAL_STEPS) return null;

  const ver = v["verify"];
  if (!isObj(ver) || !keysOk(ver, ["metric", "direction", "threshold"])) return null;
  if (typeof ver["metric"] !== "string" || !SIMPLE_ID_RE.test(ver["metric"])) return null;
  if (typeof ver["direction"] !== "string" || !DIRECTIONS.has(ver["direction"])) return null;
  const th = ver["threshold"];
  if (typeof th !== "number" || th < 0.05 || th > 0.5) return null;

  const rp = v["rollbackPolicy"];
  if (typeof rp !== "string" || !ROLLBACK.has(rp)) return null;
  if (!applicabilityOk(v["applicability"]) || !provenanceOk(v["provenance"])) return null;

  const def: RecipeDefinition = {
    id,
    version: v["version"],
    titleAr: v["titleAr"],
    rollbackPolicy: rp as RecipeDefinition["rollbackPolicy"],
    brickIds: [...new Set(steps.map((s) => (s as Obj)["brickId"] as string))],
    raw: v,
  };
  if (inPack) {
    const st = v["status"];
    const cp = v["canaryPercent"];
    if (st === "Approved") {
      if (typeof cp !== "number" || !CANARY_PERCENTS.includes(cp)) return null;
      def.canaryPercent = cp;
    } else if (st === "Active") {
      if (cp !== undefined) return null;
    } else {
      return null;
    }
    def.status = st;
  }
  return def;
}

/** يحلّل نص وصفة (JSON صارم) ثم يتحقق منها. */
export function parseRecipeText(text: string, inPack: boolean): RecipeDefinition | null {
  const v = parseStrictJson(text);
  return v === undefined ? null : validateRecipe(v, inPack);
}

export function deepEqualJson(a: Json | undefined, b: Json | undefined): boolean {
  if (a === b) return true;
  if (Array.isArray(a)) return Array.isArray(b) && a.length === b.length && a.every((x, i) => deepEqualJson(x, b[i]));
  if (isObj(a)) {
    if (!isObj(b)) return false;
    const ka = Object.keys(a);
    if (ka.length !== Object.keys(b).length) return false;
    return ka.every((k) => Object.hasOwn(b, k) && deepEqualJson(a[k], b[k]));
  }
  return false;
}

/** «نفس التعريف» = مساواة عميقة لقيم JSON (ترتيب المفاتيح لا يهم) بعد حذف status وcanaryPercent. */
export function sameDefinition(a: Json, b: Json): boolean {
  const strip = (x: Json): Json => {
    if (!isObj(x)) return x;
    const { status: _s, canaryPercent: _c, ...rest } = x;
    return rest;
  };
  return deepEqualJson(strip(a), strip(b));
}
