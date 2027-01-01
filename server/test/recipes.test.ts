// م3 Task C: آلة حالات الوصفة (العقد 5)، واجهة اللوحة (العقد 4)، محفّزات D1، فحص الحزمة، ومطابقة المخطط مع محلّل C#.
import { env } from "cloudflare:workers";
import { beforeAll, describe, expect, it } from "vitest";
import { resetLabKeyCacheForTests } from "../src/oidc";
import { parseRecipeText, RECIPE_STATES, type RecipeState } from "../src/recipe-schema";
import { transition, transitionStatements } from "../src/recipes";
import { admin, call, JSON_WRITE, makeSigner, mockAccessCerts, packText, uploadPack } from "./helpers";
import {
  defText, INVALID_FIXTURES, LAB_FILES, labFile, labResult, mockGithubJwks, passBoth, sha256Hex, uniqueId, uploadResults, VALID_FIXTURES,
} from "./lab-helpers";

beforeAll(async () => {
  resetLabKeyCacheForTests();
  await mockAccessCerts();
  await mockGithubJwks();
});

const stateOf = async (id: string, version = 1) =>
  (await env.DB.prepare("SELECT state, canary_percent FROM recipes WHERE recipe_id = ? AND version = ?").bind(id, version)
    .first<{ state: string; canary_percent: number | null }>()) ?? null;

function post(path: string, body: unknown): Promise<Response> {
  return admin(path, { method: "POST", headers: JSON_WRITE, body: JSON.stringify(body) });
}
const tr = (id: string, body: Record<string, unknown>, version = 1) =>
  post(`/admin/recipes/${id}/${version}/transition`, { reason: "سبب الاختبار", confirmId: id, ...body });
const legacy = (id: string, version = 1, confirmId = id) =>
  post(`/admin/recipes/${id}/${version}/activate-legacy`, { reason: "وصفة م1", confirmId });
const errorOf = async (r: Response) => ((await r.json()) as { error: string }).error;

/** يزرع وصفة في D1 مباشرة بحالة معيّنة عبر مسار تسمح به المحفّزات (للاختبار فقط). */
async function seed(state: RecipeState, canary: number | null = state === "Approved" ? 5 : null): Promise<{ id: string; def: string }> {
  const id = uniqueId();
  const def = defText(id);
  const at = new Date().toISOString();
  await env.DB.prepare(
    "INSERT INTO recipes (recipe_id, version, definition_json, definition_sha256, state, canary_percent, created_at, updated_at) VALUES (?, 1, ?, ?, 'Proposed', NULL, ?, ?)",
  ).bind(id, def, await sha256Hex(def), at, at).run();
  const set = (s: string, c: number | null = null) =>
    env.DB.prepare("UPDATE recipes SET state = ?, canary_percent = ? WHERE recipe_id = ?").bind(s, c, id).run();
  if (state === "Proposed") return { id, def };
  if (["Approved", "Active", "Suspended"].includes(state)) {
    await set("LabPassed");
    if (state === "Approved" || state === "Suspended") await set("Approved", 5);
    if (state === "Suspended") await set("Suspended");
    if (state === "Approved" && canary !== 5) await set("Approved", canary);
    // Active لوصفة غير قديمة: عبر Approved فقط (محفّز 0003).
    if (state === "Active") {
      await set("Approved", 5);
      await set("Active");
    }
    return { id, def };
  }
  await set(state);
  return { id, def };
}

describe("state machine (contract 5)", () => {
  it("state_machine_table_matches_contract_5", () => {
    const all: (RecipeState | null)[] = [null, ...RECIPE_STATES];
    const allowed = new Set<string>();
    for (const from of all) {
      for (const to of RECIPE_STATES) {
        for (const actor of ["lab", "admin"] as const) {
          const r = transition(from, to, actor, { labPassedAllImages: true, labFailed: true, canaryPercent: 5 });
          if (r.ok) allowed.add(`${from}>${to}:${actor}`);
        }
      }
    }
    expect([...allowed].sort()).toEqual(
      [
        "null>Proposed:lab",
        "Proposed>InLab:lab", "NeedsRetest>InLab:lab",
        "InLab>LabPassed:lab",
        "LabPassed>NeedsRetest:lab", "Approved>NeedsRetest:lab", "Active>NeedsRetest:lab",
        "LabPassed>Approved:admin", "Approved>Approved:admin",
        "Approved>Suspended:admin", "Active>Suspended:admin",
        "Suspended>NeedsRetest:admin",
        "Proposed>Rejected:admin", "InLab>Rejected:admin", "LabPassed>Rejected:admin", "NeedsRetest>Rejected:admin",
      ].sort(),
    );
    // Active عبر المسار العادي دائماً field_stats_required في م3.
    expect(transition("Approved", "Active", "admin", { labPassedAllImages: true })).toEqual({ ok: false, error: "field_stats_required" });
    expect(transition("LabPassed", "Active", "admin", { viaLegacy: true, legacyEligible: true, labPassedAllImages: true }).ok).toBe(true);
    expect(transition("LabPassed", "Active", "admin", { viaLegacy: true, legacyEligible: false, labPassedAllImages: true }).ok).toBe(false);
    expect(transition("InLab", "LabPassed", "lab", { labPassedAllImages: false }).ok).toBe(false);
  });

  it("approve_requires_lab_passed", async () => {
    for (const s of ["Proposed", "InLab", "NeedsRetest", "Suspended", "Rejected", "Active"] as const) {
      const { id } = await seed(s);
      const r = await tr(id, { to: "Approved", canaryPercent: 5 });
      expect(r.status, s).toBe(409);
      expect(await errorOf(r), s).toBe("lab_not_passed");
      expect((await stateOf(id))?.state).toBe(s);
    }
    // LabPassed في D1 لكن بلا نتائج ناجحة على الصورتين ← مرفوض أيضاً.
    const { id } = await seed("LabPassed");
    expect(await errorOf(await tr(id, { to: "Approved", canaryPercent: 5 }))).toBe("lab_not_passed");
    // المسؤول لا يستطيع انتحال انتقالات المختبر.
    const p = await seed("InLab");
    for (const to of ["Proposed", "InLab", "LabPassed"]) {
      expect(await errorOf(await tr(p.id, { to }))).toBe("transition_not_allowed");
    }
  });

  it("approve_requires_confirm_id_and_valid_canary", async () => {
    const id = uniqueId();
    await passBoth(defText(id));
    expect((await stateOf(id))?.state).toBe("LabPassed");
    const bad = async (body: Record<string, unknown>, err: string) => {
      const r = await post(`/admin/recipes/${id}/1/transition`, { to: "Approved", reason: "اعتماد", confirmId: id, canaryPercent: 5, ...body });
      expect(r.status, JSON.stringify(body)).toBe(400);
      expect(await errorOf(r)).toBe(err);
    };
    await bad({ confirmId: "recipe.perf.other" }, "confirm_mismatch");
    await bad({ confirmId: undefined }, "confirm_mismatch");
    await bad({ canaryPercent: 10 }, "invalid_canary");
    await bad({ canaryPercent: "5" }, "invalid_canary");
    await bad({ canaryPercent: undefined }, "invalid_canary");
    await bad({ reason: "" }, "invalid_reason");
    await bad({ reason: "x".repeat(501) }, "invalid_reason");
    await bad({ extra: 1 }, "invalid_body");
    expect((await stateOf(id))?.state).toBe("LabPassed");

    const ok = await tr(id, { to: "Approved", canaryPercent: 5 });
    expect(ok.status).toBe(200);
    expect(await ok.json()).toEqual({ state: "Approved", canaryPercent: 5 });
    // تغيير النسبة Approved → Approved.
    const up = await tr(id, { to: "Approved", canaryPercent: 25 });
    expect(await up.json()).toEqual({ state: "Approved", canaryPercent: 25 });
    // canaryPercent مع انتقال غير الاعتماد = 400.
    expect(await errorOf(await tr(id, { to: "Suspended", canaryPercent: 5 }))).toBe("invalid_canary");
  });

  it("active_blocked_with_field_stats_required", async () => {
    const a = await seed("Approved");
    const r = await tr(a.id, { to: "Active" });
    expect(r.status).toBe(409);
    expect(await errorOf(r)).toBe("field_stats_required");
    const id = uniqueId();
    await passBoth(defText(id));
    expect(await errorOf(await tr(id, { to: "Active" }))).toBe("field_stats_required");
    expect((await stateOf(id))?.state).toBe("LabPassed");
  });

  it("activate_legacy_only_for_five_ids_from_lab_passed", async () => {
    // وصفة جديدة (ليست من الخمس) حتى لو LabPassed ← مرفوض.
    const n = uniqueId();
    await passBoth(defText(n));
    expect(await errorOf(await legacy(n))).toBe("transition_not_allowed");

    const id = "recipe.perf.power_plan_balanced";
    const file = labFile(id);
    // صورة واحدة فقط ← InLab ← lab_not_passed.
    expect((await uploadResults("windows-2025", [await labResult(file)])).status).toBe(200);
    expect(await errorOf(await legacy(id))).toBe("lab_not_passed");
    expect(await errorOf(await legacy(id, 1, "recipe.perf.other"))).toBe("confirm_mismatch");
    expect((await uploadResults("windows-2022", [await labResult(file)])).status).toBe(200);
    expect((await stateOf(id))?.state).toBe("LabPassed");
    // الإصدار 2 من معرّف قديم ليس «قديماً».
    const v2 = file.replace('"version": 1', '"version": 2');
    await passBoth(v2);
    expect(await errorOf(await legacy(id, 2))).toBe("transition_not_allowed");

    const r = await legacy(id);
    expect(r.status).toBe(200);
    expect(await r.json()).toEqual({ state: "Active", canaryPercent: null });
    expect((await stateOf(id))?.state).toBe("Active");
    const d = (await (await admin(`/admin/recipes/${id}/1`)).json()) as { legacyEligible: boolean; history: { toState: string; reason: string }[] };
    expect(d.legacyEligible).toBe(true);
    expect(d.history.at(-1)).toMatchObject({ toState: "Active", reason: "وصفة م1" });
    // مرة ثانية ← لا.
    expect(await errorOf(await legacy(id))).toBe("lab_not_passed");
  });

  it("suspend_adds_kv_and_reapprove_never_lifts", async () => {
    const id = uniqueId();
    const def = defText(id);
    await passBoth(def);
    expect((await tr(id, { to: "Approved", canaryPercent: 25 })).status).toBe(200);
    const flags = async () => ((await (await call("/v1/flags")).json()) as { suspended: { recipeIds: string[] } }).suspended.recipeIds;
    expect(await flags()).not.toContain(id);

    expect((await tr(id, { to: "Suspended" })).status).toBe(200);
    expect(await stateOf(id)).toEqual({ state: "Suspended", canary_percent: null });
    expect(await flags()).toContain(id);
    const origin = await env.DB.prepare("SELECT origin, version FROM recipe_suspension_origins WHERE recipe_id = ?").bind(id).all();
    expect(origin.results).toEqual([{ origin: "recipe", version: 1 }]);

    // Suspended → NeedsRetest (قرار المطوّر): الإيقاف يبقى.
    expect((await tr(id, { to: "NeedsRetest" })).status).toBe(200);
    expect(await flags()).toContain(id);
    await passBoth(def);
    expect((await stateOf(id))?.state).toBe("LabPassed");
    // إعادة الاعتماد لا ترفع الإيقاف أبداً (الرفع إجراء مستقل صريح).
    expect((await tr(id, { to: "Approved", canaryPercent: 5 })).status).toBe(200);
    expect(await flags()).toContain(id);
    // (اعتماد إصدار أحدث لا يرفعه أيضاً: انظر reapproving_v2_at_canary_keeps_v1_suspended_until_explicit_lift.)
  });

  it("concurrent_approve_second_gets_409", async () => {
    const id = uniqueId();
    await passBoth(defText(id));
    const [a, b] = await Promise.all([tr(id, { to: "Approved", canaryPercent: 5 }), tr(id, { to: "Approved", canaryPercent: 5 })]);
    expect([a.status, b.status].sort()).toEqual([200, 409]);
    expect(await errorOf(a.status === 409 ? a : b)).toBe("state_changed");
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM recipe_state_history WHERE recipe_id = ? AND to_state = 'Approved'").bind(id).first<{ n: number }>();
    expect(n?.n).toBe(1);

    // على مستوى الدفعة نفسها: UPDATE مشروط بالحالة القديمة لا يغيّر شيئاً ولا يكتب تاريخاً ولا تدقيقاً.
    const at = new Date().toISOString();
    const stale = transitionStatements(env.DB, {
      recipeId: id, version: 1, from: "LabPassed", fromCanary: null, to: "Approved", toCanary: 100, actor: "dev@example.com", reason: "قديم", at,
    });
    const res = await env.DB.batch(stale);
    expect(res[0]?.meta.changes).toBe(0);
    const n2 = await env.DB.prepare("SELECT COUNT(*) AS n FROM recipe_state_history WHERE recipe_id = ? AND to_state = 'Approved'").bind(id).first<{ n: number }>();
    expect(n2?.n).toBe(1);
    const audits = await env.DB.prepare("SELECT COUNT(*) AS n FROM audit_log WHERE at = ?").bind(at).first<{ n: number }>();
    expect(audits?.n).toBe(0);
    expect(await stateOf(id)).toEqual({ state: "Approved", canary_percent: 5 });
  });

  it("rejected_is_final_and_needs_reason", async () => {
    const { id } = await seed("InLab");
    expect(await errorOf(await tr(id, { to: "Rejected", reason: " " }))).toBe("invalid_reason");
    expect((await tr(id, { to: "Rejected", reason: "تعريف خاطئ" })).status).toBe(200);
    for (const to of ["Approved", "NeedsRetest", "Suspended"]) {
      expect((await tr(id, { to, canaryPercent: to === "Approved" ? 5 : undefined })).status).toBe(409);
    }
    // ولا المختبر يحرّكها.
    const { def } = { def: (await env.DB.prepare("SELECT definition_json FROM recipes WHERE recipe_id = ?").bind(id).first<{ definition_json: string }>())!.definition_json };
    expect((await uploadResults("windows-2025", [await labResult(def)])).status).toBe(200);
    expect((await stateOf(id))?.state).toBe("Rejected");
  });
});

describe("db triggers", () => {
  it("history_is_append_only_at_db_level", async () => {
    const id = uniqueId();
    await passBoth(defText(id));
    await expect(env.DB.prepare("UPDATE recipe_state_history SET to_state = 'Active' WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/append_only/);
    await expect(env.DB.prepare("DELETE FROM recipe_state_history WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/append_only/);
    await expect(env.DB.prepare("UPDATE lab_runs SET passed = 1 WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/append_only/);
    await expect(env.DB.prepare("DELETE FROM lab_runs WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/append_only/);
    await expect(env.DB.prepare("DELETE FROM audit_log").run()).rejects.toThrow(/append_only/);
    await expect(env.DB.prepare("UPDATE audit_log SET actor_email = 'x'").run()).rejects.toThrow(/append_only/);
    await expect(env.DB.prepare("DELETE FROM recipes WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/append_only/);
  });

  it("db_trigger_blocks_approved_without_labpassed", async () => {
    const { id } = await seed("InLab");
    await expect(env.DB.prepare("UPDATE recipes SET state = 'Approved', canary_percent = 5 WHERE recipe_id = ?").bind(id).run())
      .rejects.toThrow(/approved_requires_labpassed/);
    await expect(env.DB.prepare("UPDATE recipes SET state = 'Active' WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/active_requires_approved/);
    // الإدراج المباشر بحالة غير Proposed ممنوع.
    const x = uniqueId();
    const def = defText(x);
    await expect(
      env.DB.prepare(
        "INSERT INTO recipes (recipe_id, version, definition_json, definition_sha256, state, canary_percent, created_at, updated_at) VALUES (?, 1, ?, ?, 'Approved', 5, 'a', 'a')",
      ).bind(x, def, await sha256Hex(def)).run(),
    ).rejects.toThrow(/insert_must_be_proposed/);
    // التعريف غير قابل للتعديل.
    await expect(env.DB.prepare("UPDATE recipes SET definition_json = '{}' WHERE recipe_id = ?").bind(id).run()).rejects.toThrow(/definition_immutable/);
    // نسبة Canary فقط مع Approved، ومن المجموعة المسموحة.
    const lp = await seed("LabPassed");
    await expect(env.DB.prepare("UPDATE recipes SET state = 'Approved', canary_percent = 10 WHERE recipe_id = ?").bind(lp.id).run()).rejects.toThrow();
    await expect(env.DB.prepare("UPDATE recipes SET state = 'Approved', canary_percent = NULL WHERE recipe_id = ?").bind(lp.id).run()).rejects.toThrow();
    await expect(env.DB.prepare("UPDATE recipes SET canary_percent = 5 WHERE recipe_id = ?").bind(lp.id).run()).rejects.toThrow();
    // Rejected نهائية.
    const rj = await seed("Rejected");
    await expect(env.DB.prepare("UPDATE recipes SET state = 'NeedsRetest' WHERE recipe_id = ?").bind(rj.id).run()).rejects.toThrow(/rejected_is_final/);
  });
});

describe("db trigger 0003", () => {
  it("db_trigger_labpassed_to_active_only_for_legacy_v1", async () => {
    const at = new Date().toISOString();
    const insert = async (id: string, version: number, def: string) => {
      await env.DB.prepare(
        "INSERT INTO recipes (recipe_id, version, definition_json, definition_sha256, state, canary_percent, created_at, updated_at) VALUES (?, ?, ?, ?, 'Proposed', NULL, ?, ?)",
      ).bind(id, version, def, await sha256Hex(def), at, at).run();
      await env.DB.prepare("UPDATE recipes SET state = 'LabPassed' WHERE recipe_id = ? AND version = ?").bind(id, version).run();
    };
    const toActive = (id: string, version: number) =>
      env.DB.prepare("UPDATE recipes SET state = 'Active' WHERE recipe_id = ? AND version = ?").bind(id, version).run();
    // وصفة جديدة LabPassed ← Active: ممنوع على مستوى القاعدة حتى لو أخطأ الكود.
    const n = uniqueId();
    await insert(n, 1, defText(n));
    await expect(toActive(n, 1)).rejects.toThrow(/active_requires_approved_or_legacy/);
    // معرّف قديم بإصدار 2: ممنوع.
    const legacyId = "recipe.perf.disable_startup_machine";
    const v2 = labFile(legacyId).replace('"version": 1', '"version": 2');
    await insert(legacyId, 2, v2);
    await expect(toActive(legacyId, 2)).rejects.toThrow(/active_requires_approved_or_legacy/);
    // معرّف قديم بالإصدار 1: مسموح (استثناء «تفعيل وصفة قديمة»).
    await insert(legacyId, 1, labFile(legacyId));
    await toActive(legacyId, 1);
    expect((await stateOf(legacyId))?.state).toBe("Active");
    // Approved ← Active ما زال مسموحاً على مستوى القاعدة (المرحلة 6)؛ الكود يمنعه الآن بـ field_stats_required.
    const ap = await seed("Approved");
    await env.DB.prepare("UPDATE recipes SET state = 'Active', canary_percent = NULL WHERE recipe_id = ?").bind(ap.id).run();
    expect((await stateOf(ap.id))?.state).toBe("Active");
  });
});

describe("packs and export", () => {
  let nextPack = 1000;
  const recipeObj = (def: string, extra: Record<string, unknown>) => ({ ...(JSON.parse(def) as Record<string, unknown>), ...extra });

  it("pack_upload_rejects_recipe_state_mismatch", async () => {
    const s = await makeSigner();
    const approved = await seed("Approved");
    const active = await seed("Active");
    const labPassed = await seed("LabPassed");
    const missing = uniqueId();
    const cases: [unknown[], string[]][] = [
      [[recipeObj(defText(missing), { status: "Active" })], [missing]],
      [[recipeObj(labPassed.def, { status: "Approved", canaryPercent: 5 })], [labPassed.id]],
      [[recipeObj(approved.def, { status: "Approved", canaryPercent: 25 })], [approved.id]],
      [[recipeObj(approved.def, { status: "Active" })], [approved.id]],
      [[recipeObj(active.def, { status: "Approved", canaryPercent: 5 })], [active.id]],
      [[recipeObj(defText(active.id, 1, (d) => ((d["steps"] as { args: Record<string, string> }[])[0]!.args["scope"] = "all")), { status: "Active" })], [active.id]],
      [[recipeObj(active.def, { status: "Active" }), recipeObj(active.def, { status: "Active" })], [active.id]],
      [[recipeObj(active.def, { status: "Active", extra: 1 })], [active.id]],
      [[recipeObj(approved.def, { status: "Approved", canaryPercent: 5 }), recipeObj(labPassed.def, { status: "Approved", canaryPercent: 5 })], [labPassed.id]],
    ];
    for (const [recipes, ids] of cases) {
      const version = nextPack++;
      const r = await uploadPack(s, packText(version, { recipes }));
      expect(r.status, JSON.stringify(ids)).toBe(422);
      expect(await r.json()).toEqual({ error: "recipe_state_mismatch", recipeIds: ids });
      expect(await env.PACKS.get(`packs/${version}/pack.json`)).toBeNull();
      expect(await env.DB.prepare("SELECT version FROM packs WHERE version = ?").bind(version).first()).toBeNull();
    }
  });

  it("pack_upload_accepts_matching_recipes", async () => {
    const s = await makeSigner();
    const approved = await seed("Approved", 25);
    const active = await seed("Active");
    // ترتيب المفاتيح لا يهم.
    const reordered = Object.fromEntries(Object.entries(recipeObj(active.def, { status: "Active" })).reverse());
    const recipes = [recipeObj(approved.def, { status: "Approved", canaryPercent: 25 }), reordered];
    const r = await uploadPack(s, packText(nextPack++, { recipes }));
    expect(r.status).toBe(201);
    // حزمة بلا وصفات ما زالت مقبولة (كما في م2).
    expect((await uploadPack(s, packText(nextPack++))).status).toBe(201);
  });

  it("export_returns_only_approved_and_active", async () => {
    const seeded = {
      Approved: await seed("Approved", 100),
      Active: await seed("Active"),
      Suspended: await seed("Suspended"),
      LabPassed: await seed("LabPassed"),
      InLab: await seed("InLab"),
      NeedsRetest: await seed("NeedsRetest"),
      Rejected: await seed("Rejected"),
    };
    const r = await admin("/admin/recipes/export");
    expect(r.status).toBe(200);
    const j = (await r.json()) as { recipes: Record<string, unknown>[]; suspendedRecipeIds: string[] };
    const ids = j.recipes.map((x) => x["id"]);
    expect(ids).toContain(seeded.Approved.id);
    expect(ids).toContain(seeded.Active.id);
    for (const k of ["Suspended", "LabPassed", "InLab", "NeedsRetest", "Rejected"] as const) expect(ids).not.toContain(seeded[k].id);
    expect(j.recipes.every((x) => x["status"] === "Approved" || x["status"] === "Active")).toBe(true);
    const ap = j.recipes.find((x) => x["id"] === seeded.Approved.id)!;
    const ac = j.recipes.find((x) => x["id"] === seeded.Active.id)!;
    expect(ap["canaryPercent"]).toBe(100);
    expect("canaryPercent" in ac).toBe(false);
    expect(j.suspendedRecipeIds).toContain(seeded.Suspended.id);
    // كل وصفة مصدّرة صالحة كمدخل حزمة (inPack: true) — وهذا ما يتحقق منه PackSigner.
    for (const x of j.recipes) expect(parseRecipeText(JSON.stringify(x), true)).not.toBeNull();
    // والتصدير يُقبل كما هو في حزمة موقّعة.
    const s = await makeSigner();
    const up = await uploadPack(s, packText(nextPack++, { recipes: j.recipes }));
    expect(up.status, await up.clone().text()).toBe(201);
  });
});

describe("schema + admin views", () => {
  it("schema_matches_shared_fixtures", () => {
    const valid = Object.entries(VALID_FIXTURES);
    const invalid = Object.entries(INVALID_FIXTURES);
    expect(valid.length).toBe(6);
    expect(invalid.length).toBe(10);
    for (const [name, text] of valid) {
      const inPack = name.endsWith(".pack-entry.json");
      expect(parseRecipeText(text, inPack), name).not.toBeNull();
      expect(parseRecipeText(text, !inPack), `${name} (other mode)`).toBeNull();
    }
    for (const [name, text] of invalid) {
      expect(parseRecipeText(text, false), name).toBeNull();
      expect(parseRecipeText(text, true), name).toBeNull();
    }
    const lab = Object.entries(LAB_FILES);
    expect(lab.length).toBe(11);
    for (const [name, text] of lab) expect(parseRecipeText(text, false), name).not.toBeNull();
    // قوالب: حرفي أو عنصر نائب كامل فقط.
    const withArg = (v: string, forEach: boolean) =>
      defText("recipe.test.tpl", 1, (d) => {
        const step = (d["steps"] as Record<string, unknown>[])[0]!;
        step["args"] = { name: v };
        if (forEach) step["forEach"] = { evidenceKind: "startup.item", where: [], max: 3 };
      });
    expect(parseRecipeText(withArg("{{item.name}}", true), false)).not.toBeNull();
    expect(parseRecipeText(withArg("{{evidence.temp.size.bytes}}", false), false)).not.toBeNull();
    expect(parseRecipeText(withArg("C:\\{{item.name}}", true), false)).toBeNull();
    expect(parseRecipeText(withArg("{{item.name}}x", true), false)).toBeNull();
    expect(parseRecipeText(withArg("{{ item.name }}", true), false)).toBeNull();
    expect(parseRecipeText(withArg("{{item.name}}", false), false)).toBeNull();
  });

  it("admin_recipes_list_and_detail_shapes", async () => {
    const id = uniqueId();
    await passBoth(defText(id));
    const list = (await (await admin("/admin/recipes")).json()) as Record<string, unknown>[];
    const row = list.find((x) => x["recipeId"] === id)!;
    expect(row).toMatchObject({ recipeId: id, version: 1, state: "LabPassed", canaryPercent: null, latestLab: { passed: true } });
    expect(typeof row["titleAr"]).toBe("string");
    const d = (await (await admin(`/admin/recipes/${id}/1`)).json()) as Record<string, unknown>;
    expect(Object.keys(d).sort()).toEqual(["canaryPercent", "definition", "definitionSha256", "history", "labRuns", "legacyEligible", "state"]);
    expect(d["legacyEligible"]).toBe(false);
    expect((d["labRuns"] as unknown[]).length).toBe(2);
    expect((d["labRuns"] as Record<string, unknown>[])[0]).toMatchObject({ passed: true, runRef: "9001/1", failureKey: null });
    expect((await admin("/admin/recipes/not-an-id/1")).status).toBe(404);
    expect((await admin(`/admin/recipes/${id}/99`)).status).toBe(404);
    // كل واجهات الوصفات خلف Access.
    expect((await call("/admin/recipes")).status).toBe(401);
    expect((await call(`/admin/recipes/${id}/1/transition`, { method: "POST", headers: JSON_WRITE, body: "{}" })).status).toBe(401);
  });

  it("every_transition_audited", async () => {
    const id = uniqueId();
    const def = defText(id);
    await passBoth(def); // null→Proposed→InLab→LabPassed
    await tr(id, { to: "Approved", canaryPercent: 5 });
    await tr(id, { to: "Approved", canaryPercent: 25 });
    await tr(id, { to: "Suspended" });
    await tr(id, { to: "NeedsRetest" });
    await uploadResults("windows-2025", [await labResult(def, { passed: false })]); // NeedsRetest→InLab
    const h = await env.DB.prepare("SELECT from_state, to_state, actor FROM recipe_state_history WHERE recipe_id = ? ORDER BY id").bind(id)
      .all<{ from_state: string | null; to_state: string; actor: string }>();
    expect(h.results.map((x) => `${x.from_state}>${x.to_state}`)).toEqual([
      "null>Proposed", "Proposed>InLab", "InLab>LabPassed", "LabPassed>Approved", "Approved>Approved",
      "Approved>Suspended", "Suspended>NeedsRetest", "NeedsRetest>InLab",
    ]);
    const a = await env.DB.prepare(
      "SELECT actor_email, details_json FROM audit_log WHERE action = 'recipe.transition' AND json_extract(details_json, '$.recipeId') = ? ORDER BY id",
    ).bind(id).all<{ actor_email: string; details_json: string }>();
    expect(a.results.length).toBe(h.results.length);
    a.results.forEach((x, i) => {
      const d = JSON.parse(x.details_json) as { from: string | null; to: string };
      expect(`${d.from}>${d.to}`).toBe(`${h.results[i]!.from_state}>${h.results[i]!.to_state}`);
      expect(x.actor_email).toBe(h.results[i]!.actor);
    });
    expect(h.results.filter((x) => x.actor === "dev@example.com").length).toBe(4);
  });
});

describe("lifting recipe suspensions (explicit, never automatic)", () => {
  let nextPack = 900000;
  const recipeObj = (def: string, extra: Record<string, unknown>) => ({ ...(JSON.parse(def) as Record<string, unknown>), ...extra });
  const lift = (id: string, body: Record<string, unknown> = {}) =>
    post(`/admin/recipes/${id}/lift-suspension`, { reason: "الحزمة النشطة لم تعد تحوي الإصدار الموقوف", confirmId: id, ...body });
  const kvIds = async () => ((await (await call("/v1/flags")).json()) as { suspended: { recipeIds: string[] } }).suspended.recipeIds;
  type Sus = { activePackVersion: number | null; items: { recipeId: string; suspendedVersion: number | null; manual: boolean; packRecipeVersion: number | null; liftable: boolean; blockedBy: string | null }[] };
  const suspensions = async () => (await (await admin("/admin/recipes/suspensions")).json()) as Sus;
  const itemOf = async (id: string) => (await suspensions()).items.find((i) => i.recipeId === id);

  it("lift_rule_pure_table", async () => {
    const { liftBlock } = await import("../src/suspensions");
    const pack = (m: Record<string, number>) => ({ version: 7, recipeVersions: new Map(Object.entries(m)) });
    const id = "recipe.test.x_y";
    expect(liftBlock(false, { recipeVersion: 1, manual: false }, pack({}), id)).toBe("not_suspended");
    expect(liftBlock(true, { recipeVersion: 1, manual: true }, pack({}), id)).toBe("manual_suspension");
    expect(liftBlock(true, { recipeVersion: null, manual: false }, pack({}), id)).toBe("not_recipe_suspension");
    expect(liftBlock(true, { recipeVersion: 1, manual: false }, null, id)).toBe("no_active_pack");
    expect(liftBlock(true, { recipeVersion: 2, manual: false }, pack({ [id]: 2 }), id)).toBe("pack_contains_suspended_version");
    expect(liftBlock(true, { recipeVersion: 2, manual: false }, pack({ [id]: 1 }), id)).toBe("pack_contains_suspended_version");
    expect(liftBlock(true, { recipeVersion: 2, manual: false }, pack({ [id]: 3 }), id)).toBeNull();
    expect(liftBlock(true, { recipeVersion: 2, manual: false }, pack({ other: 1 }), id)).toBeNull();
  });

  it("reapproving_v2_at_canary_keeps_v1_suspended_until_explicit_lift", async () => {
    const s = await makeSigner();
    const id = uniqueId();
    const v1 = defText(id);
    await passBoth(v1);
    expect((await tr(id, { to: "Approved", canaryPercent: 100 })).status).toBe(200);
    // حزمة نشطة فيها v1 بنسبة 100%.
    expect((await uploadPack(s, packText(nextPack++, { recipes: [recipeObj(v1, { status: "Approved", canaryPercent: 100 })] }), undefined, "?activate=1")).status).toBe(201);
    expect((await tr(id, { to: "Suspended" })).status).toBe(200);
    expect(await kvIds()).toContain(id);

    // اعتماد v2 بنسبة 5% لا يرفع إيقاف v1.
    const v2 = defText(id, 2);
    await passBoth(v2);
    expect((await tr(id, { to: "Approved", canaryPercent: 5 }, 2)).status).toBe(200);
    expect(await kvIds()).toContain(id);

    // الحزمة النشطة ما زالت تحوي v1 ← الرفع مرفوض.
    expect(await itemOf(id)).toMatchObject({ suspendedVersion: 1, manual: false, packRecipeVersion: 1, liftable: false, blockedBy: "pack_contains_suspended_version" });
    const r1 = await lift(id);
    expect(r1.status).toBe(409);
    expect(await errorOf(r1)).toBe("pack_contains_suspended_version");
    expect(await kvIds()).toContain(id);

    // التصدير: v2 أحدث من كل إصدار موقوف ← لا يُدرج المعرّف في إيقاف الحزمة (وإلا لأوقفت الحزمةُ v2 نفسه).
    const ex = (await (await admin("/admin/recipes/export")).json()) as { recipes: Record<string, unknown>[]; suspendedRecipeIds: string[] };
    expect(ex.recipes.filter((x) => x["id"] === id).map((x) => x["version"])).toEqual([2]);
    expect(ex.suspendedRecipeIds).not.toContain(id);
    // حزمة جديدة نشطة فيها v2 فقط.
    expect((await uploadPack(s, packText(nextPack++, { recipes: [recipeObj(v2, { status: "Approved", canaryPercent: 5 })] }), undefined, "?activate=1")).status).toBe(201);
    expect(await itemOf(id)).toMatchObject({ packRecipeVersion: 2, liftable: true, blockedBy: null });

    // تأكيد مكتوب وسبب إلزاميان.
    expect(await errorOf(await lift(id, { confirmId: "recipe.perf.other" }))).toBe("confirm_mismatch");
    expect(await errorOf(await lift(id, { reason: " " }))).toBe("invalid_reason");
    expect(await errorOf(await lift(id, { extra: 1 }))).toBe("invalid_body");
    const ok = await lift(id);
    expect(ok.status).toBe(200);
    expect(await ok.json()).toMatchObject({ recipeId: id, lifted: true });
    expect(await kvIds()).not.toContain(id);
    const a = await env.DB.prepare("SELECT actor_email, details_json FROM audit_log WHERE action = 'recipe.lift_suspension' ORDER BY id DESC LIMIT 1")
      .first<{ actor_email: string; details_json: string }>();
    expect(a?.actor_email).toBe("dev@example.com");
    expect(JSON.parse(a!.details_json)).toMatchObject({ recipeId: id, suspendedVersion: 1, packRecipeVersion: 2 });
    // مرة ثانية ← ليس موقوفاً.
    expect(await errorOf(await lift(id))).toBe("not_suspended");
  });

  it("manual_or_unknown_origin_suspension_never_lifted_from_recipes", async () => {
    const id = uniqueId();
    await passBoth(defText(id));
    expect((await tr(id, { to: "Approved", canaryPercent: 5 })).status).toBe(200);
    expect((await tr(id, { to: "Suspended" })).status).toBe(200);
    // المطوّر أضافه يدوياً أيضاً من صفحة الأعلام ← يبقى يدوياً.
    const cur = (await (await admin("/admin/flags")).json()) as { suspended: { brickIds: string[]; recipeIds: string[] } };
    const manualId = uniqueId();
    const set = await post("/admin/flags", { suspended: { recipeIds: [...cur.suspended.recipeIds, manualId] } });
    expect(set.status).toBe(200);
    expect(await itemOf(manualId)).toMatchObject({ manual: true, suspendedVersion: null, liftable: false, blockedBy: "manual_suspension" });
    expect(await errorOf(await lift(manualId))).toBe("manual_suspension");
    expect(await kvIds()).toContain(manualId);

    // معرّف موقوف بالوصفة ثم أُضيف يدوياً؟ نحاكيه: إيقاف يدوي لمعرّف موقوف أصلاً لا يضيف «يدوي» (لم يتغيّر شيء)،
    // لكن حذفه يدوياً ثم إضافته يدوياً يجعله يدوياً.
    const withoutId = (await kvIds()).filter((x) => x !== id);
    expect((await post("/admin/flags", { suspended: { recipeIds: withoutId } })).status).toBe(200);
    expect((await env.DB.prepare("SELECT COUNT(*) AS n FROM recipe_suspension_origins WHERE recipe_id = ?").bind(id).first<{ n: number }>())?.n).toBe(0);
    expect((await post("/admin/flags", { suspended: { recipeIds: [...withoutId, id] } })).status).toBe(200);
    expect(await errorOf(await lift(id))).toBe("manual_suspension");

    // معرّف في KV بلا مصدر معروف (قبل الترحيل 0003) ← يُعامل كيدوي.
    const legacyKv = uniqueId();
    const f = (await (await admin("/admin/flags")).json()) as Record<string, unknown> & { suspended: { recipeIds: string[] } };
    f.suspended.recipeIds.push(legacyKv);
    await env.FLAGS.put("config", JSON.stringify(f));
    expect(await errorOf(await lift(legacyKv))).toBe("not_recipe_suspension");
    const ex = (await (await admin("/admin/recipes/export")).json()) as { suspendedRecipeIds: string[] };
    expect(ex.suspendedRecipeIds).toContain(legacyKv);
    expect(ex.suspendedRecipeIds).toContain(manualId);
  });
});
