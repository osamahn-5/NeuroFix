import type { AdminApi } from "./api";
import { ApiError } from "./api";
import type { AuditEntry, ByBrickRow, FlagsState, Overview, PackSummary } from "./types";
import { validatePackFiles } from "./logic";
import { mockRecipeStore } from "./mock-recipes";

const delay = (ms = 180) => new Promise((r) => setTimeout(r, ms));

/** بيانات وهمية واقعية لوضع التطوير المحلي (`npm run mock`). لا تُرسل شيئاً لأي سيرفر. */
export function mockApi(): AdminApi {
  let flags: FlagsState = {
    suspended: { brickIds: ["perf.clean_system_temp"], recipeIds: [] },
    flags: { telemetry_enabled: true, ai_expert_enabled: true, recipes_enabled: false, lab_enabled: false },
    minAppVersion: "0.1.0",
    ttlSeconds: 60,
  };
  let packs: PackSummary[] = [
    { version: 3, createdAt: "2026-12-13T09:10:00Z", keyId: "a1b2c3d4", active: true },
    { version: 2, createdAt: "2026-12-10T18:42:00Z", keyId: "a1b2c3d4", active: false },
    { version: 1, createdAt: "2026-12-05T12:00:00Z", keyId: "a1b2c3d4", active: false },
  ];
  let audit: AuditEntry[] = [
    { id: 4, at: "2026-12-13T09:12:00Z", actor: "dev@neurofix.local", action: "pack.activate", detail: "الإصدار 3" },
    { id: 3, at: "2026-12-13T09:10:30Z", actor: "dev@neurofix.local", action: "pack.upload", detail: "الإصدار 3 · المفتاح a1b2c3d4" },
    { id: 2, at: "2026-12-11T20:03:00Z", actor: "dev@neurofix.local", action: "suspend.brick", detail: "perf.clean_system_temp" },
    { id: 1, at: "2026-12-10T18:44:00Z", actor: "dev@neurofix.local", action: "flags.update", detail: "recipes_enabled = false" },
  ];
  const rows: ByBrickRow[] = [
    { id: "perf.clean_temp", kind: "brick", windowsBuild: "26100", n: 412, improved: 301, rolledBack: 6 },
    { id: "perf.clean_temp", kind: "brick", windowsBuild: "22631", n: 268, improved: 190, rolledBack: 4 },
    { id: "perf.clean_system_temp", kind: "brick", windowsBuild: "26100", n: 57, improved: 31, rolledBack: 9 },
    { id: "perf.disable_startup", kind: "brick", windowsBuild: "26100", n: 144, improved: 96, rolledBack: 12 },
    { id: "perf.disable_startup", kind: "brick", windowsBuild: "19045", n: 38, improved: 22, rolledBack: "<5" },
    { id: "perf.set_power_plan", kind: "brick", windowsBuild: "22631", n: 91, improved: 40, rolledBack: 5 },
    { id: "perf.disable_startup_machine", kind: "brick", windowsBuild: "19045", n: "<5", improved: "<5", rolledBack: "<5" },
  ];
  const store = mockRecipeStore();
  const nextId = () => audit.reduce((m, a) => Math.max(m, a.id), 0) + 1;
  const log = (action: string, detail: string) =>
    audit.unshift({ id: nextId(), at: new Date().toISOString(), actor: "dev@neurofix.local", action, detail });

  return {
    async overview(): Promise<Overview> {
      await delay();
      return {
        installs: 1286,
        events: 1060,
        reportingDevices: 342,
        outcomes: { improved: 680, no_change: 211, worse: 14, inconclusive: 96, failed: 23, rolled_back: 36 },
        windowsBuilds: [
          { build: "26100", devices: 611 },
          { build: "22631", devices: 402 },
          { build: "19045", devices: 268 },
          { build: "17763", devices: "<5" },
        ],
      };
    },
    async getFlags() {
      await delay();
      return structuredClone(flags);
    },
    async setFlags(next) {
      await delay();
      const before = flags;
      flags = structuredClone(next);
      for (const id of next.suspended.brickIds) if (!before.suspended.brickIds.includes(id)) log("suspend.brick", id);
      for (const id of before.suspended.brickIds) if (!next.suspended.brickIds.includes(id)) log("resume.brick", id);
      for (const [k, v] of Object.entries(next.flags)) if (before.flags[k] !== v) log("flags.update", `${k} = ${v}`);
      return structuredClone(flags);
    },
    async listPacks() {
      await delay();
      return structuredClone(packs);
    },
    async uploadPack(packJson, sigJson) {
      await delay(400);
      const check = validatePackFiles(packJson, sigJson);
      if (!check.ok) throw new ApiError(400, check.error ?? "ملف غير صالح");
      const latest = Math.max(...packs.map((p) => p.version));
      if (check.version! <= latest) throw new ApiError(409, `رقم الإصدار ${check.version} ليس أكبر من الأحدث (${latest}).`);
      packs = [{ version: check.version!, createdAt: new Date().toISOString(), keyId: check.keyId!, active: false }, ...packs];
      log("pack.upload", `الإصدار ${check.version} · المفتاح ${check.keyId}`);
      return { version: check.version!, keyId: check.keyId!, active: false };
    },
    async activatePack(version) {
      await delay();
      packs = packs.map((p) => ({ ...p, active: p.version === version }));
      log("pack.activate", `الإصدار ${version}`);
    },
    async audit() {
      await delay();
      return structuredClone(audit);
    },
    async byBrick() {
      await delay();
      return structuredClone(rows);
    },
    async listRecipes() {
      await delay();
      return store.list();
    },
    async getRecipe(id, version) {
      await delay();
      return store.get(id, version);
    },
    async transitionRecipe(id, version, req) {
      await delay(300);
      const r = store.transition(id, version, req);
      log("recipe.transition", `${id} v${version} ← ${req.to}`);
      return r;
    },
    async activateLegacyRecipe(id, version, req) {
      await delay(300);
      const r = store.activateLegacy(id, version, req);
      log("recipe.activate_legacy", `${id} v${version}`);
      return r;
    },
    async exportRecipes() {
      await delay();
      return store.export();
    },
    async listSuspensions() {
      await delay();
      return store.suspensions(flags.suspended.recipeIds);
    },
    async liftSuspension(id, req) {
      await delay(300);
      const r = store.lift(id, req, flags.suspended.recipeIds);
      flags = { ...flags, suspended: { ...flags.suspended, recipeIds: flags.suspended.recipeIds.filter((x) => x !== id) } };
      log("recipe.lift_suspension", id);
      return r;
    },
  };
}
