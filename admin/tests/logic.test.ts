import { describe, expect, it } from "vitest";
import { confirmMessage, formatCount, formatRatio, LRI, PDI, validatePackFiles, withBrickSuspended } from "../src/logic";
import { mockApi } from "../src/mock";
import { createHttpApi } from "../src/api";
import type { FlagsState } from "../src/types";

const pack = JSON.stringify({ format: 1, version: 9, rules: [] });
const sig = JSON.stringify({ keyId: "a1b2c3d4", alg: "ES256", sig: "AAAA" });

describe("عرض العدّادات", () => {
  it("k<5 يظهر «أقل من 5»", () => {
    expect(formatCount("<5")).toBe("أقل من 5");
    expect(formatCount(3)).toBe("أقل من 5");
    expect(formatCount(1286)).toBe("1,286");
  });
  it("النسبة تُخفى تحت حد الخصوصية", () => {
    expect(formatRatio(2, 4)).toBe("—");
    expect(formatRatio("<5", 100)).toBe("—");
    expect(formatRatio(50, 200)).toBe(`${LRI}25%${PDI}`);
  });
});

describe("تأكيد الإيقاف", () => {
  it("رسالة التأكيد تسمّي اللبنة وتحذّر", () => {
    expect(confirmMessage("perf.clean_temp", "تنظيف", true)).toContain("perf.clean_temp");
    expect(confirmMessage("perf.clean_temp", "تنظيف", true)).toContain("سيتوقف");
  });
  it("الإيقاف لا يعدّل الأصل", () => {
    const s = { suspended: { brickIds: [], recipeIds: [] }, flags: {}, minAppVersion: "0.1.0", ttlSeconds: 60 };
    const n = withBrickSuspended(s, "a", true);
    expect(n.suspended.brickIds).toEqual(["a"]);
    expect(s.suspended.brickIds).toEqual([]);
  });
});

describe("رفع الحزمة", () => {
  it("يرفض بلا توقيع", () => {
    const r = validatePackFiles(pack, null);
    expect(r.ok).toBe(false);
    expect(r.error).toContain("بلا توقيع");
  });
  it("يرفض توقيعاً ناقصاً أو JSON تالفاً", () => {
    expect(validatePackFiles(pack, "{}").ok).toBe(false);
    expect(validatePackFiles("{", sig).ok).toBe(false);
  });
  it("يقبل حزمة وتوقيعاً سليمين شكلاً", () => {
    expect(validatePackFiles(pack, sig)).toMatchObject({ ok: true, version: 9, keyId: "a1b2c3d4" });
  });
  it("الوضع التجريبي يرفض إصداراً غير أحدث", async () => {
    await expect(mockApi().uploadPack(JSON.stringify({ format: 1, version: 2 }), sig)).rejects.toThrow();
  });
});

describe("غلاف العقد 2", () => {
  it("يستدعي المسارات حرفياً", async () => {
    const fake = fakeServer();
    const api = fake.api;
    await api.overview();
    await api.getFlags();
    await api.listPacks();
    await api.activatePack(4);
    await api.audit();
    await api.byBrick();
    expect(fake.calls.map((c) => `${c.method} ${c.url}`)).toEqual([
      "GET /admin/overview",
      "GET /admin/flags",
      "GET /admin/packs",
      "POST /admin/packs/4/activate",
      "GET /admin/audit",
      "GET /admin/telemetry/by-brick",
    ]);
  });
});

describe("اتجاه النسب في RTL", () => {
  it("الرقم و% معزولان بـ LRI/PDI فلا يظهر «%9»", () => {
    const r = formatRatio(9, 100);
    expect(r).toBe("\u20669%\u2069");
    expect(r.startsWith(LRI) && r.endsWith(PDI)).toBe(true);
    // مدمجاً في جملة عربية يبقى معزولاً
    expect(`نسبة التحسّن ${r}`).toContain(`${LRI}9%${PDI}`);
  });
});

/** سيرفر وهمي يعيد الأشكال كما في server/src/index.ts حرفياً. */
function fakeServer() {
  const calls: { method: string; url: string; body?: BodyInit | null; headers?: HeadersInit }[] = [];
  const wire: Record<string, unknown> = {
    "GET /admin/overview": {
      k: 5,
      installs: 120,
      events: 80,
      reportingDevices: "<5",
      byWindowsBuild: [{ value: 26100, events: 50, devices: 7 }, { value: "other", events: 9, devices: 5 }],
      byAppVersion: [],
      byPackVersion: [],
      byOutcome: [{ value: "improved", events: 60, devices: 6 }, { value: "rolled_back", events: "<5", devices: "<5" }],
    },
    "GET /admin/flags": { suspended: { brickIds: ["perf.clean_temp"], recipeIds: [] }, flags: { telemetry: true }, minAppVersion: "0.1.0" },
    "POST /admin/flags": { suspended: { brickIds: [], recipeIds: [] }, flags: {}, minAppVersion: "0.1.0" },
    "GET /admin/packs": { packs: [{ version: 4, created_at: "2026-12-13T00:00:00Z", key_id: "a1b2c3d4", active: 1 }, { version: 3, created_at: "2026-12-12T00:00:00Z", key_id: "a1b2c3d4", active: 0 }] },
    "POST /admin/packs": { version: 5, keyId: "a1b2c3d4", active: false },
    "POST /admin/packs/4/activate": { version: 4, active: true },
    "GET /admin/audit": { entries: [{ id: 1, at: "2026-12-13T00:00:00Z", actor: "dev@example.com", action: "pack.upload", details: { version: 5, keyId: "a1b2c3d4" } }] },
    "GET /admin/telemetry/by-brick": {
      k: 5,
      rows: [
        { kind: "brick", id: "perf.clean_temp", windowsBuild: 26100, n: 10, success: 9, rolledBack: 1 },
        { kind: "brick", id: "perf.clean_temp", windowsBuild: "other", n: 6, devices: 5, success: 3, rolledBack: 0 },
      ],
    },
  };
  const f = (async (url: string, init: RequestInit) => {
    const key = `${init.method} ${url}`;
    calls.push({ method: init.method ?? "GET", url, body: init.body, headers: init.headers });
    if (!(key in wire)) return new Response("not found", { status: 404 });
    return Response.json(wire[key], { status: key === "POST /admin/packs" ? 201 : 200 });
  }) as unknown as typeof fetch;
  return { calls, api: createHttpApi("", f) };
}

describe("مطابقة ردود السيرفر", () => {
  it("يحوّل أشكال السيرفر إلى نماذج العرض", async () => {
    const { api } = fakeServer();
    const o = await api.overview();
    expect(o.installs).toBe(120);
    expect(o.reportingDevices).toBe("<5");
    expect(o.outcomes.improved).toBe(60);
    expect(o.outcomes.rolled_back).toBe("<5");
    expect(o.outcomes.worse).toBe(0);
    // مجموعة «other» (أبنية بأقل من 5 أجهزة مدموجة) تُعرض «أخرى» بلا قيمتها الأصلية.
    expect(o.windowsBuilds).toEqual([{ build: "26100", devices: 7 }, { build: "أخرى", devices: 5 }]);
    expect(await api.listPacks()).toEqual([
      { version: 4, createdAt: "2026-12-13T00:00:00Z", keyId: "a1b2c3d4", active: true },
      { version: 3, createdAt: "2026-12-12T00:00:00Z", keyId: "a1b2c3d4", active: false },
    ]);
    const flags = await api.getFlags();
    expect(flags.ttlSeconds).toBe(60);
    expect(flags.suspended.brickIds).toEqual(["perf.clean_temp"]);
    const rows = await api.byBrick();
    expect(rows[0]).toEqual({ id: "perf.clean_temp", kind: "brick", windowsBuild: "26100", n: 10, improved: 9, rolledBack: 1 });
    expect(rows[1]).toMatchObject({ windowsBuild: "أخرى", n: 6, improved: 3, rolledBack: 0 });
    expect(formatRatio(rows[0]!.improved, rows[0]!.n)).toBe(`${LRI}90%${PDI}`);
    const audit = await api.audit();
    expect(audit[0]!.detail).toContain("a1b2c3d4");
  });

  it("تعديل الأعلام يرسل الحقول الثلاثة فقط (السيرفر يرفض ttlSeconds)", async () => {
    const { api, calls } = fakeServer();
    const s: FlagsState = { suspended: { brickIds: [], recipeIds: [] }, flags: {}, minAppVersion: "0.1.0", ttlSeconds: 60 };
    await api.setFlags(s);
    const body = JSON.parse(String(calls[0]!.body)) as Record<string, unknown>;
    expect(Object.keys(body).sort()).toEqual(["flags", "minAppVersion", "suspended"]);
  });

  it("الرفع يستخدم حقلي pack و sig كما يقرؤهما السيرفر", async () => {
    const { api, calls } = fakeServer();
    const r = await api.uploadPack(pack, sig);
    expect(r).toEqual({ version: 5, keyId: "a1b2c3d4", active: false });
    const form = calls[0]!.body as FormData;
    expect(form.has("pack")).toBe(true);
    expect(form.has("sig")).toBe(true);
    expect(await (form.get("pack") as Blob).text()).toBe(pack);
    expect(await (form.get("sig") as Blob).text()).toBe(sig);
  });

  it("التفعيل يرسل JSON (السيرفر يرفض الكتابة بلا application/json — حماية CSRF)", async () => {
    const { api, calls } = fakeServer();
    await api.activatePack(4);
    expect(calls[0]!.url).toBe("/admin/packs/4/activate");
    expect(new Headers(calls[0]!.headers).get("Content-Type")).toBe("application/json");
    expect(calls[0]!.body).toBe("{}");
  });
});
