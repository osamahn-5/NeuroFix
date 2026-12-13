/** عدّاد مجمّع: رقم، أو «<5» عندما يقل عن حد الخصوصية k. */
export type Count = number | "<5";

export interface Suspended {
  brickIds: string[];
  recipeIds: string[];
}

export interface FlagsState {
  suspended: Suspended;
  flags: Record<string, boolean>;
  minAppVersion: string;
  ttlSeconds: number;
}

/** نموذج العرض لنظرة عامة (يُبنى من ردّ GET /admin/overview عبر api.ts). */
export interface Overview {
  installs: Count;
  events: Count;
  reportingDevices: Count;
  outcomes: Record<Outcome, Count>;
  windowsBuilds: { build: string; devices: Count }[];
}

export type Outcome =
  | "improved"
  | "no_change"
  | "worse"
  | "inconclusive"
  | "failed"
  | "rolled_back";

export interface PackSummary {
  version: number;
  createdAt: string;
  keyId: string;
  active: boolean;
}

export interface AuditEntry {
  id: number;
  at: string;
  actor: string;
  action: string;
  detail: string;
}

export interface ByBrickRow {
  id: string;
  kind: "brick" | "recipe";
  windowsBuild: string;
  n: Count;
  improved: Count;
  rolledBack: Count;
}

export interface UploadResult {
  version: number;
  keyId: string;
  active: boolean;
}

// ───── أشكال الردود كما يرسلها السيرفر حرفياً (server/src/index.ts) ─────

export interface WireGroup {
  value: string | number;
  events: Count;
  devices: Count;
}
export interface WireOverview {
  k: number;
  installs: Count;
  events: Count;
  reportingDevices: Count;
  byWindowsBuild: WireGroup[];
  byAppVersion: WireGroup[];
  byPackVersion: WireGroup[];
  byOutcome: WireGroup[];
}
/** GET/POST /admin/flags: بلا ttlSeconds (هذه في /v1/flags فقط). */
export interface WireFlags {
  suspended: Suspended;
  flags: Record<string, boolean>;
  minAppVersion: string;
}
export interface WirePacks {
  packs: { version: number; created_at: string; key_id: string; active: number }[];
}
export interface WireAudit {
  entries: { id: number; at: string; actor: string; action: string; details: unknown }[];
}
export interface WireByBrick {
  k: number;
  rows: { kind: "brick" | "recipe"; id: string; windowsBuild: number | "other"; n: Count; devices?: number; success?: number; rolledBack?: number }[];
}
