// أدوات اختبار المختبر: مفتاح RSA يُولَّد في الاختبار يمثّل GitHub، وJWKS وهمي، ورموز OIDC بادعاءات قابلة للتعديل.
import { toHex } from "../src/bytes";
import { GITHUB_JWKS_URL, GITHUB_OIDC_ISSUER } from "../src/oidc";
import { b64u, call, mockFetchRoute } from "./helpers";

const enc = new TextEncoder();

export const LAB_FILES = import.meta.glob<string>("../../lab/recipes/*.json", { query: "?raw", import: "default", eager: true });
export const VALID_FIXTURES = import.meta.glob<string>("../../tests/fixtures/recipes/valid/*.json", { query: "?raw", import: "default", eager: true });
export const INVALID_FIXTURES = import.meta.glob<string>("../../tests/fixtures/recipes/invalid/*.json", { query: "?raw", import: "default", eager: true });

export function labFile(id: string): string {
  const t = LAB_FILES[`../../lab/recipes/${id}.json`];
  if (t === undefined) throw new Error(`missing lab file ${id}`);
  return t;
}

export const COMMIT = "0123456789abcdef0123456789abcdef01234567";

let gh: CryptoKeyPair | undefined;
async function ghPair(): Promise<CryptoKeyPair> {
  gh ??= (await crypto.subtle.generateKey(
    { name: "RSASSA-PKCS1-v1_5", modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: "SHA-256" },
    true,
    ["sign", "verify"],
  )) as CryptoKeyPair;
  return gh;
}

export const jwksFetches = { n: 0 };
export async function mockGithubJwks(): Promise<void> {
  const pub = (await crypto.subtle.exportKey("jwk", (await ghPair()).publicKey)) as JsonWebKey;
  const jwk = { ...pub, kid: "gh1", alg: "RS256", use: "sig" };
  mockFetchRoute(GITHUB_JWKS_URL, () => {
    jwksFetches.n++;
    return Response.json({ keys: [jwk] });
  });
}

let jtiSeq = 0;
export interface TokenOpts {
  alg?: string;
  wrongKey?: boolean;
  kid?: string;
  unsigned?: boolean;
}

export async function labToken(over: Record<string, unknown> = {}, opts: TokenOpts = {}): Promise<string> {
  const now = Math.floor(Date.now() / 1000);
  const claims: Record<string, unknown> = {
    iss: GITHUB_OIDC_ISSUER,
    aud: "neurofix-lab",
    repository_id: "1494094481",
    repository: "osamahn-5/NeuroFix",
    repository_owner: "osamahn-5",
    workflow_ref: "osamahn-5/NeuroFix/.github/workflows/lab.yml@refs/heads/main",
    ref: "refs/heads/main",
    event_name: "push",
    runner_environment: "github-hosted",
    sha: COMMIT,
    run_id: "9001",
    run_attempt: "1",
    jti: `jti-${Date.now()}-${jtiSeq++}`,
    iat: now,
    nbf: now,
    exp: now + 300,
    ...over,
  };
  for (const [k, v] of Object.entries(claims)) if (v === undefined) delete claims[k];
  const header = b64u(JSON.stringify({ alg: opts.alg ?? "RS256", kid: opts.kid ?? "gh1", typ: "JWT" }));
  const payload = b64u(JSON.stringify(claims));
  if (opts.unsigned) return `${header}.${payload}.`;
  const key = opts.wrongKey
    ? ((await crypto.subtle.generateKey(
        { name: "RSASSA-PKCS1-v1_5", modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: "SHA-256" },
        false,
        ["sign"],
      )) as CryptoKeyPair).privateKey
    : (await ghPair()).privateKey;
  const sig = new Uint8Array(await crypto.subtle.sign("RSASSA-PKCS1-v1_5", key, enc.encode(`${header}.${payload}`)));
  return `${header}.${payload}.${b64u(sig)}`;
}

export async function sha256Hex(text: string): Promise<string> {
  return toHex(new Uint8Array(await crypto.subtle.digest("SHA-256", enc.encode(text))));
}

let idSeq = 0;
/** معرّف وصفة فريد لكل اختبار (التخزين مشترك داخل الملف). */
export const uniqueId = (): string => `recipe.test.t${Date.now().toString(36)}_${idSeq++}`;

/** تعريف وصفة صالح (من ملف clean_user_temp) بمعرّف وإصدار جديدين، وتعديل اختياري. */
export function defText(id: string, version = 1, mutate?: (d: Record<string, unknown>) => void): string {
  const d = JSON.parse(labFile("recipe.perf.clean_user_temp")) as Record<string, unknown>;
  d["id"] = id;
  d["version"] = version;
  mutate?.(d);
  return JSON.stringify(d, null, 2);
}

export interface ResultOpts {
  passed?: boolean;
  over?: Record<string, unknown>;
}

export async function labResult(definition: string, opts: ResultOpts = {}): Promise<Record<string, unknown>> {
  const d = JSON.parse(definition) as { id: string; version: number; steps: { brickId: string }[]; rollbackPolicy: string; verify: { metric: string } };
  const passed = opts.passed ?? true;
  return {
    recipeId: d.id,
    version: d.version,
    definition,
    definitionSha256: await sha256Hex(definition),
    computed: { level: "Safe", requiresAdmin: false, brickIds: [...new Set(d.steps.map((s) => s.brickId))] },
    checks: {
      detect: "pass",
      apply: "pass",
      verify: passed ? "pass" : "fail",
      rollback: d.rollbackPolicy === "none" ? "not_reversible" : "pass",
      sideEffects: "pass",
    },
    metric: { key: d.verify.metric, before: 2048, after: passed ? 10 : 2048, verdict: passed ? "Improved" : "NoChange" },
    durationMs: 1200,
    failureKey: passed ? null : "lab.verify_failed",
    ...opts.over,
  };
}

export function postLab(body: unknown, token: string | null): Promise<Response> {
  const headers: Record<string, string> = { "content-type": "application/json" };
  if (token !== null) headers["authorization"] = `Bearer ${token}`;
  return call("/lab/results", { method: "POST", headers, body: typeof body === "string" ? body : JSON.stringify(body) });
}

export async function uploadResults(
  image: "windows-2022" | "windows-2025", results: Record<string, unknown>[], tokenOver: Record<string, unknown> = {},
): Promise<Response> {
  return postLab({ format: 1, image, appCommit: COMMIT, results }, await labToken(tokenOver));
}

/** يرفع نتيجة على الصورتين (ناجحة افتراضياً) ← LabPassed. */
export async function passBoth(definition: string): Promise<void> {
  for (const image of ["windows-2022", "windows-2025"] as const) {
    const r = await uploadResults(image, [await labResult(definition)]);
    if (r.status !== 200) throw new Error(`lab upload ${r.status} ${await r.text()}`);
  }
}
