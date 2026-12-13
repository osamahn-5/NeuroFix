import { describe, expect, it } from "vitest";
import { confirmMessage, formatCount, formatRatio, validatePackFiles, withBrickSuspended } from "../src/logic";
import { mockApi } from "../src/mock";
import { createHttpApi } from "../src/api";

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
    expect(formatRatio(50, 200)).toBe("25%");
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
    const calls: string[] = [];
    const f = (async (url: string, init: RequestInit) => {
      calls.push(`${init.method} ${url}`);
      return new Response("{}", { status: 200 });
    }) as unknown as typeof fetch;
    const api = createHttpApi("", f);
    await api.overview();
    await api.getFlags();
    await api.listPacks();
    await api.activatePack(4);
    await api.audit();
    await api.byBrick();
    expect(calls).toEqual([
      "GET /admin/overview",
      "GET /admin/flags",
      "GET /admin/packs",
      "POST /admin/packs/4/activate",
      "GET /admin/audit",
      "GET /admin/telemetry/by-brick",
    ]);
  });
});
