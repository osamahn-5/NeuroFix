// استقبال نتائج المختبر (العقد 3): POST /lab/results بهوية GitHub OIDC فقط (خارج Access، بلا أسرار).
import type { Context } from "hono";
import { readLimited, toHex } from "./bytes";
import type { AppVars, Env } from "./env";
import { verifyLabOidc } from "./oidc";
import { parseRecipeText, parseStrictJson, type Json, type RecipeDefinition, type RecipeState } from "./recipe-schema";
import {
  getRecipe, insertProposedStatements, labPassedAllImages, transition, transitionStatements, type RecipeRow,
} from "./recipes";

export const MAX_LAB_BODY_BYTES = 256 * 1024;
const MAX_DEFINITION_BYTES = 32 * 1024;
const enc = new TextEncoder();

type Obj = { [k: string]: Json };
const isObj = (v: unknown): v is Obj => v !== null && typeof v === "object" && !Array.isArray(v);
const exactKeys = (o: Obj, keys: string[]): boolean =>
  Object.keys(o).length === keys.length && keys.every((k) => Object.hasOwn(o, k));
const PF = new Set(["pass", "fail"]);
const LEVELS = new Set(["Safe", "Medium", "Sensitive"]);
const VERDICTS = new Set(["Improved", "NoChange", "Worse", "Inconclusive"]);
const BRICK_RE = /^[a-z0-9][a-z0-9_.]{0,63}$/;
const METRIC_RE = /^[a-z][a-z0-9_.]{0,63}$/;

export interface LabResult {
  recipeId: string;
  version: number;
  definition: string;
  definitionSha256: string;
  def: RecipeDefinition;
  computed: Obj;
  checks: Record<"detect" | "apply" | "verify" | "rollback" | "sideEffects", string>;
  metric: Obj;
  durationMs: number;
  failureKey: string | null;
  passed: boolean;
}

export interface LabUpload {
  image: "windows-2022" | "windows-2025";
  appCommit: string;
  results: LabResult[];
}

async function sha256Hex(text: string): Promise<string> {
  return toHex(new Uint8Array(await crypto.subtle.digest("SHA-256", enc.encode(text))));
}

/** ناجح = كل الفحوص pass (rollback = not_reversible مقبول فقط مع rollbackPolicy = none) والحكم Improved. */
export function isPassed(checks: LabResult["checks"], verdict: string, rollbackPolicy: string): boolean {
  const rollbackOk = checks.rollback === "pass" || (checks.rollback === "not_reversible" && rollbackPolicy === "none");
  return (
    checks.detect === "pass" && checks.apply === "pass" && checks.verify === "pass" && checks.sideEffects === "pass" &&
    rollbackOk && verdict === "Improved"
  );
}

/** تحقق صارم من جسم الرفع. أي مفتاح مجهول أو قيمة خارج العقد = سبب الرفض (400). */
export async function parseLabUpload(v: Json | undefined): Promise<LabUpload | string> {
  if (!isObj(v) || !exactKeys(v, ["format", "image", "appCommit", "results"])) return "invalid_body";
  if (v["format"] !== 1) return "invalid_format";
  const image = v["image"];
  if (typeof image !== "string" || !/^windows-20(22|25)$/.test(image)) return "invalid_image";
  const appCommit = v["appCommit"];
  if (typeof appCommit !== "string" || !/^[0-9a-f]{40}$/.test(appCommit)) return "invalid_commit";
  const list = v["results"];
  if (!Array.isArray(list) || list.length < 1 || list.length > 50) return "invalid_results";

  const results: LabResult[] = [];
  const seen = new Set<string>();
  for (const r of list) {
    if (!isObj(r) || !exactKeys(r, ["recipeId", "version", "definition", "definitionSha256", "computed", "checks", "metric", "durationMs", "failureKey"])) {
      return "invalid_result";
    }
    const { recipeId, version, definition, definitionSha256, computed, checks, metric, durationMs, failureKey } = r;
    if (typeof recipeId !== "string" || typeof version !== "number" || !Number.isInteger(version)) return "invalid_result";
    if (typeof definition !== "string" || enc.encode(definition).length > MAX_DEFINITION_BYTES) return "invalid_definition";
    if (typeof definitionSha256 !== "string" || !/^[0-9a-f]{64}$/.test(definitionSha256)) return "invalid_sha";
    // السيرفر يعيد حساب البصمة على بايتات UTF-8 للنص كما وصل.
    if ((await sha256Hex(definition)) !== definitionSha256) return "definition_sha_mismatch";
    const def = parseRecipeText(definition, false);
    if (!def || def.id !== recipeId || def.version !== version) return "invalid_definition";
    const key = `${recipeId}@${version}`;
    if (seen.has(key)) return "duplicate_result";
    seen.add(key);

    if (!isObj(computed) || !exactKeys(computed, ["level", "requiresAdmin", "brickIds"])) return "invalid_computed";
    if (typeof computed["level"] !== "string" || !LEVELS.has(computed["level"])) return "invalid_computed";
    if (typeof computed["requiresAdmin"] !== "boolean") return "invalid_computed";
    const bricks = computed["brickIds"];
    if (!Array.isArray(bricks) || bricks.length < 1 || bricks.length > 20 || !bricks.every((b) => typeof b === "string" && BRICK_RE.test(b))) {
      return "invalid_computed";
    }
    // اللبنات المحسوبة يجب أن تكون لبنات التعريف نفسه (كمجموعة).
    const bset = new Set(bricks as string[]);
    if (bset.size !== def.brickIds.length || !def.brickIds.every((b) => bset.has(b))) return "computed_mismatch";

    if (!isObj(checks) || !exactKeys(checks, ["detect", "apply", "verify", "rollback", "sideEffects"])) return "invalid_checks";
    for (const k of ["detect", "apply", "verify", "sideEffects"]) {
      if (typeof checks[k] !== "string" || !PF.has(checks[k] as string)) return "invalid_checks";
    }
    const rb = checks["rollback"];
    if (rb !== "pass" && rb !== "fail" && rb !== "not_reversible") return "invalid_checks";

    if (!isObj(metric) || !exactKeys(metric, ["key", "before", "after", "verdict"])) return "invalid_metric";
    if (typeof metric["key"] !== "string" || !METRIC_RE.test(metric["key"])) return "invalid_metric";
    for (const k of ["before", "after"]) {
      const n = metric[k];
      if (typeof n !== "number" || !Number.isFinite(n)) return "invalid_metric";
    }
    if (typeof metric["verdict"] !== "string" || !VERDICTS.has(metric["verdict"])) return "invalid_metric";

    if (typeof durationMs !== "number" || !Number.isInteger(durationMs) || durationMs < 0 || durationMs > 86_400_000) return "invalid_duration";
    if (failureKey !== null && (typeof failureKey !== "string" || !/^lab\.[a-z_]{1,60}$/.test(failureKey))) return "invalid_failure_key";

    const c = checks as LabResult["checks"];
    results.push({
      recipeId, version, definition, definitionSha256, def, computed, checks: c, metric, durationMs, failureKey,
      passed: isPassed(c, metric["verdict"], def.rollbackPolicy),
    });
  }
  return { image: image as LabUpload["image"], appCommit, results };
}

type Ctx = Context<{ Bindings: Env; Variables: AppVars }>;

export async function handleLabResults(c: Ctx): Promise<Response> {
  const auth = c.req.header("authorization") ?? "";
  const m = /^Bearer ([A-Za-z0-9_.-]{1,8192})$/.exec(auth);
  const id = m ? await verifyLabOidc(m[1]!, c.env) : null;
  if (!id) return c.json({ error: "unauthorized" }, 401);
  const db = c.env.DB;

  // الرمز لمرة واحدة: يُستهلك فور التحقق منه، قبل أي قراءة أو كتابة أخرى.
  const used = await db.prepare("INSERT INTO lab_token_uses (jti, at) VALUES (?, ?) ON CONFLICT DO NOTHING")
    .bind(id.jti, new Date().toISOString()).run();
  if (used.meta.changes !== 1) return c.json({ error: "unauthorized" }, 401);

  const bytes = await readLimited(c.req.raw, MAX_LAB_BODY_BYTES);
  if (!bytes) return c.json({ error: "too_large" }, 413);
  let text: string;
  try {
    text = new TextDecoder("utf-8", { fatal: true, ignoreBOM: false }).decode(bytes);
  } catch {
    return c.json({ error: "invalid_json" }, 400);
  }
  const parsed = await parseLabUpload(parseStrictJson(text));
  if (typeof parsed === "string") return c.json({ error: parsed }, 400);
  if (parsed.appCommit !== id.sha) return c.json({ error: "commit_mismatch" }, 400);

  // نفس (id, version) ببصمة مختلفة = تعريف تغيّر دون رفع الإصدار: يُرفض الرفع كله ولا يُكتب شيء.
  const rows = new Map<string, RecipeRow | null>();
  const changed: string[] = [];
  for (const r of parsed.results) {
    const row = await getRecipe(db, r.recipeId, r.version);
    rows.set(`${r.recipeId}@${r.version}`, row);
    if (row && row.definition_sha256 !== r.definitionSha256) changed.push(r.recipeId);
  }
  if (changed.length > 0) return c.json({ error: "definition_changed", recipeIds: changed }, 409);

  const out: { recipeId: string; version: number; passed: boolean; state: RecipeState }[] = [];
  for (const r of parsed.results) {
    const at = new Date().toISOString();
    const row = rows.get(`${r.recipeId}@${r.version}`) ?? null;
    const stmts: D1PreparedStatement[] = [];
    let state: RecipeState;
    let canary: number | null = null;
    if (row) {
      state = row.state;
      canary = row.canary_percent;
    } else {
      stmts.push(...insertProposedStatements(db, r.recipeId, r.version, r.definition, r.definitionSha256, id.actor, at));
      state = "Proposed";
    }
    stmts.push(
      db.prepare(
        `INSERT INTO lab_runs (recipe_id, version, definition_sha256, image, app_commit, run_ref, passed,
           checks_json, metric_json, computed_json, failure_key, at) VALUES (?,?,?,?,?,?,?,?,?,?,?,?)`,
      ).bind(
        r.recipeId, r.version, r.definitionSha256, parsed.image, parsed.appCommit, id.runRef, r.passed ? 1 : 0,
        JSON.stringify(r.checks), JSON.stringify(r.metric), JSON.stringify(r.computed), r.failureKey, at,
      ),
    );
    const step = (to: RecipeState, ctx: Parameters<typeof transition>[3]) => {
      if (!transition(state, to, "lab", ctx).ok) return false;
      stmts.push(...transitionStatements(db, {
        recipeId: r.recipeId, version: r.version, from: state, fromCanary: canary, to, toCanary: null,
        actor: id.actor, reason: null, at, extra: { image: parsed.image, appCommit: parsed.appCommit, passed: r.passed },
      }));
      state = to;
      canary = null;
      return true;
    };
    if (state === "Proposed" || state === "NeedsRetest") step("InLab", {});
    if (state === "InLab") {
      const all = await labPassedAllImages(db, r.recipeId, r.version, r.definitionSha256, { image: parsed.image, passed: r.passed, appCommit: parsed.appCommit });
      step("LabPassed", { labPassedAllImages: all });
    } else if (!r.passed) {
      // LabPassed/Approved/Active ← NeedsRetest (لا إيقاف تلقائي؛ تنبيه في اللوحة).
      step("NeedsRetest", { labFailed: true });
    }
    await db.batch(stmts);
    const now = await getRecipe(db, r.recipeId, r.version);
    out.push({ recipeId: r.recipeId, version: r.version, passed: r.passed, state: now?.state ?? state });
  }
  return c.json({ results: out });
}
