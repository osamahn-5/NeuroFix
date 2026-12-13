import type {
  AuditEntry,
  ByBrickRow,
  FlagsState,
  Overview,
  PackSummary,
  UploadResult,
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
}

export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
  ) {
    super(message);
  }
}

export function createHttpApi(base = "", fetchImpl: typeof fetch = fetch): AdminApi {
  async function call<T>(method: string, path: string, body?: BodyInit, headers?: HeadersInit): Promise<T> {
    const res = await fetchImpl(`${base}${path}`, { method, body, headers, credentials: "same-origin" });
    if (!res.ok) {
      throw new ApiError(res.status, await res.text().catch(() => res.statusText));
    }
    if (res.status === 204) return undefined as T;
    return (await res.json()) as T;
  }
  const json = { "Content-Type": "application/json" };
  return {
    overview: () => call("GET", "/admin/overview"),
    getFlags: () => call("GET", "/admin/flags"),
    setFlags: (next) => call("POST", "/admin/flags", JSON.stringify(next), json),
    listPacks: () => call("GET", "/admin/packs"),
    uploadPack(packJson, sigJson) {
      const form = new FormData();
      form.append("pack.json", new Blob([packJson], { type: "application/json" }), "pack.json");
      form.append("pack.sig", new Blob([sigJson], { type: "application/json" }), "pack.sig");
      return call("POST", "/admin/packs", form);
    },
    activatePack: (version) => call("POST", `/admin/packs/${version}/activate`),
    audit: () => call("GET", "/admin/audit"),
    byBrick: () => call("GET", "/admin/telemetry/by-brick"),
  };
}

export function createApi(): AdminApi {
  return import.meta.env.MODE === "mock" ? mockApi() : createHttpApi();
}
