import { describe, expect, it } from "vitest";
import { createHttpApi } from "../src/api";
import {
  CANARY_CHOICES,
  STATE_LABELS,
  actionReady,
  allowedActions,
  approveReady,
  canLift,
  confirmIdMatches,
  describeSuspension,
  LIFT_BLOCK_LABELS,
  LIFT_RULE_AR,
  describePrecondition,
  needsRetestIds,
  safeSourceUrl,
} from "../src/logic";
import { mockApi } from "../src/mock";
import type { RecipeState } from "../src/types";

const ID = "recipe.perf.clean_user_temp";

describe("الوصفات: الإجراءات والتأكيد", () => {
  it("allowed_actions_per_state (جدول العقد 5)", () => {
    expect(allowedActions("Proposed", false)).toEqual(["reject"]);
    expect(allowedActions("InLab", false)).toEqual(["reject"]);
    expect(allowedActions("NeedsRetest", false)).toEqual(["reject"]);
    expect(allowedActions("LabPassed", false)).toEqual(["approve", "reject"]);
    expect(allowedActions("LabPassed", true)).toEqual(["approve", "activateLegacy", "reject"]);
    expect(allowedActions("Approved", true)).toEqual(["changeCanary", "suspend"]);
    expect(allowedActions("Active", true)).toEqual(["suspend"]);
    expect(allowedActions("Suspended", false)).toEqual(["unsuspend"]);
    expect(allowedActions("Rejected", true)).toEqual([]);
    // «تفعيل وصفة قديمة» لا يظهر إلا من LabPassed وللمؤهَّلة
    for (const s of Object.keys(STATE_LABELS) as RecipeState[]) {
      if (s !== "LabPassed") expect(allowedActions(s, true)).not.toContain("activateLegacy");
    }
    // لا انتقال إلى Active من اللوحة لوصفة جديدة (م6)
    expect(allowedActions("Approved", false)).not.toContain("approve");
  });

  it("approve_disabled_until_typed_id_matches", () => {
    const f = { canary: 5, reason: "اجتازت المختبر", typedId: "" };
    expect(approveReady(f, ID)).toBe(false);
    expect(approveReady({ ...f, typedId: ID.slice(0, -1) }, ID)).toBe(false);
    expect(approveReady({ ...f, typedId: ID.toUpperCase() }, ID)).toBe(false);
    expect(approveReady({ ...f, typedId: ` ${ID}` }, ID)).toBe(false);
    expect(confirmIdMatches(ID, ID)).toBe(true);
    expect(approveReady({ ...f, typedId: ID }, ID)).toBe(true);
    expect(actionReady({ reason: "", typedId: ID }, ID)).toBe(false);
    expect(actionReady({ reason: "سبب", typedId: ID }, ID)).toBe(true);
  });

  it("approve_requires_canary_choice", () => {
    expect(CANARY_CHOICES).toEqual([5, 25, 100]);
    const f = { canary: null as number | null, reason: "سبب", typedId: ID };
    expect(approveReady(f, ID)).toBe(false);
    expect(approveReady({ ...f, canary: 10 }, ID)).toBe(false);
    expect(approveReady({ ...f, canary: 50 }, ID)).toBe(false);
    for (const c of CANARY_CHOICES) expect(approveReady({ ...f, canary: c }, ID)).toBe(true);
  });

  it("only_https_source_links_rendered", () => {
    expect(safeSourceUrl("https://learn.microsoft.com/windows/")).toBe("https://learn.microsoft.com/windows/");
    expect(safeSourceUrl("http://example.com")).toBeNull();
    expect(safeSourceUrl("javascript:alert(1)")).toBeNull();
    expect(safeSourceUrl("data:text/html,x")).toBeNull();
    expect(safeSourceUrl("ftp://x.y/z")).toBeNull();
    expect(safeSourceUrl("//evil.com")).toBeNull();
    expect(safeSourceUrl(null)).toBeNull();
    expect(safeSourceUrl(`https://a.b/${"x".repeat(500)}`)).toBeNull();
  });

  it("state_labels_arabic", () => {
    expect(STATE_LABELS).toEqual({
      Proposed: "مقترحة",
      InLab: "قيد الاختبار",
      LabPassed: "اجتازت المختبر",
      Approved: "معتمدة (Canary)",
      Active: "منشورة",
      Suspended: "موقوفة",
      Rejected: "مرفوضة",
      NeedsRetest: "تحتاج إعادة اختبار",
    });
  });

  it("needs_retest_alert_shown", async () => {
    const rows = await mockApi().listRecipes();
    expect(needsRetestIds(rows)).toEqual(["recipe.perf.disable_startup_machine"]);
    expect(needsRetestIds([{ recipeId: "a", state: "Active" }])).toEqual([]);
  });

  it("الشروط المسبقة بصياغة مقروءة", () => {
    const t = describePrecondition({ evidenceKind: "temp.size", where: [{ field: "bytes", op: "Gte", value: "104857600" }] });
    expect(t).toContain("temp.size");
    expect(t).toContain("≥");
  });
});

describe("الوصفات: الوضع التجريبي", () => {
  it("كل الحالات الثماني ممثّلة", async () => {
    const states = new Set((await mockApi().listRecipes()).map((r) => r.state));
    for (const s of Object.keys(STATE_LABELS)) expect(states.has(s as RecipeState)).toBe(true);
  });

  it("اعتماد ثم تأكيد غير مطابق يُرفض، وتفعيل قديمة لوصفة جديدة يُرفض", async () => {
    const api = mockApi();
    await expect(api.transitionRecipe("recipe.perf.trim_ssd", 1, { to: "Approved", canaryPercent: 5, reason: "x", confirmId: "no" })).rejects.toMatchObject({ status: 400 });
    const r = await api.transitionRecipe("recipe.perf.trim_ssd", 1, { to: "Approved", canaryPercent: 5, reason: "x", confirmId: "recipe.perf.trim_ssd" });
    expect(r).toEqual({ state: "Approved", canaryPercent: 5 });
    await expect(api.activateLegacyRecipe("recipe.perf.trim_ssd", 1, { reason: "x", confirmId: "recipe.perf.trim_ssd" })).rejects.toMatchObject({ status: 409 });
    const legacy = await api.activateLegacyRecipe(ID, 1, { reason: "x", confirmId: ID });
    expect(legacy.state).toBe("Active");
  });
});

describe("api_wraps_contract_4_paths", () => {
  function fake() {
    const calls: { method: string; url: string; body?: unknown; headers?: HeadersInit }[] = [];
    const f = (async (url: string, init: RequestInit) => {
      calls.push({ method: init.method ?? "GET", url, body: init.body, headers: init.headers });
      const body = url.endsWith("/export") ? { recipes: [], suspendedRecipeIds: [] } : url.endsWith("/admin/recipes") ? [] : { state: "Approved", canaryPercent: 5 };
      return Response.json(body);
    }) as unknown as typeof fetch;
    return { calls, api: createHttpApi("", f) };
  }
  it("المسارات والطرق والجسم حرفياً", async () => {
    const { api, calls } = fake();
    await api.listRecipes();
    await api.getRecipe(ID, 1);
    await api.transitionRecipe(ID, 1, { to: "Approved", canaryPercent: 25, reason: "سبب", confirmId: ID });
    await api.activateLegacyRecipe(ID, 1, { reason: "سبب", confirmId: ID });
    await api.exportRecipes();
    await api.listSuspensions();
    await api.liftSuspension(ID, { reason: "سبب", confirmId: ID });
    expect(calls.map((c) => `${c.method} ${c.url}`)).toEqual([
      "GET /admin/recipes",
      `GET /admin/recipes/${ID}/1`,
      `POST /admin/recipes/${ID}/1/transition`,
      `POST /admin/recipes/${ID}/1/activate-legacy`,
      "GET /admin/recipes/export",
      "GET /admin/recipes/suspensions",
      `POST /admin/recipes/${ID}/lift-suspension`,
    ]);
    expect(JSON.parse(String(calls[6]!.body))).toEqual({ reason: "سبب", confirmId: ID });
    expect(new Headers(calls[6]!.headers).get("Content-Type")).toBe("application/json");
    expect(JSON.parse(String(calls[2]!.body))).toEqual({ to: "Approved", canaryPercent: 25, reason: "سبب", confirmId: ID });
    expect(JSON.parse(String(calls[3]!.body))).toEqual({ reason: "سبب", confirmId: ID });
    expect(new Headers(calls[2]!.headers).get("Content-Type")).toBe("application/json");
  });
  it("server_error_body_maps_to_error_code", async () => {
    // السيرفر يردّ {error: "<رمز>"}؛ الواجهة تترجم الرمز (لا نص JSON خام).
    const f = (async () => Response.json({ error: "lab_not_passed" }, { status: 409 })) as unknown as typeof fetch;
    await expect(createHttpApi("", f).transitionRecipe(ID, 1, { to: "Approved", canaryPercent: 5, reason: "س", confirmId: ID }))
      .rejects.toMatchObject({ status: 409, message: "lab_not_passed" });
    const g = (async () => Response.json({ error: "recipe_state_mismatch", recipeIds: [ID] }, { status: 422 })) as unknown as typeof fetch;
    await expect(createHttpApi("", g).uploadPack("{}", "{}")).rejects.toMatchObject({ status: 422, message: "recipe_state_mismatch", recipeIds: [ID] });
    const t = (async () => new Response("bad gateway", { status: 502 })) as unknown as typeof fetch;
    await expect(createHttpApi("", t).listRecipes()).rejects.toMatchObject({ status: 502, message: "bad gateway" });
  });
  it("يرفض معرّفاً أو إصداراً غير صالح قبل أي طلب", async () => {
    const { api, calls } = fake();
    await expect(api.getRecipe("../admin/flags", 1)).rejects.toMatchObject({ status: 400 });
    await expect(api.getRecipe(ID, 0)).rejects.toMatchObject({ status: 400 });
    await expect(api.liftSuspension("../admin/flags", { reason: "س", confirmId: "x" })).rejects.toMatchObject({ status: 400 });
    expect(calls).toHaveLength(0);
  });
});

describe("رفع إيقاف الأجهزة: إجراء صريح لا تلقائي", () => {
  const item = (over: Record<string, unknown> = {}) => ({
    recipeId: ID, suspendedVersion: 1, manual: false, packRecipeVersion: 2, liftable: true, blockedBy: null, ...over,
  }) as Parameters<typeof canLift>[0];

  it("lift_button_only_when_server_allows_and_not_manual", () => {
    expect(canLift(item())).toBe(true);
    expect(canLift(item({ liftable: false, blockedBy: "pack_contains_suspended_version" }))).toBe(false);
    expect(canLift(item({ manual: true, liftable: false, blockedBy: "manual_suspension" }))).toBe(false);
    expect(canLift(item({ suspendedVersion: null, liftable: false, blockedBy: "not_recipe_suspension" }))).toBe(false);
    // حتى لو أخطأ السيرفر وقال liftable مع إيقاف يدوي: لا زر.
    expect(canLift(item({ manual: true }))).toBe(false);
  });

  it("lift_rule_and_reasons_in_fusha", () => {
    expect(LIFT_RULE_AR).toContain("لا يُرفع إيقاف وصفة عن الأجهزة تلقائياً");
    for (const k of ["not_suspended", "manual_suspension", "not_recipe_suspension", "no_active_pack", "pack_contains_suspended_version"] as const) {
      expect(LIFT_BLOCK_LABELS[k]).toMatch(/[\u0600-\u06FF]/);
    }
    expect(describeSuspension(item())).toContain("من الوصفة (حتى الإصدار 1)");
    expect(describeSuspension(item({ manual: true, suspendedVersion: null, packRecipeVersion: null }))).toContain("يدوي");
  });

  it("mock_reapprove_keeps_suspension_until_explicit_lift", async () => {
    const api = mockApi();
    const s1 = await api.listSuspensions();
    const sus = s1.items.find((i) => i.suspendedVersion !== null)!;
    expect(sus).toBeDefined();
    // إعادة الاختبار لا ترفع الإيقاف.
    await api.transitionRecipe(sus.recipeId, sus.suspendedVersion!, { to: "NeedsRetest", reason: "س", confirmId: sus.recipeId });
    expect((await api.listSuspensions()).items.map((i) => i.recipeId)).toContain(sus.recipeId);
    await expect(api.liftSuspension(sus.recipeId, { reason: "س", confirmId: "no" })).rejects.toMatchObject({ status: 400 });
    await api.liftSuspension(sus.recipeId, { reason: "س", confirmId: sus.recipeId });
    expect((await api.listSuspensions()).items.map((i) => i.recipeId)).not.toContain(sus.recipeId);
  });
});
