import { fromBase64Url } from "./bytes";

interface Jwk extends JsonWebKey {
  kid?: string;
}
interface Cache {
  domain: string;
  keys: Jwk[];
  at: number;
}

// ذاكرة مؤقتة لشهادات Access فقط (ليست حالة طلب).
let cache: Cache | null = null;
const TTL_MS = 60 * 60 * 1000;
/** أقل فاصل بين إعادتي جلب قسريتين (kid غير معروف) — يمنع تحويل كل طلب مزوّر إلى جلب خارجي. */
export const FORCED_REFRESH_MIN_MS = 60 * 1000;
let lastForcedAt = -Infinity;

/** للاختبارات فقط: يمسح الذاكرة المؤقتة وعدّاد الجلب القسري. */
export function resetAccessKeyCacheForTests(): void {
  cache = null;
  lastForcedAt = -Infinity;
}
const dec = new TextDecoder();

async function loadKeys(domain: string, force: boolean): Promise<Jwk[]> {
  if (force) {
    // جلب قسري مرة واحدة كحد أقصى كل 60 ثانية؛ غير ذلك نكتفي بالذاكرة الحالية.
    if (Date.now() - lastForcedAt < FORCED_REFRESH_MIN_MS && cache && cache.domain === domain) return cache.keys;
    lastForcedAt = Date.now();
  }
  if (!force && cache && cache.domain === domain && Date.now() - cache.at < TTL_MS) return cache.keys;
  const res = await fetch(`https://${domain}/cdn-cgi/access/certs`);
  if (!res.ok) throw new Error(`certs ${res.status}`);
  const body = (await res.json()) as { keys?: Jwk[] };
  const keys = Array.isArray(body.keys) ? body.keys : [];
  cache = { domain, keys, at: Date.now() };
  return keys;
}

function parseJson(bytes: Uint8Array | null): Record<string, unknown> | null {
  if (!bytes) return null;
  try {
    const v = JSON.parse(dec.decode(bytes)) as unknown;
    return v !== null && typeof v === "object" && !Array.isArray(v) ? (v as Record<string, unknown>) : null;
  } catch {
    return null;
  }
}

/** يتحقق من JWT لـ Cloudflare Access (RS256, aud, iss, exp). يعيد البريد أو null. */
export async function verifyAccessJwt(token: string, domain: string, aud: string): Promise<string | null> {
  try {
    const parts = token.split(".");
    if (parts.length !== 3) return null;
    const [h, p, s] = parts as [string, string, string];
    const header = parseJson(fromBase64Url(h));
    const payload = parseJson(fromBase64Url(p));
    const sig = fromBase64Url(s);
    if (!header || !payload || !sig) return null;
    if (header["alg"] !== "RS256" || typeof header["kid"] !== "string") return null;

    let jwk = (await loadKeys(domain, false)).find((k) => k.kid === header["kid"]);
    if (!jwk) jwk = (await loadKeys(domain, true)).find((k) => k.kid === header["kid"]);
    if (!jwk) return null;

    const key = await crypto.subtle.importKey(
      "jwk",
      jwk,
      { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" },
      false,
      ["verify"],
    );
    const ok = await crypto.subtle.verify(
      "RSASSA-PKCS1-v1_5",
      key,
      sig,
      new TextEncoder().encode(`${h}.${p}`),
    );
    if (!ok) return null;

    const now = Math.floor(Date.now() / 1000);
    const exp = payload["exp"];
    if (typeof exp !== "number" || exp <= now) return null;
    const nbf = payload["nbf"];
    if (typeof nbf === "number" && nbf > now + 30) return null;
    if (payload["iss"] !== `https://${domain}`) return null;
    const a = payload["aud"];
    if (!(a === aud || (Array.isArray(a) && a.includes(aud)))) return null;
    const email = payload["email"];
    return typeof email === "string" && email.length > 0 && email.length <= 320 ? email : null;
  } catch {
    return null;
  }
}
