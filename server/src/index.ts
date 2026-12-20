import { Hono } from "hono";
import { verifyAccessJwt } from "./access";
import { readLimited } from "./bytes";
import { makeInstallToken, verifyInstallToken, verifyPackSignature } from "./crypto";
import type { AppVars, Env } from "./env";
import { applyFlagsUpdate, loadFlags } from "./flags";
import { parseTelemetryBatch } from "./telemetry";
import { installRateLimited } from "./ratelimit";
import { handleLabResults } from "./lab";
import { parseStrictJson } from "./recipe-schema";
import { packRecipeMismatches, registerRecipeRoutes } from "./recipes";
import { manualFlagStatements, registerSuspensionRoutes } from "./suspensions";

const MAX_PACK_BYTES = 1024 * 1024;
const MAX_TELEMETRY_BYTES = 64 * 1024;
const DAILY_LIMIT = 50;
const K = 5;
const dec = new TextDecoder();

const app = new Hono<{ Bindings: Env; Variables: AppVars }>();

app.onError((err, c) => {
  console.error(JSON.stringify({ level: "error", message: String(err).slice(0, 300) }));
  return c.json({ error: "internal" }, 500);
});

const today = () => new Date().toISOString().slice(0, 10);
const k = (n: number): number | "<5" => (n >= K ? n : "<5");

// ───────────── /v1 (التطبيق) ─────────────

app.post("/v1/install", async (c) => {
  // حدّ تسجيل الأجهزة لكل عنوان (بصمة HMAC لا تُعكس؛ لا يُخزَّن العنوان الخام أبداً).
  if (await installRateLimited(c.env, c.req.header("cf-connecting-ip") ?? "")) {
    return c.json({ error: "rate_limited" }, 429);
  }
  const installId = crypto.randomUUID();
  await c.env.DB.prepare("INSERT INTO installs (install_id, created_at) VALUES (?, ?)")
    .bind(installId, new Date().toISOString())
    .run();
  return c.json({ installId, token: await makeInstallToken(c.env.INSTALL_HMAC_KEY, installId) });
});

app.get("/v1/pack/latest", async (c) => {
  const row = await c.env.DB.prepare("SELECT version FROM packs WHERE active = 1").first<{ version: number }>();
  if (!row) return c.json({ error: "no_active_pack" }, 404);
  const origin = new URL(c.req.url).origin;
  return c.json({
    version: row.version,
    packUrl: `${origin}/v1/pack/${row.version}/pack.json`,
    sigUrl: `${origin}/v1/pack/${row.version}/pack.sig`,
  });
});

app.get("/v1/pack/:version/:file", async (c) => {
  const { version, file } = c.req.param();
  if (!/^\d{1,9}$/.test(version) || (file !== "pack.json" && file !== "pack.sig")) return c.json({ error: "not_found" }, 404);
  const obj = await c.env.PACKS.get(`packs/${Number(version)}/${file}`);
  if (!obj) return c.json({ error: "not_found" }, 404);
  return new Response(obj.body, {
    headers: { "content-type": "application/json", "cache-control": "public, max-age=300" },
  });
});

app.get("/v1/flags", async (c) => {
  const f = await loadFlags(c.env.FLAGS);
  return c.json({ suspended: f.suspended, flags: f.flags, minAppVersion: f.minAppVersion, ttlSeconds: 60 });
});

app.post("/v1/telemetry", async (c) => {
  const token = c.req.header("x-install-token");
  if (!token) return c.json({ error: "bad_token" }, 401);
  const bytes = await readLimited(c.req.raw, MAX_TELEMETRY_BYTES);
  if (!bytes) return c.json({ error: "too_large" }, 413);
  let body: unknown;
  try {
    body = JSON.parse(dec.decode(bytes));
  } catch {
    return c.json({ error: "invalid_json" }, 400);
  }
  // الشكل الوحيد: {"events":[...]} (1..50)، ورفض كامل عند أي حدث أو مفتاح غير صالح.
  const batch = parseTelemetryBatch(body);
  if (!batch.ok) return c.json({ error: "invalid_event", detail: batch.error }, 400);
  const events = batch.events;
  const installId = events[0]!.installId;
  if (events.some((e) => e.installId !== installId)) return c.json({ error: "mixed_install_ids" }, 400);
  if (!(await verifyInstallToken(c.env.INSTALL_HMAC_KEY, installId, token))) return c.json({ error: "bad_token" }, 401);

  // حد 50 حدثاً/جهاز/يوم: ترقية ذرّية مشروطة، لا صف عائد = تجاوز.
  const day = today();
  const bumped = await c.env.DB.prepare(
    `INSERT INTO rate_counters (install_id, day, count) VALUES (?1, ?2, ?3)
     ON CONFLICT(install_id, day) DO UPDATE SET count = count + excluded.count
     WHERE count + excluded.count <= ?4
     RETURNING count`,
  )
    .bind(installId, day, events.length, DAILY_LIMIT)
    .first<{ count: number }>();
  if (!bumped) return c.json({ error: "rate_limited" }, 429);

  const stmt = c.env.DB.prepare(
    `INSERT INTO telemetry_events (install_id, app_version, pack_version, windows_build, arch, hardware_class,
       problem_signature, recipe_id, brick_ids, recipe_version, metric_key, before_value, after_value, outcome, at_day)
     VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`,
  );
  await c.env.DB.batch(
    events.map((e) =>
      stmt.bind(
        e.installId, e.appVersion, e.packVersion, e.windowsBuild, e.arch, e.hardwareClass,
        e.problemSignature ?? null, e.recipeId ?? null, JSON.stringify(e.brickIds ?? []),
        e.recipeVersion ?? null, e.metricKey ?? null, e.before ?? null, e.after ?? null, e.outcome, e.at,
      ),
    ),
  );
  return c.body(null, 204);
});

// ───────────── /lab (مختبر GitHub — خارج Access، هوية OIDC فقط) ─────────────

app.post("/lab/results", handleLabResults);

// ───────────── /admin (خلف Cloudflare Access) ─────────────

app.use("/admin/*", async (c, next) => {
  const jwt = c.req.header("cf-access-jwt-assertion");
  const email = jwt ? await verifyAccessJwt(jwt, c.env.ACCESS_TEAM_DOMAIN, c.env.ACCESS_AUD) : null;
  if (!email) return c.json({ error: "unauthorized" }, 401);
  c.set("actorEmail", email);
  await next();
});

/**
 * حماية CSRF لكل كتابة في /admin (الكوكي من Access يُرسل تلقائياً مع أي طلب من المتصفح):
 * - Sec-Fetch-Site إن وُجدت يجب أن تكون same-origin.
 * - Origin إن وُجدت يجب أن تطابق ADMIN_ORIGIN حرفياً (إن لم يُضبط ADMIN_ORIGIN تُرفض كل Origin).
 * - Content-Type يجب أن يكون application/json (لا يمكن لنموذج HTML إرساله بلا preflight).
 *   الاستثناء الوحيد: رفع الحزم multipart، وعندها نشترط دليلاً إيجابياً على المصدر نفسه
 *   (Sec-Fetch-Site: same-origin أو Origin مطابق)، لأن multipart «طلب بسيط» يرسله أي نموذج.
 */
export function adminWriteRejection(headers: Headers, adminOrigin: string | undefined, allowMultipart: boolean): string | null {
  const site = headers.get("sec-fetch-site");
  const origin = headers.get("origin");
  const expected = (adminOrigin ?? "").trim();
  if (site !== null && site !== "same-origin") return "cross_site";
  if (origin !== null && (expected === "" || origin !== expected)) return "bad_origin";
  const ctype = (headers.get("content-type") ?? "").split(";")[0]!.trim().toLowerCase();
  if (ctype === "application/json") return null;
  if (allowMultipart && ctype === "multipart/form-data") {
    const sameOrigin = site === "same-origin" || (origin !== null && expected !== "" && origin === expected);
    return sameOrigin ? null : "origin_required";
  }
  return "unsupported_content_type";
}

app.use("/admin/*", async (c, next) => {
  const m = c.req.method;
  if (m === "GET" || m === "HEAD" || m === "OPTIONS") return next();
  const allowMultipart = m === "POST" && new URL(c.req.url).pathname === "/admin/packs";
  const why = adminWriteRejection(c.req.raw.headers, c.env.ADMIN_ORIGIN, allowMultipart);
  if (why === "unsupported_content_type") return c.json({ error: why }, 415);
  if (why) return c.json({ error: why }, 403);
  await next();
});

async function audit(env: Env, actor: string, action: string, details: unknown): Promise<void> {
  await env.DB.prepare("INSERT INTO audit_log (at, actor_email, action, details_json) VALUES (?, ?, ?, ?)")
    .bind(new Date().toISOString(), actor, action, JSON.stringify(details))
    .run();
}

app.get("/admin/flags", async (c) => c.json(await loadFlags(c.env.FLAGS)));

app.post("/admin/flags", async (c) => {
  const bytes = await readLimited(c.req.raw, MAX_TELEMETRY_BYTES);
  if (!bytes) return c.json({ error: "too_large" }, 413);
  let body: unknown;
  try {
    body = JSON.parse(dec.decode(bytes));
  } catch {
    return c.json({ error: "invalid_json" }, 400);
  }
  const before = await loadFlags(c.env.FLAGS);
  const next = applyFlagsUpdate(before, body);
  if (typeof next === "string") return c.json({ error: "invalid_flags", detail: next }, 400);
  // مصدر الإيقاف: ما يضيفه المطوّر هنا «يدوي» ولا يرفعه «رفع الإيقاف» من صفحة الوصفات أبداً.
  const originStmts = manualFlagStatements(c.env.DB, before.suspended.recipeIds, next.suspended.recipeIds, c.get("actorEmail"), new Date().toISOString());
  if (originStmts.length > 0) await c.env.DB.batch(originStmts);
  await c.env.FLAGS.put("config", JSON.stringify(next));
  await audit(c.env, c.get("actorEmail"), "flags.update", { before, after: next });
  return c.json(next);
});

app.get("/admin/packs", async (c) => {
  const { results } = await c.env.DB.prepare(
    "SELECT version, created_at, key_id, active FROM packs ORDER BY version DESC",
  ).all();
  return c.json({ packs: results });
});

/** الرفع: multipart (pack, sig) أو JSON {pack, sig} نصّان. ?activate=1 يفعّلها فوراً. */
app.post("/admin/packs", async (c) => {
  let packBytes: Uint8Array;
  let sigText: string;
  const ctype = c.req.header("content-type") ?? "";
  const raw = await readLimited(c.req.raw, MAX_PACK_BYTES * 2);
  if (!raw) return c.json({ error: "too_large" }, 413);
  try {
    if (ctype.includes("multipart/form-data")) {
      const form = await new Request("https://x.invalid/", { method: "POST", headers: { "content-type": ctype }, body: raw }).formData();
      const p = form.get("pack");
      const s = form.get("sig");
      if (p === null || s === null) return c.json({ error: "missing_parts" }, 400);
      packBytes = typeof p === "string" ? new TextEncoder().encode(p) : new Uint8Array(await p.arrayBuffer());
      sigText = typeof s === "string" ? s : await s.text();
    } else {
      const j = JSON.parse(dec.decode(raw)) as { pack?: unknown; sig?: unknown };
      if (typeof j.pack !== "string" || typeof j.sig !== "string") return c.json({ error: "missing_parts" }, 400);
      packBytes = new TextEncoder().encode(j.pack);
      sigText = j.sig;
    }
  } catch {
    return c.json({ error: "invalid_body" }, 400);
  }
  if (packBytes.length === 0 || packBytes.length > MAX_PACK_BYTES) return c.json({ error: "invalid_pack_size" }, 400);

  const sig = await verifyPackSignature(packBytes, sigText, c.env.TRUSTED_PUBLIC_KEYS);
  if (!sig.ok) return c.json({ error: "bad_signature", detail: sig.reason }, 400);

  let meta: { format?: unknown; version?: unknown };
  try {
    meta = JSON.parse(dec.decode(packBytes)) as typeof meta;
  } catch {
    return c.json({ error: "invalid_pack_json" }, 400);
  }
  if (meta === null || typeof meta !== "object" || meta.format !== 1 || !Number.isInteger(meta.version) || (meta.version as number) < 1) {
    return c.json({ error: "invalid_pack_format" }, 400);
  }
  const version = meta.version as number;
  // الوصفات في الحزمة يجب أن تطابق حالاتها في D1 (Approved/Active، نفس التعريف والنسبة)، وإلا لا تُحفظ.
  const strict = parseStrictJson(dec.decode(packBytes));
  if (strict === undefined || strict === null || typeof strict !== "object" || Array.isArray(strict)) {
    return c.json({ error: "invalid_pack_json" }, 400);
  }
  const mismatched = await packRecipeMismatches(c.env.DB, strict["recipes"]);
  if (mismatched.length > 0) return c.json({ error: "recipe_state_mismatch", recipeIds: mismatched }, 422);
  const latest = await c.env.DB.prepare("SELECT MAX(version) AS v FROM packs").first<{ v: number | null }>();
  if (latest?.v != null && version <= latest.v) {
    return c.json({ error: "version_not_newer", latest: latest.v }, 409);
  }

  const prefix = `packs/${version}`;
  await c.env.PACKS.put(`${prefix}/pack.json`, packBytes);
  await c.env.PACKS.put(`${prefix}/pack.sig`, sigText);
  const activate = c.req.query("activate") === "1";
  const ins = c.env.DB.prepare("INSERT INTO packs (version, created_at, key_id, r2_key, active) VALUES (?, ?, ?, ?, 0)")
    .bind(version, new Date().toISOString(), sig.keyId, prefix);
  if (activate) {
    await c.env.DB.batch([
      ins,
      c.env.DB.prepare("UPDATE packs SET active = (version = ?)").bind(version),
    ]);
  } else {
    await ins.run();
  }
  await audit(c.env, c.get("actorEmail"), "pack.upload", { version, keyId: sig.keyId, activated: activate });
  return c.json({ version, keyId: sig.keyId, active: activate }, 201);
});

app.post("/admin/packs/:version/activate", async (c) => {
  const v = c.req.param("version");
  if (!/^\d{1,9}$/.test(v)) return c.json({ error: "not_found" }, 404);
  const version = Number(v);
  const row = await c.env.DB.prepare("SELECT version FROM packs WHERE version = ?").bind(version).first();
  if (!row) return c.json({ error: "not_found" }, 404);
  const active = await c.env.DB.prepare("SELECT version FROM packs WHERE active = 1").first<{ version: number }>();
  if (active && version < active.version) {
    // العميل يرفض الأقدم من المثبّتة؛ الإرجاع = رفع إصدار جديد بمحتوى قديم.
    return c.json({ error: "cannot_activate_older", active: active.version }, 409);
  }
  await c.env.DB.prepare("UPDATE packs SET active = (version = ?)").bind(version).run();
  await audit(c.env, c.get("actorEmail"), "pack.activate", { version, previous: active?.version ?? null });
  return c.json({ version, active: true });
});

registerSuspensionRoutes(app);
registerRecipeRoutes(app);

app.get("/admin/audit", async (c) => {
  const { results } = await c.env.DB.prepare(
    "SELECT id, at, actor_email, action, details_json FROM audit_log ORDER BY id DESC LIMIT 200",
  ).all<{ id: number; at: string; actor_email: string; action: string; details_json: string }>();
  return c.json({
    entries: results.map((r) => ({ id: r.id, at: r.at, actor: r.actor_email, action: r.action, details: JSON.parse(r.details_json) as unknown })),
  });
});

/** اسم مجموعة «أخرى»: تُدمج فيها كل مجموعة أجهزتها المميّزة أقل من K، ولا تظهر قيمتها الأصلية أبداً. */
const OTHER = "other" as const;
const GROUP_COLS = new Set(["windows_build", "app_version", "pack_version", "outcome"]);

/**
 * تجميع بحدّ إخفاء الهوية k على **الأجهزة المميّزة** (لا عدد الأحداث):
 * كل مجموعة بأقل من K جهازاً تُدمج في «أخرى»، و«أخرى» نفسها تُحذف إن قلّت أجهزتها عن K.
 */
async function groupK(db: D1Database, col: string): Promise<{ value: string | number; events: number; devices: number }[]> {
  if (!GROUP_COLS.has(col)) throw new Error("bad group column");
  const { results } = await db
    .prepare(
      `WITH g AS (SELECT ${col} AS g, COUNT(DISTINCT install_id) AS d FROM telemetry_events GROUP BY ${col})
       SELECT (g.d >= ?1) AS shown, CASE WHEN g.d >= ?1 THEN t.${col} END AS g,
              COUNT(*) AS n, COUNT(DISTINCT t.install_id) AS d
         FROM telemetry_events t JOIN g ON t.${col} IS g.g
        GROUP BY 1, 2
       HAVING COUNT(DISTINCT t.install_id) >= ?1
        ORDER BY shown DESC, n DESC`,
    )
    .bind(K)
    .all<{ shown: number; g: string | number | null; n: number; d: number }>();
  return results.map((r) => ({ value: r.shown ? (r.g as string | number) : OTHER, events: r.n, devices: r.d }));
}

app.get("/admin/overview", async (c) => {
  const db = c.env.DB;
  const total = await db.prepare("SELECT COUNT(*) AS n, COUNT(DISTINCT install_id) AS d FROM telemetry_events").first<{ n: number; d: number }>();
  const installs = await db.prepare("SELECT COUNT(*) AS n FROM installs").first<{ n: number }>();
  const d = total?.d ?? 0;
  return c.json({
    k: K,
    installs: k(installs?.n ?? 0),
    // عدد الأحداث يُعرض فقط إن جاءت من K أجهزة على الأقل.
    events: d >= K ? (total?.n ?? 0) : "<5",
    reportingDevices: k(d),
    byWindowsBuild: await groupK(db, "windows_build"),
    byAppVersion: await groupK(db, "app_version"),
    byPackVersion: await groupK(db, "pack_version"),
    byOutcome: await groupK(db, "outcome"),
  });
});

/**
 * لكل لبنة/وصفة حسب بناء ويندوز. الحد k على الأجهزة المميّزة لكل صف:
 * الأبنية بأقل من K جهازاً تُدمج في windowsBuild="other" لنفس اللبنة/الوصفة،
 * وأي صف (بما فيه «أخرى») بأقل من K جهازاً لا يُعاد إطلاقاً.
 */
app.get("/admin/telemetry/by-brick", async (c) => {
  const { results } = await c.env.DB.prepare(
    `WITH base AS (
       SELECT 'recipe' AS kind, recipe_id AS id, windows_build, install_id, outcome FROM telemetry_events WHERE recipe_id IS NOT NULL
       UNION ALL
       SELECT 'brick', j.value, t.windows_build, t.install_id, t.outcome
         FROM telemetry_events t, json_each(t.brick_ids) j
     ),
     g AS (SELECT kind, id, windows_build, COUNT(DISTINCT install_id) AS d FROM base GROUP BY kind, id, windows_build)
     SELECT b.kind AS kind, b.id AS id, (g.d >= ?1) AS shown, CASE WHEN g.d >= ?1 THEN b.windows_build END AS wb,
            COUNT(*) AS n, COUNT(DISTINCT b.install_id) AS d,
            SUM(b.outcome = 'improved') AS ok, SUM(b.outcome = 'rolled_back') AS rolled_back
       FROM base b JOIN g ON g.kind = b.kind AND g.id = b.id AND g.windows_build = b.windows_build
      GROUP BY b.kind, b.id, 3, 4
     HAVING COUNT(DISTINCT b.install_id) >= ?1
      ORDER BY b.kind, b.id, shown DESC, wb`,
  )
    .bind(K)
    .all<{ kind: string; id: string; shown: number; wb: number | null; n: number; d: number; ok: number; rolled_back: number }>();
  return c.json({
    k: K,
    rows: results.map((r) => ({
      kind: r.kind,
      id: r.id,
      windowsBuild: r.shown ? (r.wb as number) : OTHER,
      n: r.n,
      devices: r.d,
      success: r.ok,
      rolledBack: r.rolled_back,
    })),
  });
});

export default app;
