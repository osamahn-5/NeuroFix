// م3 Task C: استقبال نتائج المختبر بهوية GitHub OIDC (العقد 3) وانتقالات المختبر (العقد 5).
import { env } from "cloudflare:workers";
import { beforeAll, beforeEach, describe, expect, it } from "vitest";
import { resetLabKeyCacheForTests } from "../src/oidc";
import { admin, call, JSON_WRITE, mockAccessCerts } from "./helpers";
import {
  COMMIT, defText, jwksFetches, labResult, labToken, mockGithubJwks, passBoth, postLab, uniqueId, uploadResults,
} from "./lab-helpers";

beforeAll(async () => {
  await mockAccessCerts();
  await mockGithubJwks();
});
beforeEach(() => resetLabKeyCacheForTests());

const stateOf = async (id: string, version = 1) =>
  (await env.DB.prepare("SELECT state, canary_percent FROM recipes WHERE recipe_id = ? AND version = ?").bind(id, version)
    .first<{ state: string; canary_percent: number | null }>()) ?? null;
const runsOf = async (id: string) =>
  (await env.DB.prepare("SELECT COUNT(*) AS n FROM lab_runs WHERE recipe_id = ?").bind(id).first<{ n: number }>())?.n ?? 0;

/** يرفع نتيجة ناجحة لوصفة جديدة برمز بادعاءات معدّلة ويتوقع 401 دون أي أثر. */
async function expectRejectedToken(over: Record<string, unknown>, opts: Parameters<typeof labToken>[1] = {}): Promise<void> {
  const id = uniqueId();
  const body = { format: 1, image: "windows-2025", appCommit: COMMIT, results: [await labResult(defText(id))] };
  const r = await postLab(body, await labToken(over, opts));
  expect(r.status, JSON.stringify({ over, opts })).toBe(401);
  expect(await stateOf(id)).toBeNull();
  expect(await runsOf(id)).toBe(0);
}

describe("lab upload (OIDC)", () => {
  it("lab_upload_accepts_main_push_token_and_registers_proposed_then_inlab", async () => {
    const id = uniqueId();
    const r = await uploadResults("windows-2025", [await labResult(defText(id))]);
    expect(r.status).toBe(200);
    expect(await r.json()).toEqual({ results: [{ recipeId: id, version: 1, passed: true, state: "InLab" }] });
    const h = await env.DB.prepare("SELECT from_state, to_state, actor FROM recipe_state_history WHERE recipe_id = ? ORDER BY id").bind(id).all();
    expect(h.results).toEqual([
      { from_state: null, to_state: "Proposed", actor: "lab:9001/1" },
      { from_state: "Proposed", to_state: "InLab", actor: "lab:9001/1" },
    ]);
    const run = await env.DB.prepare("SELECT image, app_commit, run_ref, passed FROM lab_runs WHERE recipe_id = ?").bind(id).first();
    expect(run).toEqual({ image: "windows-2025", app_commit: COMMIT, run_ref: "9001/1", passed: 1 });
    // workflow_dispatch وschedule مقبولان أيضاً (التشغيل اليدوي والأسبوعي).
    for (const event_name of ["workflow_dispatch", "schedule"]) {
      const other = uniqueId();
      expect((await uploadResults("windows-2022", [await labResult(defText(other))], { event_name })).status).toBe(200);
    }
  });

  it("lab_upload_rejects_pull_request_event", async () => {
    await expectRejectedToken({ event_name: "pull_request" });
    await expectRejectedToken({ event_name: "pull_request_target" });
    await expectRejectedToken({ event_name: undefined });
  });

  it("lab_upload_rejects_other_ref", async () => {
    await expectRejectedToken({ ref: "refs/heads/dev" });
    await expectRejectedToken({ ref: "refs/pull/7/merge" });
    await expectRejectedToken({ ref: "refs/tags/v1" });
  });

  it("lab_upload_rejects_other_workflow_ref", async () => {
    await expectRejectedToken({ workflow_ref: "osamahn-5/NeuroFix/.github/workflows/ci.yml@refs/heads/main" });
    await expectRejectedToken({ workflow_ref: "osamahn-5/NeuroFix/.github/workflows/lab.yml@refs/heads/dev" });
    await expectRejectedToken({ workflow_ref: "evil/NeuroFix/.github/workflows/lab.yml@refs/heads/main" });
  });

  it("lab_upload_rejects_other_repository_id", async () => {
    await expectRejectedToken({ repository_id: "1" });
    await expectRejectedToken({ repository_id: undefined });
    await expectRejectedToken({ repository: "evil/NeuroFix" });
    await expectRejectedToken({ runner_environment: "self-hosted" });
    // متغير غير مضبوط ("0") = رفض كل شيء.
    const id = uniqueId();
    const body = { format: 1, image: "windows-2025", appCommit: COMMIT, results: [await labResult(defText(id))] };
    const r = await call("/lab/results", {
      method: "POST",
      headers: { authorization: `Bearer ${await labToken()}`, "content-type": "application/json" },
      body: JSON.stringify(body),
    }, { LAB_REPOSITORY_ID: "0" });
    expect(r.status).toBe(401);
  });

  it("lab_upload_rejects_replayed_jti", async () => {
    const id = uniqueId();
    const token = await labToken({ jti: `replay-${id}` });
    const body = { format: 1, image: "windows-2025", appCommit: COMMIT, results: [await labResult(defText(id))] };
    expect((await postLab(body, token)).status).toBe(200);
    const before = await env.DB.prepare("SELECT COUNT(*) AS n FROM recipe_state_history WHERE recipe_id = ?").bind(id).first<{ n: number }>();
    expect((await postLab(body, token)).status).toBe(401);
    expect(await runsOf(id)).toBe(1);
    const after = await env.DB.prepare("SELECT COUNT(*) AS n FROM recipe_state_history WHERE recipe_id = ?").bind(id).first<{ n: number }>();
    expect(after?.n).toBe(before?.n);
  });

  it("lab_upload_rejects_expired_or_wrong_aud_or_alg_none", async () => {
    const now = Math.floor(Date.now() / 1000);
    await expectRejectedToken({ exp: now - 120, iat: now - 600, nbf: now - 600 });
    await expectRejectedToken({ iat: now + 600, nbf: now + 600, exp: now + 900 });
    await expectRejectedToken({ aud: "other" });
    await expectRejectedToken({ aud: ["neurofix-lab", "other"] });
    await expectRejectedToken({ iss: "https://evil.example" });
    await expectRejectedToken({}, { alg: "none", unsigned: true });
    await expectRejectedToken({}, { alg: "HS256" });
    await expectRejectedToken({}, { wrongKey: true });
    await expectRejectedToken({}, { kid: "unknown" });
    const id = uniqueId();
    expect((await postLab({ format: 1, image: "windows-2025", appCommit: COMMIT, results: [await labResult(defText(id))] }, null)).status).toBe(401);
    // داخل سماح الدقيقة: مقبول.
    expect((await uploadResults("windows-2025", [await labResult(defText(uniqueId()))], { exp: now - 30 })).status).toBe(200);
  });

  it("unknown_kid_forces_jwks_refresh_at_most_once_per_minute", async () => {
    await labToken(); // تهيئة
    const start = jwksFetches.n;
    for (let i = 0; i < 5; i++) await expectRejectedToken({}, { kid: `nope-${i}` });
    // جلب عادي واحد + جلب قسري واحد فقط.
    expect(jwksFetches.n - start).toBeLessThanOrEqual(2);
  });

  it("lab_upload_rejects_sha_mismatch_and_unknown_field", async () => {
    const id = uniqueId();
    const good = await labResult(defText(id));
    const bad = async (body: unknown, error: string) => {
      const r = await postLab(body, await labToken());
      expect(r.status).toBe(400);
      expect(((await r.json()) as { error: string }).error).toBe(error);
    };
    const wrap = (results: unknown[], extra: Record<string, unknown> = {}) => ({ format: 1, image: "windows-2025", appCommit: COMMIT, results, ...extra });
    await bad(wrap([{ ...good, definitionSha256: "0".repeat(64) }]), "definition_sha_mismatch");
    await bad(wrap([{ ...good, definition: `${good["definition"] as string} ` }]), "definition_sha_mismatch");
    await bad(wrap([{ ...good, note: "free text" }]), "invalid_result");
    await bad(wrap([good], { userName: "ali" }), "invalid_body");
    await bad(wrap([{ ...good, checks: { ...(good["checks"] as object), extra: "pass" } }]), "invalid_checks");
    await bad(wrap([{ ...good, failureKey: "the disk exploded" }]), "invalid_failure_key");
    await bad({ ...wrap([good]), appCommit: "f".repeat(40) }, "commit_mismatch");
    await bad({ ...wrap([good]), image: "windows-2019" }, "invalid_image");
    await bad(wrap([good, good]), "duplicate_result");
    await bad(wrap([{ ...good, recipeId: uniqueId() }]), "invalid_definition");
    // تعريف بحقل مجهول = وصفة معطوبة.
    const broken = defText(id, 1, (d) => (d["extra"] = 1));
    await bad(wrap([await labResult(broken)]), "invalid_definition");
    // لبنات محسوبة لا تطابق التعريف.
    await bad(wrap([{ ...good, computed: { level: "Safe", requiresAdmin: false, brickIds: ["perf.other"] } }]), "computed_mismatch");
    expect(await stateOf(id)).toBeNull();
    expect(await runsOf(id)).toBe(0);
  });

  it("lab_passes_only_when_both_images_passed_same_sha", async () => {
    const id = uniqueId();
    const def = defText(id);
    const up = async (image: "windows-2022" | "windows-2025", passed: boolean) => {
      const r = await uploadResults(image, [await labResult(def, { passed })]);
      expect(r.status).toBe(200);
      return ((await r.json()) as { results: { state: string; passed: boolean }[] }).results[0]!;
    };
    expect(await up("windows-2025", true)).toMatchObject({ state: "InLab", passed: true });
    expect(await up("windows-2025", true)).toMatchObject({ state: "InLab" }); // صورة واحدة لا تكفي
    expect(await up("windows-2022", false)).toMatchObject({ state: "InLab", passed: false });
    expect(await up("windows-2022", true)).toMatchObject({ state: "LabPassed" });

    // not_reversible مقبول فقط مع rollbackPolicy = none.
    const auto = uniqueId();
    const autoDef = defText(auto, 1, (d) => (d["rollbackPolicy"] = "auto"));
    for (const image of ["windows-2022", "windows-2025"] as const) {
      const res = await labResult(autoDef);
      (res["checks"] as Record<string, string>)["rollback"] = "not_reversible";
      expect((await uploadResults(image, [res])).status).toBe(200);
    }
    expect((await stateOf(auto))?.state).toBe("InLab");
    // Inconclusive ليس نجاحاً.
    const inc = uniqueId();
    for (const image of ["windows-2022", "windows-2025"] as const) {
      const res = await labResult(defText(inc));
      (res["metric"] as Record<string, unknown>)["verdict"] = "Inconclusive";
      expect((await uploadResults(image, [res])).status).toBe(200);
    }
    expect((await stateOf(inc))?.state).toBe("InLab");
  });

  it("lab_passes_only_when_both_images_share_same_app_commit", async () => {
    const id = uniqueId();
    const def = defText(id);
    const OTHER = "fedcba9876543210fedcba9876543210fedcba98";
    const up = async (image: "windows-2022" | "windows-2025", commit: string) => {
      const r = await postLab({ format: 1, image, appCommit: commit, results: [await labResult(def)] }, await labToken({ sha: commit }));
      expect(r.status).toBe(200);
      return ((await r.json()) as { results: { state: string }[] }).results[0]!.state;
    };
    // نجاح على إيداعين مختلفين لا يكفي.
    expect(await up("windows-2025", COMMIT)).toBe("InLab");
    expect(await up("windows-2022", OTHER)).toBe("InLab");
    // والاعتماد من اللوحة يرى الشيء نفسه.
    const ap = await admin(`/admin/recipes/${id}/1/transition`, {
      method: "POST", headers: JSON_WRITE, body: JSON.stringify({ to: "Approved", canaryPercent: 5, reason: "اختبار", confirmId: id }),
    });
    expect(ap.status).toBe(409);
    // الصورتان على الإيداع نفسه ← LabPassed.
    expect(await up("windows-2025", OTHER)).toBe("LabPassed");
  });

  it("lab_failure_on_main_moves_approved_to_needs_retest", async () => {
    const id = uniqueId();
    const def = defText(id);
    await passBoth(def);
    const ap = await admin(`/admin/recipes/${id}/1/transition`, {
      method: "POST", headers: JSON_WRITE, body: JSON.stringify({ to: "Approved", canaryPercent: 5, reason: "نجح المختبر", confirmId: id }),
    });
    expect(ap.status).toBe(200);
    const r = await uploadResults("windows-2025", [await labResult(def, { passed: false })]);
    expect(r.status).toBe(200);
    expect(await stateOf(id)).toEqual({ state: "NeedsRetest", canary_percent: null });
    // لا إيقاف تلقائي في KV.
    const flags = (await (await call("/v1/flags")).json()) as { suspended: { recipeIds: string[] } };
    expect(flags.suspended.recipeIds).not.toContain(id);
    // ثم نتيجة ناجحة على الصورة نفسها ← InLab ← LabPassed (آخر نتيجة لكل صورة ناجحة).
    expect((await uploadResults("windows-2025", [await labResult(def)])).status).toBe(200);
    expect((await stateOf(id))?.state).toBe("LabPassed");
  });

  it("definition_changed_same_version_409", async () => {
    const id = uniqueId();
    expect((await uploadResults("windows-2025", [await labResult(defText(id))])).status).toBe(200);
    const changed = defText(id, 1, (d) => (d["titleAr"] = "عنوان مختلف"));
    const other = uniqueId();
    const r = await uploadResults("windows-2022", [await labResult(defText(other)), await labResult(changed)]);
    expect(r.status).toBe(409);
    expect(await r.json()).toEqual({ error: "definition_changed", recipeIds: [id] });
    expect(await runsOf(id)).toBe(1);
    expect(await stateOf(other)).toBeNull(); // الرفع كله مرفوض
    // إصدار جديد بالتعريف الجديد مقبول.
    expect((await uploadResults("windows-2022", [await labResult(defText(id, 2, (d) => (d["titleAr"] = "عنوان مختلف")))])).status).toBe(200);
  });

  it("lab_body_size_limited", async () => {
    const r = await postLab("x".repeat(256 * 1024 + 1), await labToken());
    expect(r.status).toBe(413);
  });
});
