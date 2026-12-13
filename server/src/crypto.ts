import { fromBase64, toBase64, toHex } from "./bytes";

const enc = new TextEncoder();

async function hmacKey(secret: string, usage: "sign" | "verify"): Promise<CryptoKey> {
  return crypto.subtle.importKey("raw", enc.encode(secret), { name: "HMAC", hash: "SHA-256" }, false, [usage]);
}

/** token = Base64( HMAC-SHA256(installId) ) */
export async function makeInstallToken(secret: string, installId: string): Promise<string> {
  const sig = await crypto.subtle.sign("HMAC", await hmacKey(secret, "sign"), enc.encode(installId));
  return toBase64(new Uint8Array(sig));
}

/** تحقق بزمن ثابت عبر crypto.subtle.verify. */
export async function verifyInstallToken(secret: string, installId: string, token: string): Promise<boolean> {
  const raw = fromBase64(token);
  if (!raw) return false;
  return crypto.subtle.verify("HMAC", await hmacKey(secret, "verify"), raw, enc.encode(installId));
}

/** keyId = أول 8 hex من SHA-256 للمفتاح العام بصيغة SPKI DER. */
export async function keyIdOfSpki(spki: Uint8Array): Promise<string> {
  const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", spki));
  return toHex(digest).slice(0, 8);
}

export interface PackSig {
  keyId: string;
  alg: "ES256";
  sig: string;
}

/** keyId: أول 8 حروف hex صغيرة من SHA-256 للمفتاح العام (SPKI DER). */
export const KEY_ID = /^[0-9a-f]{8}$/;
const SIG_FIELDS = "keyId,alg,sig";

export type SigResult = { ok: true; keyId: string } | { ok: false; reason: string };

/**
 * يتحقق من توقيع حزمة: ECDSA P-256 / SHA-256 على بايتات pack.json كما هي،
 * التوقيع IEEE P1363 (64 بايت) مخزّن Base64 داخل JSON.
 * trustedKeysJson: { "<keyId>": "<base64 SPKI>" } — يُتحقق أن keyId يطابق المفتاح فعلاً.
 */
export async function verifyPackSignature(
  packBytes: Uint8Array,
  sigJson: string,
  trustedKeysJson: string,
): Promise<SigResult> {
  let sig: Partial<PackSig>;
  try {
    sig = JSON.parse(sigJson) as Partial<PackSig>;
  } catch {
    return { ok: false, reason: "pack.sig ليس JSON صالحاً" };
  }
  if (sig === null || typeof sig !== "object" || Array.isArray(sig)) return { ok: false, reason: "pack.sig غير صالح" };
  // العقد 1 حرفياً: المفاتيح keyId ثم alg ثم sig فقط، وkeyId = 8 hex صغيرة.
  if (Object.keys(sig).join(",") !== SIG_FIELDS) return { ok: false, reason: "حقول pack.sig يجب أن تكون keyId, alg, sig بالترتيب" };
  if (sig.alg !== "ES256" || typeof sig.keyId !== "string" || !KEY_ID.test(sig.keyId) || typeof sig.sig !== "string") {
    return { ok: false, reason: "صيغة pack.sig غير صالحة" };
  }
  let trusted: Record<string, unknown>;
  try {
    trusted = JSON.parse(trustedKeysJson) as Record<string, unknown>;
  } catch {
    return { ok: false, reason: "إعداد المفاتيح الموثوقة معطوب" };
  }
  const spkiB64 = Object.hasOwn(trusted, sig.keyId) ? trusted[sig.keyId] : undefined;
  if (typeof spkiB64 !== "string") return { ok: false, reason: "مفتاح التوقيع غير موثوق" };
  const spki = fromBase64(spkiB64);
  const raw = fromBase64(sig.sig);
  if (!spki || !raw || raw.length !== 64) return { ok: false, reason: "التوقيع غير صالح" };
  if ((await keyIdOfSpki(spki)) !== sig.keyId) return { ok: false, reason: "keyId لا يطابق المفتاح" };
  try {
    const key = await crypto.subtle.importKey("spki", spki, { name: "ECDSA", namedCurve: "P-256" }, false, ["verify"]);
    const ok = await crypto.subtle.verify({ name: "ECDSA", hash: "SHA-256" }, key, raw, packBytes);
    return ok ? { ok: true, keyId: sig.keyId } : { ok: false, reason: "التوقيع لا يطابق الحزمة" };
  } catch {
    return { ok: false, reason: "تعذّر التحقق من التوقيع" };
  }
}
