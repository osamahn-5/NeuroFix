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

// ───── الوصفات (م3): العقدان 4 و5 من خطة م3 ─────

export type RecipeState = "Proposed" | "InLab" | "LabPassed" | "Approved" | "Active" | "Suspended" | "Rejected" | "NeedsRetest";
export type CanaryPercent = 5 | 25 | 100;
export type LabCheck = "pass" | "fail" | "not_reversible";

/** GET /admin/recipes (عنصر واحد). */
export interface RecipeSummary {
  recipeId: string;
  version: number;
  state: RecipeState;
  canaryPercent: number | null;
  titleAr: string;
  updatedAt: string;
  latestLab: { passed: boolean; at: string } | null;
}

export interface RecipeCondition {
  field: string;
  op: string;
  value?: string | null;
}
export interface RecipeStepDef {
  brickId: string;
  args?: Record<string, string>;
  forEach?: { evidenceKind: string; where?: RecipeCondition[]; max: number } | null;
}
/** تعريف الوصفة كما يخزّنه السيرفر (العقد 1). كل ما فيه بيانات تُعرض نصاً فقط. */
export interface RecipeDefinition {
  id: string;
  version: number;
  problemIds?: string[];
  titleAr: string;
  explanationAr: string;
  risksAr: string;
  preconditions?: { evidenceKind: string; where?: RecipeCondition[] }[];
  steps: RecipeStepDef[];
  verify: { metric: string; direction: string; threshold: number };
  rollbackPolicy: "auto" | "ask" | "none";
  applicability?: { minWindowsBuild: number; maxWindowsBuild: number | null; arch: string[]; excludeBuilds: number[] };
  provenance?: { sources: { kind: string; ref: string; url: string | null }[]; evidenceScore: number | null };
}

export interface RecipeHistoryEntry {
  fromState: RecipeState | null;
  toState: RecipeState;
  canaryPercent: number | null;
  actor: string;
  /** انتقالات المختبر بلا سبب مكتوب (null). */
  reason: string | null;
  at: string;
}
export interface LabRun {
  image: string;
  appCommit: string;
  runRef: string;
  passed: boolean;
  checks: { detect: LabCheck; apply: LabCheck; verify: LabCheck; rollback: LabCheck; sideEffects: LabCheck };
  metric: { key: string; before: number; after: number; verdict: "Improved" | "NoChange" | "Worse" | "Inconclusive" };
  computed: { level: "Safe" | "Medium" | "Sensitive"; requiresAdmin: boolean; brickIds: string[] };
  failureKey: string | null;
  at: string;
}
/** GET /admin/recipes/:id/:version */
export interface RecipeDetail {
  definition: RecipeDefinition;
  definitionSha256: string;
  state: RecipeState;
  canaryPercent: number | null;
  legacyEligible: boolean;
  history: RecipeHistoryEntry[];
  labRuns: LabRun[];
}

export interface TransitionRequest {
  to: RecipeState;
  canaryPercent?: CanaryPercent;
  reason: string;
  confirmId: string;
}
export interface TransitionResult {
  state: RecipeState;
  canaryPercent: number | null;
}
export interface LegacyRequest {
  reason: string;
  confirmId: string;
}
/** GET /admin/recipes/export: يُنزَّل كما هو إلى export.json (يستهلكه PackSigner). */
export interface RecipesExport {
  recipes: unknown[];
  suspendedRecipeIds: string[];
}

// ───── إيقافات الوصفات على الأجهزة (KV) ورفعها الصريح ─────

/** سبب منع «رفع الإيقاف» كما يردّه السيرفر. */
export type LiftBlock = "not_suspended" | "manual_suspension" | "not_recipe_suspension" | "no_active_pack" | "pack_contains_suspended_version";

/** GET /admin/recipes/suspensions (عنصر واحد). */
export interface SuspensionItem {
  recipeId: string;
  /** أعلى إصدار أوقفه انتقال «إيقاف»، أو null إن لم يكن الإيقاف من الوصفة. */
  suspendedVersion: number | null;
  /** أُضيف يدوياً من صفحة الأعلام. */
  manual: boolean;
  /** إصدار الوصفة في الحزمة النشطة، أو null إن لم تكن فيها. */
  packRecipeVersion: number | null;
  liftable: boolean;
  blockedBy: LiftBlock | null;
}
export interface SuspensionsView {
  activePackVersion: number | null;
  items: SuspensionItem[];
}
export interface LiftRequest {
  reason: string;
  confirmId: string;
}
export interface LiftResult {
  recipeId: string;
  lifted: true;
  packVersion: number;
}
