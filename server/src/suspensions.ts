// إيقاف الوصفات في KV (مفتاح الإيقاف الفوري) ومصدر كل إيقاف، ورفعه الصريح من اللوحة.
//
// القاعدة: الإيقاف لا يُرفع تلقائياً أبداً (لا عند إعادة الاعتماد ولا عند التفعيل). الرفع إجراء مستقل
// بتأكيد مكتوب وسبب وسجل تدقيق، ولا يُسمح به إلا إذا:
//   1. كان الإيقاف من انتقال الوصفة إلى Suspended (مصدر 'recipe')، لا يدوياً من صفحة الأعلام؛ و
//   2. وُجدت حزمة موقّعة نشطة؛ و
//   3. لم تعد الحزمة النشطة تحوي الإصدار الموقوف: إما لا تحوي الوصفة أصلاً، أو تحوي إصداراً
//      أحدث من أعلى إصدار أُوقف.
// السبب: الأجهزة التي ما زالت تحمل حزمة فيها الإصدار الموقوف ستعود لتنفيذه فوراً (وربما بنسبة 100%)
// لحظة رفع الإيقاف، مهما كانت نسبة Canary للإصدار الجديد.
import type { Context, Hono } from "hono";
import { readLimited } from "./bytes";
import type { AppVars, Env } from "./env";
import { loadFlags } from "./flags";
import { RECIPE_ID_RE, parseStrictJson, type Json } from "./recipe-schema";

export type LiftBlock =
  | "not_suspended"
  | "manual_suspension"
  | "not_recipe_suspension"
  | "no_active_pack"
  | "pack_contains_suspended_version";

export interface OriginRows {
  /** أعلى إصدار أوقفه انتقال Suspended (null = لا إيقاف من الوصفة). */
  recipeVersion: number | null;
  /** أُضيف يدوياً من /admin/flags. */
  manual: boolean;
}

export interface ActivePack {
  version: number;
  /** إصدار كل وصفة داخل الحزمة النشطة. */
  recipeVersions: Map<string, number>;
}

/** قرار رفع الإيقاف — دالة نقية (القاعدة أعلاه). null = مسموح. */
export function liftBlock(inKv: boolean, origin: OriginRows, pack: ActivePack | null, recipeId: string): LiftBlock | null {
  if (!inKv) return "not_suspended";
  if (origin.manual) return "manual_suspension";
  if (origin.recipeVersion === null) return "not_recipe_suspension";
  if (!pack) return "no_active_pack";
  const inPack = pack.recipeVersions.get(recipeId);
  if (inPack !== undefined && inPack <= origin.recipeVersion) return "pack_contains_suspended_version";
  return null;
}

export async function loadOrigins(db: D1Database): Promise<Map<string, OriginRows>> {
  const { results } = await db.prepare("SELECT recipe_id, origin, version FROM recipe_suspension_origins")
    .all<{ recipe_id: string; origin: "recipe" | "manual"; version: number | null }>();
  const out = new Map<string, OriginRows>();
  for (const r of results) {
    const o = out.get(r.recipe_id) ?? { recipeVersion: null, manual: false };
    if (r.origin === "manual") o.manual = true;
    else o.recipeVersion = r.version;
    out.set(r.recipe_id, o);
  }
  return out;
}

/** الحزمة النشطة من R2 (موقّعة ومفحوصة عند الرفع). */
export async function loadActivePack(env: Env): Promise<ActivePack | null> {
  const row = await env.DB.prepare("SELECT version, r2_key FROM packs WHERE active = 1").first<{ version: number; r2_key: string }>();
  if (!row) return null;
  const obj = await env.PACKS.get(`${row.r2_key}/pack.json`);
  if (!obj) return null;
  const pack = parseStrictJson(await obj.text());
  const recipeVersions = new Map<string, number>();
  if (pack !== null && typeof pack === "object" && !Array.isArray(pack)) {
    const recipes = (pack as Record<string, Json>)["recipes"];
    if (Array.isArray(recipes)) {
      for (const r of recipes) {
        if (r === null || typeof r !== "object" || Array.isArray(r)) continue;
        const id = (r as Record<string, Json>)["id"];
        const v = (r as Record<string, Json>)["version"];
        if (typeof id === "string" && typeof v === "number") recipeVersions.set(id, Math.max(v, recipeVersions.get(id) ?? 0));
      }
    }
  }
  return { version: row.version, recipeVersions };
}

/** عبارة تُلحق بدفعة انتقال Suspended: تسجّل المصدر 'recipe' بأعلى إصدار أُوقف (فقط إن تم الانتقال). */
export function recordRecipeSuspension(db: D1Database, recipeId: string, version: number, actor: string, at: string): D1PreparedStatement {
  return db.prepare(
    `INSERT INTO recipe_suspension_origins (recipe_id, origin, version, actor, at)
     SELECT ?1, 'recipe', ?2, ?3, ?4 WHERE changes() = 1
     ON CONFLICT (recipe_id, origin) DO UPDATE SET version = max(version, excluded.version), actor = excluded.actor, at = excluded.at`,
  ).bind(recipeId, version, actor, at);
}

/**
 * تعديل يدوي لقائمة الإيقاف من /admin/flags: المعرّفات المضافة تُعلَّم 'manual'، والمحذوفة يدوياً
 * تُنسى مصادرها كلها (المطوّر رفعها صراحة، والتعديل مسجّل في التدقيق).
 */
export function manualFlagStatements(db: D1Database, before: string[], after: string[], actor: string, at: string): D1PreparedStatement[] {
  const b = new Set(before);
  const a = new Set(after);
  const out: D1PreparedStatement[] = [];
  for (const id of a) {
    if (!b.has(id)) {
      out.push(db.prepare(
        `INSERT INTO recipe_suspension_origins (recipe_id, origin, version, actor, at) VALUES (?1, 'manual', NULL, ?2, ?3)
         ON CONFLICT (recipe_id, origin) DO NOTHING`,
      ).bind(id, actor, at));
    }
  }
  for (const id of b) {
    if (!a.has(id)) out.push(db.prepare("DELETE FROM recipe_suspension_origins WHERE recipe_id = ?").bind(id));
  }
  return out;
}

type App = Hono<{ Bindings: Env; Variables: AppVars }>;
const dec = new TextDecoder();

export interface SuspensionItem {
  recipeId: string;
  /** أعلى إصدار أوقفه انتقال Suspended، أو null. */
  suspendedVersion: number | null;
  manual: boolean;
  /** إصدار الوصفة في الحزمة النشطة، أو null إن لم تكن فيها. */
  packRecipeVersion: number | null;
  liftable: boolean;
  blockedBy: LiftBlock | null;
}

export function registerSuspensionRoutes(app: App): void {
  app.get("/admin/recipes/suspensions", async (c) => {
    const flags = await loadFlags(c.env.FLAGS);
    const origins = await loadOrigins(c.env.DB);
    const pack = await loadActivePack(c.env);
    const items: SuspensionItem[] = [...new Set(flags.suspended.recipeIds)].sort().map((id) => {
      const o = origins.get(id) ?? { recipeVersion: null, manual: false };
      const blockedBy = liftBlock(true, o, pack, id);
      return {
        recipeId: id,
        suspendedVersion: o.recipeVersion,
        manual: o.manual,
        packRecipeVersion: pack?.recipeVersions.get(id) ?? null,
        liftable: blockedBy === null,
        blockedBy,
      };
    });
    return c.json({ activePackVersion: pack?.version ?? null, items });
  });

  app.post("/admin/recipes/:id/lift-suspension", async (c: Context<{ Bindings: Env; Variables: AppVars }>) => {
    const id = c.req.param("id") ?? "";
    if (id.length > 80 || !RECIPE_ID_RE.test(id)) return c.json({ error: "not_found" }, 404);
    const bytes = await readLimited(c.req.raw, 16 * 1024);
    const body = bytes ? parseStrictJson(dec.decode(bytes)) : undefined;
    if (body === undefined || body === null || typeof body !== "object" || Array.isArray(body)) return c.json({ error: "invalid_body" }, 400);
    if (Object.keys(body).some((k) => k !== "reason" && k !== "confirmId")) return c.json({ error: "invalid_body" }, 400);
    const reason = body["reason"];
    if (typeof reason !== "string" || reason.trim().length === 0 || reason.length > 500) return c.json({ error: "invalid_reason" }, 400);
    if (body["confirmId"] !== id) return c.json({ error: "confirm_mismatch" }, 400);

    const flags = await loadFlags(c.env.FLAGS);
    const origin = (await loadOrigins(c.env.DB)).get(id) ?? { recipeVersion: null, manual: false };
    const pack = await loadActivePack(c.env);
    const blocked = liftBlock(flags.suspended.recipeIds.includes(id), origin, pack, id);
    if (blocked) return c.json({ error: blocked }, 409);

    const at = new Date().toISOString();
    const actor = c.get("actorEmail");
    const details = JSON.stringify({
      recipeId: id, suspendedVersion: origin.recipeVersion, packVersion: pack!.version,
      packRecipeVersion: pack!.recipeVersions.get(id) ?? null, reason: reason.trim(),
    });
    // ذرّي: يُحذف المصدر فقط إن لم يتغيّر منذ القرار (نفس الإصدار ولا إيقاف يدوي)، والتدقيق فقط إن حُذف.
    const res = await c.env.DB.batch([
      c.env.DB.prepare(
        `DELETE FROM recipe_suspension_origins WHERE recipe_id = ?1 AND origin = 'recipe' AND version = ?2
           AND NOT EXISTS (SELECT 1 FROM recipe_suspension_origins WHERE recipe_id = ?1 AND origin = 'manual')`,
      ).bind(id, origin.recipeVersion),
      c.env.DB.prepare(
        "INSERT INTO audit_log (at, actor_email, action, details_json) SELECT ?1, ?2, 'recipe.lift_suspension', ?3 WHERE changes() = 1",
      ).bind(at, actor, details),
    ]);
    if ((res[0]?.meta.changes ?? 0) !== 1) return c.json({ error: "state_changed" }, 409);

    const now = await loadFlags(c.env.FLAGS);
    now.suspended.recipeIds = now.suspended.recipeIds.filter((x) => x !== id);
    await c.env.FLAGS.put("config", JSON.stringify(now));
    return c.json({ recipeId: id, lifted: true, packVersion: pack!.version });
  });
}
