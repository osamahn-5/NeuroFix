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

export interface Overview {
  installs: Count;
  activeToday: Count;
  latestPackVersion: number;
  suspendedCount: number;
  outcomes: Record<Outcome, Count>;
  windowsBuilds: { build: string; installs: Count }[];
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
  notes: string;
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
}
