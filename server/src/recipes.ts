// آلة حالات الوصفة (العقد 5) وواجهة اللوحة (العقد 4). السيرفر هو المرجع للحالة، ولا يوقّع شيئاً أبداً.
import type { Context, Hono } from "hono";
import { readLimited } from "./bytes";
import type { AppVars, Env } from "./env";
import { loadFlags } from "./flags";
import { loadOrigins, recordRecipeSuspension } from "./suspensions";
import {
  CANARY_PERCENTS, LEGACY_RECIPE_IDS, RECIPE_ID_RE, RECIPE_STATES, parseStrictJson, sameDefinition, validateRecipe,
  type Json, type RecipeState,
} from "./recipe-schema";

export const REQUIRED_IMAGES = ["windows-2022", "windows-2025"] as const;
export type LabImage = (typeof REQUIRED_IMAGES)[number];

export type Actor = "lab" | "admin";
export type TransitionError = "transition_not_allowed" | "lab_not_passed" | "field_stats_required" | "invalid_canary";

export interface TransitionCtx {
  /** آخر نتيجة لكل صورة مطلوبة على نفس البصمة ناجحة. */
  labPassedAllImages?: boolean;
  /** النتيجة الحالية من المختبر فاشلة. */
  labFailed?: boolean;
  /** النسبة المطلوبة (للاعتماد فقط). */
  canaryPercent?: number;
  /** الطلب جاء عبر activate-legacy. */
  viaLegacy?: boolean;
  /** المعرّف من الخمس القديمة والإصدار 1. */
  legacyEligible?: boolean;
}

export type TransitionResult = { ok: true; canaryPercent: number | null } | { ok: false; error: TransitionError };

const fail = (error: TransitionError): TransitionResult => ({ ok: false, error });
const okWith = (canaryPercent: number | null = null): TransitionResult => ({ ok: true, canaryPercent });

/**
 * الدالة الوحيدة التي تقرر الانتقالات — مبنية حرفياً على جدول العقد 5.
 * from = null تعني «وصفة جديدة غير مسجّلة».
 */
export function transition(from: RecipeState | null, to: RecipeState, actor: Actor, ctx: TransitionCtx = {}): TransitionResult {
  if (to === "Active") {
    if (actor === "admin" && ctx.viaLegacy) {
      if (!ctx.legacyEligible) return fail("transition_not_allowed");
      if (from !== "LabPassed" || !ctx.labPassedAllImages) return fail("lab_not_passed");
      return okWith();
    }
    // م3: Approved → Active يحتاج نتائج ميدانية (م6).
    return fail("field_stats_required");
  }
  if (ctx.viaLegacy) return fail("transition_not_allowed");

  switch (to) {
    case "Proposed":
      return actor === "lab" && from === null ? okWith() : fail("transition_not_allowed");
    case "InLab":
      return actor === "lab" && (from === "Proposed" || from === "NeedsRetest") ? okWith() : fail("transition_not_allowed");
    case "LabPassed":
      if (actor !== "lab" || from !== "InLab") return fail("transition_not_allowed");
      return ctx.labPassedAllImages ? okWith() : fail("lab_not_passed");
    case "NeedsRetest":
      if (actor === "lab") {
        return (from === "LabPassed" || from === "Approved" || from === "Active") && ctx.labFailed ? okWith() : fail("transition_not_allowed");
      }
      return from === "Suspended" ? okWith() : fail("transition_not_allowed");
    case "Approved": {
      if (actor !== "admin") return fail("transition_not_allowed");
      const okFrom = (from === "LabPassed" && ctx.labPassedAllImages) || from === "Approved";
      if (!okFrom) return fail("lab_not_passed");
      if (ctx.canaryPercent === undefined || !CANARY_PERCENTS.includes(ctx.canaryPercent)) return fail("invalid_canary");
      return okWith(ctx.canaryPercent);
    }
    case "Suspended":
      return actor === "admin" && (from === "Approved" || from === "Active") ? okWith() : fail("transition_not_allowed");
    case "Rejected":
      return actor === "admin" && (from === "Proposed" || from === "InLab" || from === "LabPassed" || from === "NeedsRetest")
        ? okWith()
        : fail("transition_not_allowed");
  }
}

// ───────────── طبقة D1 ─────────────

export interface RecipeRow {
  recipe_id: string;
  version: number;
  definition_json: string;
  definition_sha256: string;
  state: RecipeState;
  canary_percent: number | null;
  created_at: string;
  updated_at: string;
}

export async function getRecipe(db: D1Database, id: string, version: number): Promise<RecipeRow | null> {
  return db.prepare("SELECT * FROM recipes WHERE recipe_id = ? AND version = ?").bind(id, version).first<RecipeRow>();
}

export interface TransitionWrite {
  recipeId: string;
  version: number;
  from: RecipeState;
  fromCanary: number | null;
  to: RecipeState;
  toCanary: number | null;
  actor: string;
  reason: string | null;
  at: string;
  extra?: Record<string, unknown>;
}

/**
 * عبارات انتقال ذرّي واحد: UPDATE مشروط بالحالة المتوقعة، ثم التاريخ والتدقيق فقط إن تغيّر صف فعلاً
 * (changes() = 1) — داخل DB.batch (معاملة واحدة)، فنقرتان متزامنتان لا تعتمدان مرتين.
 * أول عبارة هي UPDATE: meta.changes = 0 تعني أن الحالة تغيّرت في الأثناء.
 */
export function transitionStatements(db: D1Database, t: TransitionWrite): D1PreparedStatement[] {
  return [
    db.prepare(
      `UPDATE recipes SET state = ?1, canary_percent = ?2, updated_at = ?3
        WHERE recipe_id = ?4 AND version = ?5 AND state = ?6 AND canary_percent IS ?7`,
    ).bind(t.to, t.toCanary, t.at, t.recipeId, t.version, t.from, t.fromCanary),
    ...historyAndAudit(db, t.recipeId, t.version, t.from, t.to, t.toCanary, t.actor, t.reason, t.at, t.extra),
  ];
}

function historyAndAudit(
  db: D1Database, recipeId: string, version: number, from: RecipeState | null, to: RecipeState, canary: number | null,
  actor: string, reason: string | null, at: string, extra?: Record<string, unknown>,
): D1PreparedStatement[] {
  const details = JSON.stringify({ recipeId, version, from, to, canaryPercent: canary, reason, ...extra });
  return [
    db.prepare(
      `INSERT INTO recipe_state_history (recipe_id, version, from_state, to_state, canary_percent, actor, reason, at)
       SELECT ?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8 WHERE changes() = 1`,
    ).bind(recipeId, version, from, to, canary, actor, reason, at),
    db.prepare(
      `INSERT INTO audit_log (at, actor_email, action, details_json) SELECT ?1, ?2, 'recipe.transition', ?3 WHERE changes() = 1`,
    ).bind(at, actor, details),
  ];
}

/** تسجيل وصفة جديدة بحالة Proposed (+ التاريخ والتدقيق) إن لم تكن موجودة. */
export function insertProposedStatements(
  db: D1Database, recipeId: string, version: number, definition: string, sha: string, actor: string, at: string,
): D1PreparedStatement[] {
  return [
    db.prepare(
      `INSERT INTO recipes (recipe_id, version, definition_json, definition_sha256, state, canary_percent, created_at, updated_at)
       VALUES (?1, ?2, ?3, ?4, 'Proposed', NULL, ?5, ?5) ON CONFLICT DO NOTHING`,
    ).bind(recipeId, version, definition, sha, at),
    ...historyAndAudit(db, recipeId, version, null, "Proposed", null, actor, null, at),
  ];
}

export interface LabRunRow {
  image: string;
  passed: number;
  at: string;
}

/**
 * آخر نتيجة لكل صورة مطلوبة على البصمة نفسها (definition_sha256) ناجحة، **ومن الإيداع نفسه** (app_commit):
 * نجاح windows-2022 على إيداع قديم ونجاح windows-2025 على إيداع جديد لا يكفيان معاً.
 * current = نتيجة لم تُكتب بعد، تُحسب الأحدث لصورتها.
 */
export async function labPassedAllImages(
  db: D1Database, id: string, version: number, sha: string, current?: { image: string; passed: boolean; appCommit: string },
): Promise<boolean> {
  const commits = new Set<string>();
  for (const image of REQUIRED_IMAGES) {
    if (current && current.image === image) {
      if (!current.passed) return false;
      commits.add(current.appCommit);
      continue;
    }
    const r = await db.prepare(
      `SELECT passed, app_commit FROM lab_runs WHERE recipe_id = ? AND version = ? AND definition_sha256 = ? AND image = ?
        ORDER BY id DESC LIMIT 1`,
    ).bind(id, version, sha, image).first<{ passed: number; app_commit: string }>();
    if (!r || r.passed !== 1) return false;
    commits.add(r.app_commit);
  }
  return commits.size === 1;
}

// ───────────── فحص الحزمة قبل الحفظ ─────────────

/**
 * كل وصفة في الحزمة: صالحة المخطط، وموجودة في D1 بنفس (id, version) وتعريف مساوٍ،
 * وstatus = حالتها في D1 ∈ {Approved, Active}، وcanaryPercent مطابق. يعيد المعرّفات المخالفة (فارغة = مقبولة).
 */
export async function packRecipeMismatches(db: D1Database, recipes: unknown): Promise<string[]> {
  if (recipes === undefined) return [];
  if (!Array.isArray(recipes)) return ["<recipes>"];
  const bad: string[] = [];
  const seen = new Set<string>();
  for (const [i, entry] of recipes.entries()) {
    const rawId = entry !== null && typeof entry === "object" && typeof (entry as Record<string, unknown>)["id"] === "string"
      ? ((entry as Record<string, unknown>)["id"] as string).slice(0, 80)
      : `#${i}`;
    const def = validateRecipe(entry, true);
    if (!def || seen.has(def.id)) {
      bad.push(rawId);
      continue;
    }
    seen.add(def.id);
    const row = await getRecipe(db, def.id, def.version);
    if (
      !row ||
      (row.state !== "Approved" && row.state !== "Active") ||
      row.state !== def.status ||
      (row.canary_percent ?? undefined) !== def.canaryPercent ||
      !sameDefinition(parseStrictJson(row.definition_json) ?? null, entry as Json)
    ) {
      bad.push(def.id);
    }
  }
  return bad;
}

// ───────────── واجهة اللوحة (العقد 4) ─────────────

type App = Hono<{ Bindings: Env; Variables: AppVars }>;
const VERSION_RE = /^[1-9]\d{0,5}$/;
const dec = new TextDecoder();

function parseParams(id: string, version: string): { id: string; version: number } | null {
  if (id.length > 80 || !RECIPE_ID_RE.test(id) || !VERSION_RE.test(version)) return null;
  return { id, version: Number(version) };
}

async function readJsonBody(req: Request): Promise<Record<string, Json> | null> {
  const bytes = await readLimited(req, 16 * 1024);
  if (!bytes) return null;
  const v = parseStrictJson(dec.decode(bytes));
  return v !== null && typeof v === "object" && !Array.isArray(v) ? v : null;
}

const parseJsonOr = (s: string): unknown => parseStrictJson(s) ?? null;

export function registerRecipeRoutes(app: App): void {
  app.get("/admin/recipes", async (c) => {
    const { results } = await c.env.DB.prepare(
      `SELECT r.recipe_id, r.version, r.state, r.canary_percent, r.definition_json, r.updated_at,
              (SELECT passed FROM lab_runs l WHERE l.recipe_id = r.recipe_id AND l.version = r.version ORDER BY id DESC LIMIT 1) AS lab_passed,
              (SELECT at FROM lab_runs l WHERE l.recipe_id = r.recipe_id AND l.version = r.version ORDER BY id DESC LIMIT 1) AS lab_at
         FROM recipes r ORDER BY r.recipe_id, r.version`,
    ).all<RecipeRow & { lab_passed: number | null; lab_at: string | null }>();
    return c.json(
      results.map((r) => {
        const def = parseStrictJson(r.definition_json) as Record<string, Json> | undefined;
        return {
          recipeId: r.recipe_id,
          version: r.version,
          state: r.state,
          canaryPercent: r.canary_percent,
          titleAr: typeof def?.["titleAr"] === "string" ? def["titleAr"] : "",
          updatedAt: r.updated_at,
          latestLab: r.lab_at === null ? null : { passed: r.lab_passed === 1, at: r.lab_at },
        };
      }),
    );
  });

  app.get("/admin/recipes/export", async (c) => {
    const { results } = await c.env.DB.prepare(
      "SELECT * FROM recipes WHERE state IN ('Approved', 'Active') ORDER BY recipe_id, version",
    ).all<RecipeRow>();
    const suspended = await c.env.DB.prepare("SELECT recipe_id, MAX(version) AS v FROM recipes WHERE state = 'Suspended' GROUP BY recipe_id")
      .all<{ recipe_id: string; v: number }>();
    const flags = await loadFlags(c.env.FLAGS);
    const origins = await loadOrigins(c.env.DB);
    // أعلى إصدار موقوف لكل معرّف (من D1 ومن مصدر الإيقاف 'recipe').
    const suspendedMax = new Map<string, number>();
    for (const r of suspended.results) suspendedMax.set(r.recipe_id, r.v);
    for (const [id, o] of origins) if (o.recipeVersion !== null) suspendedMax.set(id, Math.max(o.recipeVersion, suspendedMax.get(id) ?? 0));
    const exportedMax = new Map<string, number>();
    for (const r of results) exportedMax.set(r.recipe_id, Math.max(r.version, exportedMax.get(r.recipe_id) ?? 0));
    // يبقى المعرّف موقوفاً في الحزمة إلا إذا صدّرنا إصداراً أحدث من كل إصدار موقوف، والإيقاف ليس يدوياً
    // (يدوي = مصدر 'manual'، أو معرّف في KV بلا مصدر معروف). وإلا لأوقفت الحزمةُ الإصدارَ الجديد نفسه.
    const candidates = new Set([...suspendedMax.keys(), ...flags.suspended.recipeIds]);
    const suspendedIds = [...candidates].filter((id) => {
      const o = origins.get(id);
      const manualish = (o?.manual ?? false) || (flags.suspended.recipeIds.includes(id) && o === undefined);
      if (manualish) return true;
      const exported = exportedMax.get(id);
      return exported === undefined || exported <= (suspendedMax.get(id) ?? 0);
    }).sort();
    return c.json({
      recipes: results.map((r) => {
        const def = parseStrictJson(r.definition_json) as Record<string, Json>;
        return r.state === "Approved" ? { ...def, status: r.state, canaryPercent: r.canary_percent } : { ...def, status: r.state };
      }),
      suspendedRecipeIds: suspendedIds,
    });
  });

  app.get("/admin/recipes/:id/:version", async (c) => {
    const p = parseParams(c.req.param("id"), c.req.param("version"));
    if (!p) return c.json({ error: "not_found" }, 404);
    const row = await getRecipe(c.env.DB, p.id, p.version);
    if (!row) return c.json({ error: "not_found" }, 404);
    const history = await c.env.DB.prepare(
      "SELECT from_state, to_state, canary_percent, actor, reason, at FROM recipe_state_history WHERE recipe_id = ? AND version = ? ORDER BY id",
    ).bind(p.id, p.version).all<{ from_state: string | null; to_state: string; canary_percent: number | null; actor: string; reason: string | null; at: string }>();
    const runs = await c.env.DB.prepare(
      `SELECT image, app_commit, run_ref, passed, checks_json, metric_json, computed_json, failure_key, at
         FROM lab_runs WHERE recipe_id = ? AND version = ? ORDER BY id DESC LIMIT 200`,
    ).bind(p.id, p.version).all<{ image: string; app_commit: string; run_ref: string; passed: number; checks_json: string; metric_json: string; computed_json: string; failure_key: string | null; at: string }>();
    return c.json({
      definition: parseJsonOr(row.definition_json),
      definitionSha256: row.definition_sha256,
      state: row.state,
      canaryPercent: row.canary_percent,
      legacyEligible: LEGACY_RECIPE_IDS.has(p.id) && p.version === 1,
      history: history.results.map((h) => ({
        fromState: h.from_state, toState: h.to_state, canaryPercent: h.canary_percent, actor: h.actor, reason: h.reason, at: h.at,
      })),
      labRuns: runs.results.map((r) => ({
        image: r.image, appCommit: r.app_commit, runRef: r.run_ref, passed: r.passed === 1,
        checks: parseJsonOr(r.checks_json), metric: parseJsonOr(r.metric_json), computed: parseJsonOr(r.computed_json),
        failureKey: r.failure_key, at: r.at,
      })),
    });
  });

  const handle = (viaLegacy: boolean) => async (c: Context<{ Bindings: Env; Variables: AppVars }>) => {
    const p = parseParams(c.req.param("id") ?? "", c.req.param("version") ?? "");
    if (!p) return c.json({ error: "not_found" }, 404);
    const body = await readJsonBody(c.req.raw);
    if (!body) return c.json({ error: "invalid_body" }, 400);
    const allowed = viaLegacy ? ["reason", "confirmId"] : ["to", "canaryPercent", "reason", "confirmId"];
    if (Object.keys(body).some((k) => !allowed.includes(k))) return c.json({ error: "invalid_body" }, 400);
    const reason = body["reason"];
    if (typeof reason !== "string" || reason.trim().length === 0 || reason.length > 500) return c.json({ error: "invalid_reason" }, 400);
    // تأكيد مكتوب: يجب كتابة معرّف الوصفة حرفياً.
    if (body["confirmId"] !== p.id) return c.json({ error: "confirm_mismatch" }, 400);
    let to: RecipeState;
    if (viaLegacy) {
      to = "Active";
    } else {
      const t = body["to"];
      if (typeof t !== "string" || !(RECIPE_STATES as readonly string[]).includes(t)) return c.json({ error: "invalid_to" }, 400);
      to = t as RecipeState;
    }
    const cp = body["canaryPercent"];
    if (cp !== undefined && to !== "Approved") return c.json({ error: "invalid_canary" }, 400);
    if (to === "Approved" && (typeof cp !== "number" || !CANARY_PERCENTS.includes(cp))) return c.json({ error: "invalid_canary" }, 400);

    const row = await getRecipe(c.env.DB, p.id, p.version);
    if (!row) return c.json({ error: "not_found" }, 404);
    // نقرة ثانية على «اعتماد» بنفس النسبة بعد نجاح الأولى: لا انتقال مكرر.
    if (row.state === "Approved" && to === "Approved" && row.canary_percent === cp) return c.json({ error: "state_changed" }, 409);
    const passedAll = await labPassedAllImages(c.env.DB, p.id, p.version, row.definition_sha256);
    const r = transition(row.state, to, "admin", {
      labPassedAllImages: passedAll,
      canaryPercent: typeof cp === "number" ? cp : undefined,
      viaLegacy,
      legacyEligible: LEGACY_RECIPE_IDS.has(p.id) && p.version === 1,
    });
    if (!r.ok) return c.json({ error: r.error }, r.error === "invalid_canary" ? 400 : 409);

    // إيقاف KV: يُضاف عند Suspended فقط. لا يُرفع تلقائياً أبداً (لا عند إعادة الاعتماد ولا التفعيل):
    // الرفع إجراء مستقل صريح (POST /admin/recipes/:id/lift-suspension، انظر suspensions.ts).
    const kvAdd = to === "Suspended";
    const at = new Date().toISOString();
    const actor = c.get("actorEmail");
    const stmts = transitionStatements(c.env.DB, {
      recipeId: p.id, version: p.version, from: row.state, fromCanary: row.canary_percent, to, toCanary: r.canaryPercent,
      actor, reason: reason.trim(), at,
      extra: { legacy: viaLegacy || undefined, kvSuspension: kvAdd ? "add" : undefined },
    });
    if (kvAdd) stmts.push(recordRecipeSuspension(c.env.DB, p.id, p.version, actor, at));
    const res = await c.env.DB.batch(stmts);
    if ((res[0]?.meta.changes ?? 0) !== 1) return c.json({ error: "state_changed" }, 409);

    if (kvAdd) {
      const flags = await loadFlags(c.env.FLAGS);
      flags.suspended.recipeIds = [...new Set([...flags.suspended.recipeIds, p.id])];
      await c.env.FLAGS.put("config", JSON.stringify(flags));
    }
    return c.json({ state: to, canaryPercent: r.canaryPercent });
  };

  app.post("/admin/recipes/:id/:version/transition", handle(false));
  app.post("/admin/recipes/:id/:version/activate-legacy", handle(true));
}
