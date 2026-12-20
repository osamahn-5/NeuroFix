import { env } from "cloudflare:workers";
import { vi } from "vitest";
import app from "../src/index";
import { keyIdOfSpki } from "../src/crypto";
import { toBase64 } from "../src/bytes";
import type { Env } from "../src/env";

const enc = new TextEncoder();
export const b64u = (b: Uint8Array | string) =>
  toBase64(typeof b === "string" ? enc.encode(b) : b).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");

export interface Signer {
  keyId: string;
  spkiB64: string;
  sign(packText: string): Promise<string>; // pack.sig JSON
}

/** مفتاح ECDSA P-256 يُولَّد أثناء الاختبار فقط. */
export async function makeSigner(): Promise<Signer> {
  const kp = (await crypto.subtle.generateKey({ name: "ECDSA", namedCurve: "P-256" }, true, ["sign", "verify"])) as CryptoKeyPair;
  const spki = new Uint8Array((await crypto.subtle.exportKey("spki", kp.publicKey)) as ArrayBuffer);
  const keyId = await keyIdOfSpki(spki);
  return {
    keyId,
    spkiB64: toBase64(spki),
    async sign(packText) {
      const sig = new Uint8Array(await crypto.subtle.sign({ name: "ECDSA", hash: "SHA-256" }, kp.privateKey, enc.encode(packText)));
      return JSON.stringify({ keyId, alg: "ES256", sig: toBase64(sig) });
    },
  };
}

export const TEAM = "test.cloudflareaccess.com";
export const AUD = "test-aud";

let rsa: CryptoKeyPair | undefined;
async function rsaPair(): Promise<CryptoKeyPair> {
  rsa ??= (await crypto.subtle.generateKey(
    { name: "RSASSA-PKCS1-v1_5", modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: "SHA-256" },
    true,
    ["sign", "verify"],
  )) as CryptoKeyPair;
  return rsa;
}

/** مسارات fetch الوهمية: عنوان ← استجابة. كل الجلب الآخر يمر للحقيقي. */
const fetchRoutes = new Map<string, () => Response>();
let fetchMocked = false;
export function mockFetchRoute(url: string, respond: () => Response): void {
  fetchRoutes.set(url, respond);
  if (fetchMocked) return;
  fetchMocked = true;
  const real = globalThis.fetch;
  vi.spyOn(globalThis, "fetch").mockImplementation(async (input, init) => {
    const u = typeof input === "string" ? input : input instanceof URL ? input.href : (input as Request).url;
    const r = fetchRoutes.get(u);
    return r ? r() : real(input, init);
  });
}

/** يجعل جلب شهادات Access يعيد مفتاحنا العام. */
export async function mockAccessCerts(): Promise<void> {
  const pair = await rsaPair();
  const pub = (await crypto.subtle.exportKey("jwk", pair.publicKey)) as JsonWebKey;
  const jwk = { ...pub, kid: "k1", alg: "RS256", use: "sig" };
  mockFetchRoute(`https://${TEAM}/cdn-cgi/access/certs`, () => Response.json({ keys: [jwk] }));
}

export async function accessJwt(over: Record<string, unknown> = {}, wrongKey = false): Promise<string> {
  const header = b64u(JSON.stringify({ alg: "RS256", kid: "k1", typ: "JWT" }));
  const payload = b64u(
    JSON.stringify({
      aud: [AUD],
      iss: `https://${TEAM}`,
      email: "dev@example.com",
      exp: Math.floor(Date.now() / 1000) + 600,
      ...over,
    }),
  );
  const key = wrongKey
    ? ((await crypto.subtle.generateKey(
        { name: "RSASSA-PKCS1-v1_5", modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: "SHA-256" },
        false,
        ["sign"],
      )) as CryptoKeyPair).privateKey
    : (await rsaPair()).privateKey;
  const sig = new Uint8Array(await crypto.subtle.sign("RSASSA-PKCS1-v1_5", key, enc.encode(`${header}.${payload}`)));
  return `${header}.${payload}.${b64u(sig)}`;
}

export function call(path: string, init: RequestInit = {}, envOver: Partial<Env> = {}): Promise<Response> {
  const e = { ...env, ...envOver } as Env;
  return Promise.resolve(app.fetch(new Request(`https://neurofix.test${path}`, init), e));
}

export async function admin(path: string, init: RequestInit = {}, envOver: Partial<Env> = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  headers.set("Cf-Access-Jwt-Assertion", await accessJwt());
  return call(path, { ...init, headers }, envOver);
}

/** كتابة من اللوحة كما يرسلها المتصفح: JSON + نفس المصدر. */
export const JSON_WRITE = { "content-type": "application/json", "Sec-Fetch-Site": "same-origin", Origin: "https://neurofix.test" } as const;

let ipSeq = 0;
/** كل تسجيل من عنوان اختبار مختلف كي لا يصطدم بحدّ /v1/install (له اختباره الخاص). */
export async function newInstall(): Promise<{ installId: string; token: string }> {
  const ip = `198.51.100.${(ipSeq++ % 250) + 1}`;
  return (await (await call("/v1/install", { method: "POST", headers: { "CF-Connecting-IP": ip } })).json()) as { installId: string; token: string };
}

export function validEvent(installId: string, over: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    installId,
    appVersion: "0.1.0",
    packVersion: 1,
    windowsBuild: 26100,
    arch: "x64",
    hardwareClass: "laptop",
    outcome: "improved",
    at: new Date().toISOString().slice(0, 10),
    ...over,
  };
}

/** الشكل الذي يرسله العميل (NeuroFix.Cloud): {"events":[...]}. */
export function postEvents(token: string, events: unknown[]): Promise<Response> {
  return postTelemetry(token, { events });
}

/** يرسل الجسم كما هو (لاختبار الأشكال المرفوضة). */
export function postTelemetry(token: string, body: unknown): Promise<Response> {
  return call("/v1/telemetry", { method: "POST", headers: { "X-Install-Token": token, "content-type": "application/json" }, body: JSON.stringify(body) });
}

export function packText(version: number, extra: Record<string, unknown> = {}): string {
  return JSON.stringify({ format: 1, version, createdAt: "2026-12-13T00:00:00Z", minAppVersion: "0.1.0", rules: [], recipes: [], suspended: { brickIds: [], recipeIds: [] }, notes: "", ...extra });
}

export async function uploadPack(signer: Signer, text: string, sig?: string, query = ""): Promise<Response> {
  const form = new FormData();
  form.set("pack", new Blob([text], { type: "application/json" }), "pack.json");
  form.set("sig", sig ?? (await signer.sign(text)));
  // multipart يتطلب دليلاً على المصدر نفسه (حماية CSRF)، كما يرسله المتصفح من اللوحة.
  return admin(`/admin/packs${query}`, { method: "POST", body: form, headers: { "Sec-Fetch-Site": "same-origin" } }, { TRUSTED_PUBLIC_KEYS: JSON.stringify({ [signer.keyId]: signer.spkiB64 }) });
}
