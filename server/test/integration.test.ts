// اختبارات التكامل (Task F): شكل القياس المشترك مع العميل، حدّ /v1/install، والعقد 1 لـ pack.sig.
import { env } from "cloudflare:workers";
import { beforeAll, describe, expect, it } from "vitest";
import packFixture from "../../tests/fixtures/pack-contract/pack.json?raw";
import sigFixture from "../../tests/fixtures/pack-contract/pack.sig?raw";
import spkiFixture from "../../tests/fixtures/pack-contract/public.spki.b64?raw";
import { verifyPackSignature } from "../src/crypto";
import { INSTALLS_PER_WINDOW } from "../src/ratelimit";
import { call, makeSigner, mockAccessCerts, newInstall, packText, postEvents, postTelemetry, uploadPack, validEvent } from "./helpers";

const enc = new TextEncoder();

beforeAll(async () => {
  await mockAccessCerts();
});

describe("telemetry body shape (client ↔ server)", () => {
  it("telemetry_accepts_client_batch_shape", async () => {
    const { installId, token } = await newInstall();
    // مثل ما يكتبه TelemetryEvent.WriteJson في NeuroFix.Cloud: بصمة بـ «+»، إصدار من 4 أجزاء.
    const ev = validEvent(installId, {
      appVersion: "0.1.0.0",
      problemSignature: "perf.disk_full+perf.temp_large",
      brickIds: ["perf.clean_temp"],
      metricKey: "disk.free_mb",
      before: 1024.5,
      after: 2048,
      outcome: "improved",
    });
    expect((await postEvents(token, [ev, ev])).status).toBe(204);
  });

  it("telemetry_rejects_any_other_body_shape", async () => {
    const { installId, token } = await newInstall();
    const ev = validEvent(installId);
    expect((await postTelemetry(token, ev)).status).toBe(400); // حدث مفرد
    expect((await postTelemetry(token, [ev])).status).toBe(400); // مصفوفة عارية
    expect((await postTelemetry(token, { events: [ev], userName: "ali" })).status).toBe(400); // مفتاح علوي إضافي
    expect((await postTelemetry(token, { events: [] })).status).toBe(400);
    expect((await postTelemetry(token, { events: ev })).status).toBe(400);
    expect((await postEvents(token, Array.from({ length: 51 }, () => ev))).status).toBe(400); // فوق الحد
    // حدث واحد فاسد يرفض الدفعة كلها ولا يُكتب شيء
    expect((await postEvents(token, [ev, { ...ev, machineName: "PC-1" }])).status).toBe(400);
    const n = await env.DB.prepare("SELECT COUNT(*) AS n FROM telemetry_events WHERE install_id = ?").bind(installId).first<{ n: number }>();
    expect(n?.n).toBe(0);
  });

  it("telemetry_daily_limit_counts_events_not_requests", async () => {
    const { installId, token } = await newInstall();
    const ev = validEvent(installId);
    expect((await postEvents(token, Array.from({ length: 30 }, () => ev))).status).toBe(204);
    expect((await postEvents(token, Array.from({ length: 21 }, () => ev))).status).toBe(429); // 51 > 50
    expect((await postEvents(token, Array.from({ length: 20 }, () => ev))).status).toBe(204); // = 50
    expect((await postEvents(token, [ev])).status).toBe(429);
  });
});

describe("install rate limit", () => {
  it("install_rate_limited_per_ip_hash", async () => {
    const post = (ip: string) => call("/v1/install", { method: "POST", headers: { "CF-Connecting-IP": ip } });
    for (let i = 0; i < INSTALLS_PER_WINDOW; i++) expect((await post("203.0.113.7")).status).toBe(200);
    expect((await post("203.0.113.7")).status).toBe(429);
    expect((await post("203.0.113.8")).status).toBe(200); // عنوان آخر غير متأثر
    // لا يُخزَّن العنوان الخام في أي مفتاح أو قيمة.
    const { keys } = await env.RATE.list();
    expect(keys.length).toBeGreaterThan(0);
    for (const k of keys) {
      expect(k.name).not.toContain("203.0.113");
      expect(k.name).toMatch(/^rl:install:\d+:[0-9a-f]{32}$/);
      expect(await env.RATE.get(k.name)).toMatch(/^\d+$/);
    }
  });
});

describe("pack.sig contract 1", () => {
  const SIG_SHAPE = /^\{"keyId":"[0-9a-f]{8}","alg":"ES256","sig":"[A-Za-z0-9+/]{86}=="\}$/;

  it("test_signer_output_matches_contract_1_exactly", async () => {
    const s = await makeSigner();
    expect(s.keyId).toMatch(/^[0-9a-f]{8}$/);
    expect(await s.sign(packText(1))).toMatch(SIG_SHAPE);
  });

  it("shared_fixture_verifies_on_server", async () => {
    // نفس الملفات يتحقق منها PackVerifier في NeuroFix.Core.Tests (ContractFixtureTests).
    expect(sigFixture).toMatch(SIG_SHAPE);
    const keyId = (JSON.parse(sigFixture) as { keyId: string }).keyId;
    const trusted = JSON.stringify({ [keyId]: spkiFixture.trim() });
    expect(await verifyPackSignature(enc.encode(packFixture), sigFixture, trusted)).toEqual({ ok: true, keyId });
    // بايت واحد مختلف (مثلاً تحويل أسطر) = رفض
    expect((await verifyPackSignature(enc.encode(packFixture.replace(/\n/g, "\r\n")), sigFixture, trusted)).ok).toBe(false);
  });

  it("pack_upload_requires_exact_sig_shape_and_lowercase_keyid", async () => {
    // سبب التذبذب السابق: keyId عشوائي من 8 خانات hex؛ إن خرجت كلها أرقاماً (احتمال ≈ 2.3%)
    // صار toUpperCase() مطابقاً للأصل فقُبل «المتغيّر» بـ 201 بدل 400. نضمن حرفاً واحداً على الأقل.
    let s = await makeSigner();
    while (!/[a-f]/.test(s.keyId)) s = await makeSigner();
    expect(s.keyId.toUpperCase()).not.toBe(s.keyId);
    const text = packText(300);
    const good = JSON.parse(await s.sign(text)) as { keyId: string; alg: string; sig: string };
    const variants = [
      JSON.stringify({ keyId: good.keyId.toUpperCase(), alg: good.alg, sig: good.sig }), // keyId كبيرة
      JSON.stringify({ alg: good.alg, keyId: good.keyId, sig: good.sig }), // ترتيب مختلف
      JSON.stringify({ ...good, extra: 1 }), // حقل إضافي
      JSON.stringify({ keyId: good.keyId.slice(0, 7), alg: good.alg, sig: good.sig }), // ليست 8 hex
    ];
    for (const v of variants) expect((await uploadPack(s, text, v)).status).toBe(400);
    expect((await uploadPack(s, text, JSON.stringify(good))).status).toBe(201);
  });
});
