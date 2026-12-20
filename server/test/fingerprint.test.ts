// م3 Task F: بصمة الوصفة متطابقة بين C# (المختبر) والسيرفر.
// المتجه المشترك: tests/fixtures/recipe-fingerprint/ — نفس الملف ونفس البصمة يتحقق منهما
// NeuroFix.Lab.Tests (RecipeFingerprintTests). البصمة = SHA-256 على بايتات الملف كما هي (بلا BOM، وأسطر LF).
import { env } from "cloudflare:workers";
import { beforeAll, describe, expect, it } from "vitest";
import fixture from "../../tests/fixtures/recipe-fingerprint/recipe.perf.power_plan_balanced.json?raw";
import expectedRaw from "../../tests/fixtures/recipe-fingerprint/expected.sha256?raw";
import { mockAccessCerts } from "./helpers";
import { labResult, mockGithubJwks, sha256Hex, uploadResults } from "./lab-helpers";

const EXPECTED = expectedRaw.trim();

beforeAll(async () => {
  await mockAccessCerts();
  await mockGithubJwks();
});

/** مثل System.Text.Json الافتراضي: كل ما خارج ASCII يُهرَّب \uXXXX (والسيرفر يعيده نصاً مطابقاً). */
function asciiEscaped(text: string): string {
  return JSON.stringify(text).replace(/[\u007f-\uffff]/g, (c) => "\\u" + c.charCodeAt(0).toString(16).padStart(4, "0"));
}

describe("recipe fingerprint (C# ↔ server)", () => {
  it("shared_vector_matches_known_sha256", async () => {
    expect(EXPECTED).toMatch(/^[0-9a-f]{64}$/);
    expect(fixture.charCodeAt(0)).not.toBe(0xfeff); // لا BOM
    expect(fixture).not.toContain("\r"); // .gitattributes: -text
    expect(await sha256Hex(fixture)).toBe(EXPECTED);
  });

  it("definition_survives_json_escaping_byte_identical", async () => {
    const decoded = JSON.parse(asciiEscaped(fixture)) as string;
    expect(decoded).toBe(fixture);
    expect(await sha256Hex(decoded)).toBe(EXPECTED);
  });

  it("server_stores_the_same_fingerprint_the_lab_computed", async () => {
    const result = await labResult(fixture);
    expect(result["definitionSha256"]).toBe(EXPECTED);
    const r = await uploadResults("windows-2025", [{ ...result, definitionSha256: EXPECTED }]);
    expect(r.status).toBe(200);
    const row = await env.DB.prepare("SELECT definition_sha256, definition_json FROM recipes WHERE recipe_id = ? AND version = 1")
      .bind("recipe.perf.power_plan_balanced")
      .first<{ definition_sha256: string; definition_json: string }>();
    expect(row?.definition_sha256).toBe(EXPECTED);
    expect(await sha256Hex(row?.definition_json ?? "")).toBe(EXPECTED);

    // بايت واحد مختلف (مثل تحويل الأسطر إلى CRLF) = بصمة مختلفة = 400.
    const crlf = fixture.replace(/\n/g, "\r\n");
    const bad = await uploadResults("windows-2025", [{ ...(await labResult(crlf)), definitionSha256: EXPECTED }]);
    expect(bad.status).toBe(400);
  });
});
