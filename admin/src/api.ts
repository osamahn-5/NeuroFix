import type {
  AuditEntry,
  ByBrickRow,
  Count,
  FlagsState,
  Outcome,
  Overview,
  PackSummary,
  LegacyRequest,
  LiftRequest,
  LiftResult,
  SuspensionsView,
  RecipeDetail,
  RecipeSummary,
  RecipesExport,
  TransitionRequest,
  TransitionResult,
  UploadResult,
  WireAudit,
  WireByBrick,
  WireFlags,
  WireOverview,
  WirePacks,
} from "./types";
import { mockApi } from "./mock";

/** يغلّف العقد 2 (مسارات /admin) حرفياً. المصادقة عبر Cloudflare Access (كوكي/ترويسة تضيفها البوابة). */
export interface AdminApi {
  overview(): Promise<Overview>;
  getFlags(): Promise<FlagsState>;
  setFlags(next: FlagsState): Promise<FlagsState>;
  listPacks(): Promise<PackSummary[]>;
  uploadPack(packJson: string, sigJson: string): Promise<UploadResult>;
  activatePack(version: number): Promise<void>;
  audit(): Promise<AuditEntry[]>;
  byBrick(): Promise<ByBrickRow[]>;
  // م3: العقد 4
  listRecipes(): Promise<RecipeSummary[]>;
  getRecipe(id: string, version: number): Promise<RecipeDetail>;
  transitionRecipe(id: string, version: number, req: TransitionRequest): Promise<TransitionResult>;
  activateLegacyRecipe(id: string, version: number, req: LegacyRequest): Promise<TransitionResult>;
  exportRecipes(): Promise<RecipesExport>;
  // إيقافات الأجهزة: لا تُرفع تلقائياً أبداً، فقط بهذا الإجراء الصريح.
  listSuspensions(): Promise<SuspensionsView>;
  liftSuspension(id: string, req: LiftRequest): Promise<LiftResult>;
}

export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
    /** معرّفات الوصفات المخالفة (ردّ 422 recipe_state_mismatch أو 409 definition_changed). */
    public recipeIds: string[] = [],
  ) {
    super(message);
  }
}

/**
 * السيرفر يردّ على الأخطاء بـ JSON بالشكل {error: "<رمز>", recipeIds?: [...]}. الرسالة = الرمز وحده
 * (تترجمه الواجهة إلى نص عربي)، وإن لم يكن الرد بهذا الشكل يبقى النص كما هو.
 */
export function apiErrorFrom(status: number, body: string): ApiError {
  try {
    const v = JSON.parse(body) as unknown;
    if (v !== null && typeof v === "object" && !Array.isArray(v)) {
      const o = v as Record<string, unknown>;
      if (typeof o["error"] === "string") {
        const ids = Array.isArray(o["recipeIds"]) ? o["recipeIds"].filter((x): x is string => typeof x === "string") : [];
        return new ApiError(status, o["error"], ids);
      }
    }
  } catch {
    // ليس JSON: نص الخطأ كما هو.
  }
  return new ApiError(status, body);
}

/** مدة صلاحية الأعلام في الجهاز (ثابتة في /v1/flags؛ لا تُعاد في /admin/flags). */
export const FLAGS_TTL_SECONDS = 60;
const OUTCOMES: Outcome[] = ["improved", "no_change", "worse", "inconclusive", "failed", "rolled_back"];
const MAX_DETAIL = 300;
/** السيرفر يدمج المجموعات التي تقل أجهزتها عن k في «other» ولا يكشف قيمتها. */
export const OTHER_LABEL = "أخرى";
const groupLabel = (v: unknown): string => (v === "other" ? OTHER_LABEL : String(v));

// ───── محوّلات: شكل السيرفر ← نموذج العرض (مُصدَّرة للاختبار) ─────

export function fromWireOverview(w: WireOverview): Overview {
  const outcomes = Object.fromEntries(OUTCOMES.map((o) => [o, 0 as Count])) as Record<Outcome, Count>;
  for (const g of w.byOutcome ?? []) {
    if ((OUTCOMES as string[]).includes(String(g.value))) outcomes[g.value as Outcome] = g.events;
  }
  return {
    installs: w.installs,
    events: w.events,
    reportingDevices: w.reportingDevices,
    outcomes,
    windowsBuilds: (w.byWindowsBuild ?? []).map((g) => ({ build: groupLabel(g.value), devices: g.devices })),
  };
}

export function fromWireFlags(w: WireFlags): FlagsState {
  return { suspended: w.suspended, flags: w.flags, minAppVersion: w.minAppVersion, ttlSeconds: FLAGS_TTL_SECONDS };
}

/** السيرفر يرفض أي مفتاح غير suspended/flags/minAppVersion، فلا نرسل ttlSeconds. */
export function toWireFlags(s: FlagsState): WireFlags {
  return { suspended: s.suspended, flags: s.flags, minAppVersion: s.minAppVersion };
}

export function fromWirePacks(w: WirePacks): PackSummary[] {
  return (w.packs ?? []).map((p) => ({ version: p.version, createdAt: p.created_at, keyId: p.key_id, active: p.active === 1 }));
}

export function fromWireAudit(w: WireAudit): AuditEntry[] {
  return (w.entries ?? []).map((e) => {
    const detail = typeof e.details === "string" ? e.details : JSON.stringify(e.details) ?? "";
    return { id: e.id, at: e.at, actor: e.actor, action: e.action, detail: detail.length > MAX_DETAIL ? `${detail.slice(0, MAX_DETAIL)}…` : detail };
  });
}

export function fromWireByBrick(w: WireByBrick): ByBrickRow[] {
  return (w.rows ?? []).map((r) => ({
    id: r.id,
    kind: r.kind,
    windowsBuild: groupLabel(r.windowsBuild),
    n: r.n,
    improved: r.success ?? "<5",
    rolledBack: r.rolledBack ?? "<5",
  }));
}

/** /admin/recipes/:id/:version بعد التحقق من الشكل (المعرّف بنمط العقد 1، والإصدار عدد صحيح موجب). */
export function recipePath(id: string, version: number): string {
  if (!/^recipe(\.[a-z0-9_]+){2,4}$/.test(id) || id.length > 80) throw new ApiError(400, "معرّف وصفة غير صالح");
  if (!Number.isInteger(version) || version < 1) throw new ApiError(400, "رقم إصدار غير صالح");
  return `/admin/recipes/${encodeURIComponent(id)}/${version}`;
}

export function createHttpApi(base = "", fetchImpl: typeof fetch = fetch): AdminApi {
  async function call<T>(method: string, path: string, body?: BodyInit, headers?: HeadersInit): Promise<T> {
    const res = await fetchImpl(`${base}${path}`, { method, body, headers, credentials: "same-origin" });
    if (!res.ok) {
      throw apiErrorFrom(res.status, await res.text().catch(() => res.statusText));
    }
    if (res.status === 204) return undefined as T;
    return (await res.json()) as T;
  }
  const json = { "Content-Type": "application/json" };
  return {
    overview: async () => fromWireOverview(await call<WireOverview>("GET", "/admin/overview")),
    getFlags: async () => fromWireFlags(await call<WireFlags>("GET", "/admin/flags")),
    setFlags: async (next) => fromWireFlags(await call<WireFlags>("POST", "/admin/flags", JSON.stringify(toWireFlags(next)), json)),
    listPacks: async () => fromWirePacks(await call<WirePacks>("GET", "/admin/packs")),
    uploadPack(packJson, sigJson) {
      // أسماء الحقول كما يقرؤها السيرفر: pack و sig (multipart).
      const form = new FormData();
      form.append("pack", new Blob([packJson], { type: "application/json" }), "pack.json");
      form.append("sig", new Blob([sigJson], { type: "application/json" }), "pack.sig");
      return call<UploadResult>("POST", "/admin/packs", form);
    },
    activatePack: async (version) => {
      if (!Number.isInteger(version) || version < 1) throw new ApiError(400, "رقم إصدار غير صالح");
      // السيرفر يشترط Content-Type: application/json على كل كتابة (حماية CSRF).
      await call("POST", `/admin/packs/${version}/activate`, "{}", json);
    },
    audit: async () => fromWireAudit(await call<WireAudit>("GET", "/admin/audit")),
    byBrick: async () => fromWireByBrick(await call<WireByBrick>("GET", "/admin/telemetry/by-brick")),
    listRecipes: () => call<RecipeSummary[]>("GET", "/admin/recipes"),
    getRecipe: async (id, version) => call<RecipeDetail>("GET", recipePath(id, version)),
    transitionRecipe: async (id, version, req) => call<TransitionResult>("POST", `${recipePath(id, version)}/transition`, JSON.stringify(req), json),
    activateLegacyRecipe: async (id, version, req) =>
      call<TransitionResult>("POST", `${recipePath(id, version)}/activate-legacy`, JSON.stringify(req), json),
    exportRecipes: () => call<RecipesExport>("GET", "/admin/recipes/export"),
    listSuspensions: () => call<SuspensionsView>("GET", "/admin/recipes/suspensions"),
    liftSuspension: async (id, req) => {
      // المسار يأخذ المعرّف فقط؛ نتحقق من شكله بنفس قاعدة recipePath.
      const path = recipePath(id, 1).replace(/\/1$/, "");
      return call<LiftResult>("POST", `${path}/lift-suspension`, JSON.stringify(req), json);
    },
  };
}

export function createApi(): AdminApi {
  return import.meta.env.MODE === "mock" ? mockApi() : createHttpApi();
}
