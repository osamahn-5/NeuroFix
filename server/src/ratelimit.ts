import { toHex } from "./bytes";
import type { Env } from "./env";

/** أقصى عدد تسجيلات أجهزة جديدة لكل عنوان في النافذة. */
export const INSTALLS_PER_WINDOW = 10;
/** طول النافذة بالثواني (ساعة). */
export const INSTALL_WINDOW_SECONDS = 3600;

const enc = new TextEncoder();

/**
 * بصمة العنوان: HMAC-SHA256(INSTALL_HMAC_KEY, "ip:" + window + ":" + ip) أول 32 hex.
 * مفتاح سرّي + النافذة داخل البصمة = لا يمكن عكسها لعنوان IPv4 بالتجربة، ولا ربطها عبر النوافذ.
 */
export async function ipBucketKey(secret: string, ip: string, window: number): Promise<string> {
  const key = await crypto.subtle.importKey("raw", enc.encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const mac = new Uint8Array(await crypto.subtle.sign("HMAC", key, enc.encode(`ip:${window}:${ip}`)));
  return `rl:install:${window}:${toHex(mac).slice(0, 32)}`;
}

/**
 * يزيد عدّاد العنوان ويعيد true إن تجاوز الحد. KV متّسق في النهاية، فالحد تقريبي (يكفي لصدّ الإغراق
 * البسيط؛ الحماية الأقوى بقاعدة Rate Limiting في Cloudflare عند النشر). العنوان الخام لا يُخزَّن.
 */
export async function installRateLimited(env: Env, ip: string, nowMs = Date.now()): Promise<boolean> {
  const window = Math.floor(nowMs / 1000 / INSTALL_WINDOW_SECONDS);
  const key = await ipBucketKey(env.INSTALL_HMAC_KEY, ip || "unknown", window);
  const count = Number((await env.RATE.get(key)) ?? "0");
  if (count >= INSTALLS_PER_WINDOW) return true;
  // TTL ≥ 60 ثانية (حدّ KV)؛ نافذتان كي لا يختفي العدّاد قبل نهاية نافذته.
  await env.RATE.put(key, String(count + 1), { expirationTtl: INSTALL_WINDOW_SECONDS * 2 });
  return false;
}
