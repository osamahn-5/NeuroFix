// التحقق من رمز GitHub Actions OIDC لرفع نتائج المختبر (العقد 3). لا أسرار: الهوية من توقيع GitHub فقط.
import { fromBase64Url } from "./bytes";
import type { Env } from "./env";

export const GITHUB_OIDC_ISSUER = "https://token.actions.githubusercontent.com";
export const GITHUB_JWKS_URL = `${GITHUB_OIDC_ISSUER}/.well-known/jwks`;
const ALLOWED_EVENTS = new Set(["push", "workflow_dispatch", "schedule"]);
/** سماح انحراف الساعة لـ exp/nbf/iat. */
const SKEW_S = 60;

interface Jwk extends JsonWebKey {
  kid?: string;
}

// ذاكرة مؤقتة لمفاتيح GitHub فقط (ليست حالة طلب) — نفس نمط access.ts.
let cache: { keys: Jwk[]; at: number } | null = null;
const TTL_MS = 60 * 60 * 1000;
export const FORCED_REFRESH_MIN_MS = 60 * 1000;
let lastForcedAt = -Infinity;

/** للاختبارات فقط. */
export function resetLabKeyCacheForTests(): void {
  cache = null;
  lastForcedAt = -Infinity;
}

async function loadKeys(force: boolean): Promise<Jwk[]> {
  if (force) {
    // kid مجهول: جلب قسري مرة واحدة كحد أقصى كل دقيقة، كي لا يتحول كل رمز مزوّر إلى جلب خارجي.
    if (cache && Date.now() - lastForcedAt < FORCED_REFRESH_MIN_MS) return cache.keys;
    lastForcedAt = Date.now();
  }
  if (!force && cache && Date.now() - cache.at < TTL_MS) return cache.keys;
  const res = await fetch(GITHUB_JWKS_URL);
  if (!res.ok) throw new Error(`jwks ${res.status}`);
  const body = (await res.json()) as { keys?: unknown };
  const keys = Array.isArray(body.keys) ? (body.keys as Jwk[]).filter((k) => k && k.kty === "RSA" && typeof k.kid === "string") : [];
  cache = { keys, at: Date.now() };
  return keys;
}

const dec = new TextDecoder();
function parseJson(bytes: Uint8Array | null): Record<string, unknown> | null {
  if (!bytes) return null;
  try {
    const v = JSON.parse(dec.decode(bytes)) as unknown;
    return v !== null && typeof v === "object" && !Array.isArray(v) ? (v as Record<string, unknown>) : null;
  } catch {
    return null;
  }
}

export interface LabIdentity {
  /** ادعاء sha: الإيداع الذي شُغّل عليه سير العمل. */
  sha: string;
  jti: string;
  /** الفاعل في السجل: lab:<run_id>/<run_attempt> */
  actor: string;
  runRef: string;
}

const str = (v: unknown, re: RegExp): v is string => typeof v === "string" && re.test(v);

/** يعيد الهوية أو null. أي شك = رفض (fail closed)، بما فيه متغيرات غير مضبوطة. */
export async function verifyLabOidc(token: string, env: Env): Promise<LabIdentity | null> {
  const repoId = (env.LAB_REPOSITORY_ID ?? "").trim();
  const aud = (env.LAB_OIDC_AUDIENCE ?? "").trim();
  const repo = (env.LAB_REPOSITORY ?? "").trim();
  const wfRef = (env.LAB_WORKFLOW_REF ?? "").trim();
  if (!/^[1-9]\d{0,19}$/.test(repoId) || !aud || !repo || !wfRef) return null;
  try {
    if (token.length > 8192) return null;
    const parts = token.split(".");
    if (parts.length !== 3) return null;
    const [h, p, s] = parts as [string, string, string];
    const header = parseJson(fromBase64Url(h));
    const payload = parseJson(fromBase64Url(p));
    const sig = fromBase64Url(s);
    if (!header || !payload || !sig || sig.length === 0) return null;
    // RS256 فقط: لا none ولا HS256 ولا غيره.
    if (header["alg"] !== "RS256" || typeof header["kid"] !== "string") return null;

    const kid = header["kid"];
    let jwk = (await loadKeys(false)).find((k) => k.kid === kid);
    if (!jwk) jwk = (await loadKeys(true)).find((k) => k.kid === kid);
    if (!jwk) return null;
    const { kid: _k, alg: _a, use: _u, key_ops: _o, x5c: _x, x5t: _t, ...bare } = jwk as Jwk & { x5c?: unknown; x5t?: unknown };
    const key = await crypto.subtle.importKey("jwk", { ...bare, ext: true }, { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" }, false, ["verify"]);
    const ok = await crypto.subtle.verify("RSASSA-PKCS1-v1_5", key, sig, new TextEncoder().encode(`${h}.${p}`));
    if (!ok) return null;

    const now = Math.floor(Date.now() / 1000);
    const exp = payload["exp"];
    const iat = payload["iat"];
    const nbf = payload["nbf"];
    if (typeof exp !== "number" || exp + SKEW_S <= now) return null;
    if (typeof iat !== "number" || iat - SKEW_S > now) return null;
    if (nbf !== undefined && (typeof nbf !== "number" || nbf - SKEW_S > now)) return null;
    if (payload["iss"] !== GITHUB_OIDC_ISSUER) return null;
    const a = payload["aud"];
    if (!(a === aud || (Array.isArray(a) && a.length === 1 && a[0] === aud))) return null;
    if (String(payload["repository_id"] ?? "") !== repoId) return null;
    if (payload["repository"] !== repo) return null;
    if (payload["workflow_ref"] !== wfRef) return null;
    if (payload["ref"] !== "refs/heads/main") return null;
    if (typeof payload["event_name"] !== "string" || !ALLOWED_EVENTS.has(payload["event_name"])) return null;
    if (payload["runner_environment"] !== "github-hosted") return null;
    const jti = payload["jti"];
    const sha = payload["sha"];
    const runId = payload["run_id"];
    const attempt = payload["run_attempt"];
    if (!str(jti, /^[A-Za-z0-9_-][A-Za-z0-9_.:-]{0,127}$/)) return null;
    if (!str(sha, /^[0-9a-f]{40}$/)) return null;
    if (!str(runId, /^\d{1,20}$/) || !str(attempt, /^\d{1,5}$/)) return null;
    const runRef = `${runId}/${attempt}`;
    return { sha, jti, runRef, actor: `lab:${runRef}` };
  } catch {
    return null;
  }
}
