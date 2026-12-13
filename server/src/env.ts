export interface Env {
  DB: D1Database;
  FLAGS: KVNamespace;
  PACKS: R2Bucket;
  /** عدّادات حدّ المعدّل قصيرة العمر (مفاتيح ببصمة HMAC للعنوان فقط، مع TTL). */
  RATE: KVNamespace;
  /** سرّ HMAC للتوكنات (سرّ Wrangler). */
  INSTALL_HMAC_KEY: string;
  /** Application Audience (AUD) من Cloudflare Access. */
  ACCESS_AUD: string;
  /** مثل: myteam.cloudflareaccess.com */
  ACCESS_TEAM_DOMAIN: string;
  /** JSON: { "<keyId>": "<base64 SPKI DER>" } — مفاتيح عامة فقط. */
  TRUSTED_PUBLIC_KEYS: string;
  /** أصل لوحة المطوّر بالضبط (مثل https://admin.example.com) — يُقارن بترويسة Origin في الكتابات (CSRF). */
  ADMIN_ORIGIN?: string;
}

export interface AppVars {
  actorEmail: string;
}
