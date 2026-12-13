import { env } from "cloudflare:workers";
import { beforeAll, describe, expect, it, vi } from "vitest";
import { accessJwt, admin, call, JSON_WRITE, makeSigner, mockAccessCerts, newInstall, packText, postEvents, postTelemetry, uploadPack, validEvent } from "./helpers";

beforeAll(async () => {
  await mockAccessCerts();
});

describe("install + telemetry", () => {
  it("install_returns_token", async () => {
    const r = await call("/v1/install", { method: "POST" });
    expect(r.status).toBe(200);
    const j = (await r.json()) as { installId: string; token: string };
    expect(j.installId).toMatch(/^[0-9a-f-]{36}$/);
    expect(j.token.length).toBeGreaterThan(20);
    const row = await env.DB.prepare("SELECT install_id FROM installs WHERE install_id = ?").bind(j.installId).first();
    expect(row).not.toBeNull();
  });

  it("telemetry_accepts_valid_event", async () => {
    const { installId, token } = await newInstall();
    const r = await postEvents(token, [validEvent(installId, { recipeId: "r-fix", brickIds: ["b1"], metricKey: "boot.ms", before: 10, after: 8 })]);
    expect(r.status).toBe(204);
  });

  it("telemetry_rejects_unknown_field", async () => {
    const { installId, token } = await newInstall();
    for (const extra of [{ userName: "ali" }, { path: "C:\\Users\\x" }]) {
      const r = await postEvents(token, [validEvent(installId, extra)]);
      expect(r.status).toBe(400);
    }
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM telemetry_events WHERE install_id = ?").bind(installId).first<{ n: number }>();
    expect(n?.n).toBe(0);
  });

  it("telemetry_rejects_bad_token", async () => {
    const { installId, token } = await newInstall();
    const other = await newInstall();
    expect((await postEvents("AAAA", [validEvent(installId)])).status).toBe(401);
    expect((await postEvents(other.token, [validEvent(installId)])).status).toBe(401);
    expect((await call("/v1/telemetry", { method: "POST", body: JSON.stringify({ events: [validEvent(installId)] }) })).status).toBe(401);
    expect((await postEvents(token, [validEvent(installId)])).status).toBe(204);
  });

  it("telemetry_rate_limited", async () => {
    const { installId, token } = await newInstall();
    const batch = Array.from({ length: 50 }, () => validEvent(installId));
    expect((await postEvents(token, batch)).status).toBe(204);
    expect((await postEvents(token, [validEvent(installId)])).status).toBe(429);
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM telemetry_events WHERE install_id = ?").bind(installId).first<{ n: number }>();
    expect(n?.n).toBe(50);
  });
});

describe("admin access", () => {
  it("admin_requires_access_jwt", async () => {
    expect((await call("/admin/flags")).status).toBe(401);
    expect((await call("/admin/flags", { headers: { "Cf-Access-Jwt-Assertion": "a.b.c" } })).status).toBe(401);
    expect((await call("/admin/flags", { headers: { "Cf-Access-Jwt-Assertion": await accessJwt({}, true) } })).status).toBe(401);
    expect((await call("/admin/flags", { headers: { "Cf-Access-Jwt-Assertion": await accessJwt({ aud: ["other"] }) } })).status).toBe(401);
    expect((await call("/admin/flags", { headers: { "Cf-Access-Jwt-Assertion": await accessJwt({ exp: 1 }) } })).status).toBe(401);
    expect((await call("/admin/flags", { headers: { "Cf-Access-Jwt-Assertion": await accessJwt({ iss: "https://evil.example" }) } })).status).toBe(401);
    expect((await call("/admin/flags", { headers: { "Cf-Access-Jwt-Assertion": await accessJwt() } })).status).toBe(200);
  });
});

describe("packs", () => {
  it("pack_upload_rejects_bad_signature", async () => {
    const good = await makeSigner();
    const other = await makeSigner();
    const text = packText(1);
    // موقّعة بمفتاح غير موثوق
    expect((await uploadPack(good, text, await other.sign(text))).status).toBe(400);
    // معدّلة بايتاً واحداً بعد التوقيع
    const sig = await good.sign(text);
    expect((await uploadPack(good, text.replace('"version":1', '"version":2'), sig)).status).toBe(400);
    expect((await uploadPack(good, text, "not json")).status).toBe(400);
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM packs").first<{ n: number }>();
    expect(n?.n).toBe(0);
  });

  it("pack_upload_rejects_older_version", async () => {
    const s = await makeSigner();
    expect((await uploadPack(s, packText(5))).status).toBe(201);
    expect((await uploadPack(s, packText(5))).status).toBe(409);
    expect((await uploadPack(s, packText(4))).status).toBe(409);
    expect((await uploadPack(s, packText(6))).status).toBe(201);
  });

  it("pack_upload_activate_and_serve", async () => {
    const s = await makeSigner();
    const text = packText(20);
    expect((await uploadPack(s, text, undefined, "?activate=1")).status).toBe(201);
    const latest = (await (await call("/v1/pack/latest")).json()) as { version: number; packUrl: string; sigUrl: string };
    expect(latest.version).toBe(20);
    const p = await call(new URL(latest.packUrl).pathname);
    expect(await p.text()).toBe(text);
    const sg = await call(new URL(latest.sigUrl).pathname);
    expect(((await sg.json()) as { keyId: string }).keyId).toBe(s.keyId);
    // لا تفعيل لإصدار أقدم من النشط
    await uploadPack(s, packText(21));
    expect((await admin("/admin/packs/21/activate", { method: "POST", headers: JSON_WRITE, body: "{}" })).status).toBe(200);
    expect((await admin("/admin/packs/20/activate", { method: "POST", headers: JSON_WRITE, body: "{}" })).status).toBe(409);
    expect((await admin("/admin/packs/999/activate", { method: "POST", headers: JSON_WRITE, body: "{}" })).status).toBe(404);
    expect(((await (await call("/v1/pack/latest")).json()) as { version: number }).version).toBe(21);
  });
});

describe("flags + audit + overview", () => {
  it("flags_roundtrip_and_audit_logged", async () => {
    const r = await admin("/admin/flags", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ suspended: { brickIds: ["brick-a"], recipeIds: ["rec-x"] }, flags: { telemetry: true } }),
    });
    expect(r.status).toBe(200);
    const pub = (await (await call("/v1/flags")).json()) as { suspended: { brickIds: string[]; recipeIds: string[] }; flags: Record<string, boolean>; ttlSeconds: number; minAppVersion: string };
    expect(pub.suspended).toEqual({ brickIds: ["brick-a"], recipeIds: ["rec-x"] });
    expect(pub.flags).toEqual({ telemetry: true });
    expect(pub.ttlSeconds).toBe(60);
    expect(pub.minAppVersion).toBe("0.1.0");
    const audit = (await (await admin("/admin/audit")).json()) as { entries: { actor: string; action: string }[] };
    expect(audit.entries.some((e) => e.action === "flags.update" && e.actor === "dev@example.com")).toBe(true);
    // تعديل غير صالح يُرفض ولا يُكتب
    const bad = await admin("/admin/flags", { method: "POST", headers: JSON_WRITE, body: JSON.stringify({ evil: 1 }) });
    expect(bad.status).toBe(400);
  });

  it("overview_hides_groups_under_5", async () => {
    await env.DB.exec("DELETE FROM telemetry_events");
    const ev = (id: string, build: number) => validEvent(id, { windowsBuild: build, recipeId: "rec-o", brickIds: ["brk-o"] });
    // جهاز واحد يرسل 5 أحداث على بناء نادر: يجب ألا يظهر بناؤه أبداً (k على الأجهزة لا الأحداث).
    const lone = await newInstall();
    expect((await postEvents(lone.token, Array.from({ length: 5 }, () => ev(lone.installId, 11111)))).status).toBe(204);
    const o1 = (await (await admin("/admin/overview")).json()) as { byWindowsBuild: unknown[]; events: number | string; reportingDevices: number | string };
    expect(o1.byWindowsBuild).toEqual([]);
    expect(o1.events).toBe("<5");
    expect(o1.reportingDevices).toBe("<5");
    const b1 = await (await admin("/admin/telemetry/by-brick")).text();
    expect(b1).not.toContain("11111");
    expect((JSON.parse(b1) as { rows: unknown[] }).rows).toEqual([]);

    // 5 أجهزة على 26100 (تظهر)، و4 أجهزة على أبنية نادرة مختلفة + الجهاز الأول = «أخرى» بـ 5 أجهزة.
    for (let i = 0; i < 5; i++) {
      const d = await newInstall();
      expect((await postEvents(d.token, [ev(d.installId, 26100)])).status).toBe(204);
    }
    for (let i = 1; i <= 4; i++) {
      const d = await newInstall();
      expect((await postEvents(d.token, [ev(d.installId, 30000 + i)])).status).toBe(204);
    }
    const oText = await (await admin("/admin/overview")).text();
    for (const rare of ["11111", "30001", "30002", "30003", "30004"]) expect(oText).not.toContain(rare);
    const o = JSON.parse(oText) as { byWindowsBuild: { value: number | string; events: number; devices: number }[]; events: number | string };
    expect(o.byWindowsBuild).toEqual([
      { value: 26100, events: 5, devices: 5 },
      { value: "other", events: 9, devices: 5 },
    ]);
    expect(o.events).toBe(14);
    const bText = await (await admin("/admin/telemetry/by-brick")).text();
    for (const rare of ["11111", "30001", "30002", "30003", "30004"]) expect(bText).not.toContain(rare);
    const b = JSON.parse(bText) as { rows: { kind: string; id: string; windowsBuild: number | string; n: number; devices: number; success: number }[] };
    const big = b.rows.find((r) => r.kind === "recipe" && r.windowsBuild === 26100);
    expect(big).toMatchObject({ n: 5, devices: 5, success: 5 });
    expect(b.rows.find((r) => r.kind === "brick" && r.windowsBuild === "other")).toMatchObject({ n: 9, devices: 5 });
    expect(b.rows.every((r) => r.devices >= 5)).toBe(true);
  });
});

describe("admin CSRF", () => {
  const flagsBody = JSON.stringify({ suspended: { brickIds: [], recipeIds: [] }, flags: {} });
  const post = (headers: Record<string, string>, body: BodyInit = flagsBody, path = "/admin/flags") => admin(path, { method: "POST", headers, body });

  it("admin_write_requires_json_content_type", async () => {
    expect((await post({})).status).toBe(415);
    expect((await post({ "content-type": "text/plain" })).status).toBe(415);
    expect((await post({ "content-type": "application/x-www-form-urlencoded" })).status).toBe(415);
    // multipart مسموح فقط لرفع الحزم، لا للأعلام
    const form = new FormData();
    form.set("x", "1");
    expect((await admin("/admin/flags", { method: "POST", body: form, headers: { "Sec-Fetch-Site": "same-origin" } })).status).toBe(415);
    expect((await post({ "content-type": "application/json; charset=utf-8" })).status).toBe(200);
  });

  it("admin_write_rejects_cross_site_and_foreign_origin", async () => {
    const j = { "content-type": "application/json" };
    expect((await post({ ...j, "Sec-Fetch-Site": "cross-site" })).status).toBe(403);
    expect((await post({ ...j, "Sec-Fetch-Site": "same-site" })).status).toBe(403);
    expect((await post({ ...j, Origin: "https://evil.example" })).status).toBe(403);
    expect((await post({ ...j, Origin: "null" })).status).toBe(403);
    expect((await post({ ...j, "Sec-Fetch-Site": "same-origin", Origin: "https://evil.example" })).status).toBe(403);
    // Origin بلا ADMIN_ORIGIN مضبوط = رفض (فشل آمن)
    expect((await admin("/admin/flags", { method: "POST", headers: { ...j, Origin: "https://neurofix.test" }, body: flagsBody }, { ADMIN_ORIGIN: "" })).status).toBe(403);
    expect((await admin("/admin/packs/1/activate", { method: "POST", headers: { ...j, "Sec-Fetch-Site": "cross-site" }, body: "{}" })).status).toBe(403);
    expect((await post(JSON_WRITE)).status).toBe(200);
    // القراءة لا تتأثر
    expect((await admin("/admin/flags", { headers: { "Sec-Fetch-Site": "cross-site" } })).status).toBe(200);
  });

  it("pack_upload_multipart_requires_same_origin_proof", async () => {
    const s = await makeSigner();
    const text = packText(700);
    const keys = { TRUSTED_PUBLIC_KEYS: JSON.stringify({ [s.keyId]: s.spkiB64 }) };
    const form = async () => {
      const f = new FormData();
      f.set("pack", new Blob([text], { type: "application/json" }), "pack.json");
      f.set("sig", await s.sign(text));
      return f;
    };
    // نموذج HTML من موقع آخر: multipart بلا دليل على المصدر، أو بمصدر غريب
    expect((await admin("/admin/packs", { method: "POST", body: await form() }, keys)).status).toBe(403);
    expect((await admin("/admin/packs", { method: "POST", body: await form(), headers: { "Sec-Fetch-Site": "cross-site" } }, keys)).status).toBe(403);
    expect((await admin("/admin/packs", { method: "POST", body: await form(), headers: { Origin: "https://evil.example" } }, keys)).status).toBe(403);
    expect((await env.DB.prepare("SELECT COUNT(*) AS n FROM packs WHERE version = 700").first<{ n: number }>())?.n).toBe(0);
    // من اللوحة نفسها (Origin مطابق فقط يكفي)
    expect((await admin("/admin/packs", { method: "POST", body: await form(), headers: { Origin: "https://neurofix.test" } }, keys)).status).toBe(201);
  });
});

describe("access JWKS refresh throttle", () => {
  it("unknown_kid_forces_refetch_at_most_once_per_60s", async () => {
    const { verifyAccessJwt, resetAccessKeyCacheForTests } = await import("../src/access");
    resetAccessKeyCacheForTests();
    const fetchSpy = vi.mocked(globalThis.fetch);
    const certCalls = () => fetchSpy.mock.calls.filter(([u]) => String(u instanceof Request ? u.url : u).endsWith("/cdn-cgi/access/certs")).length;
    // توكن صالح يملأ الذاكرة (جلب واحد)
    expect(await verifyAccessJwt(await accessJwt(), "test.cloudflareaccess.com", "test-aud")).toBe("dev@example.com");
    const base = certCalls();
    const unknownKid = async () => {
      const [, p, s] = (await accessJwt()).split(".");
      const h = btoa(JSON.stringify({ alg: "RS256", kid: "nope", typ: "JWT" })).replace(/=+$/, "").replace(/\+/g, "-").replace(/\//g, "_");
      return `${h}.${p}.${s}`;
    };
    for (let i = 0; i < 10; i++) expect(await verifyAccessJwt(await unknownKid(), "test.cloudflareaccess.com", "test-aud")).toBeNull();
    expect(certCalls() - base).toBe(1);
    // بعد 60 ثانية يُسمح بجلب قسري جديد واحد
    vi.useFakeTimers({ toFake: ["Date"] });
    try {
      vi.setSystemTime(Date.now() + 61_000);
      for (let i = 0; i < 5; i++) await verifyAccessJwt(await unknownKid(), "test.cloudflareaccess.com", "test-aud");
      expect(certCalls() - base).toBe(2);
    } finally {
      vi.useRealTimers();
    }
    // التوكن الصالح ما زال يعمل
    expect(await verifyAccessJwt(await accessJwt(), "test.cloudflareaccess.com", "test-aud")).toBe("dev@example.com");
  });
});
