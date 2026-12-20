import { ApiError } from "./api";
import type {
  LabRun,
  LegacyRequest,
  RecipeDefinition,
  RecipeDetail,
  RecipeHistoryEntry,
  RecipeState,
  RecipeSummary,
  RecipesExport,
  TransitionRequest,
  TransitionResult,
  LiftRequest,
  LiftResult,
  SuspensionItem,
  SuspensionsView,
} from "./types";

const ACTOR = "dev@neurofix.local";
const LEGACY_IDS = [
  "recipe.perf.clean_user_temp",
  "recipe.perf.clean_system_temp",
  "recipe.perf.disable_startup_user",
  "recipe.perf.disable_startup_machine",
  "recipe.perf.power_plan_balanced",
];
const sha = (seed: string) => {
  let x = 0;
  for (const c of seed) x = (x * 131 + c.charCodeAt(0)) >>> 0;
  return Array.from({ length: 8 }, (_, i) => ((x * (i + 7)) >>> 0).toString(16).padStart(8, "0")).join("");
};
const APP = ["3f9c2ab71d", "8e41d0c55a", "c07b6e2f19"];

interface Rec {
  def: RecipeDefinition;
  state: RecipeState;
  canary: number | null;
  updatedAt: string;
  history: RecipeHistoryEntry[];
  labRuns: LabRun[];
}

const base = (id: string, titleAr: string, explanationAr: string, risksAr: string, over: Partial<RecipeDefinition>): RecipeDefinition => ({
  id,
  version: 1,
  problemIds: ["perf.disk_full"],
  titleAr,
  explanationAr,
  risksAr,
  preconditions: [],
  steps: [{ brickId: "perf.clean_temp", args: { scope: "user" } }],
  verify: { metric: "temp.user_mb", direction: "LowerIsBetter", threshold: 0.1 },
  rollbackPolicy: "none",
  applicability: { minWindowsBuild: 19045, maxWindowsBuild: null, arch: ["x64"], excludeBuilds: [] },
  provenance: { sources: [{ kind: "internal", ref: "م1: لبنة مراجعة أمنياً", url: null }], evidenceScore: null },
  ...over,
});

const run = (image: string, i: number, passed: boolean, over: Partial<LabRun> = {}): LabRun => ({
  image,
  appCommit: APP[i % APP.length]! + "0f3a91b6c2d84e57a1b09c3d",
  runRef: `lab:${9876543210 + i * 1117}/1`,
  passed,
  checks: { detect: "pass", apply: "pass", verify: "pass", rollback: "not_reversible", sideEffects: "pass" },
  metric: { key: "temp.user_mb", before: 1536.4, after: 212.7, verdict: "Improved" },
  computed: { level: "Safe", requiresAdmin: false, brickIds: ["perf.clean_temp"] },
  failureKey: null,
  at: `2026-12-${19 + (i % 2)}T0${2 + i}:15:00Z`,
  ...over,
});
const both = (over: Partial<LabRun> = {}): LabRun[] => [run("windows-2025", 0, true, over), run("windows-2022", 1, true, over)];

const hist = (...e: [RecipeState | null, RecipeState, string, string, (number | null)?][]): RecipeHistoryEntry[] =>
  e.map(([fromState, toState, actor, at, canaryPercent], i) => ({
    fromState,
    toState,
    canaryPercent: canaryPercent ?? null,
    actor,
    reason: actor.startsWith("lab:") ? "نتيجة المختبر الآلي" : `قرار المطوّر ${i}`,
    at,
  }));

function seed(): Rec[] {
  const startup = (loc: string, admin = false): RecipeDefinition["steps"][number] => ({
    brickId: admin ? "perf.disable_startup_machine" : "perf.disable_startup",
    args: { name: "{{item.name}}" },
    forEach: {
      evidenceKind: "startup.item",
      where: [
        { field: "enabled", op: "Eq", value: "true" },
        { field: "essential", op: "Eq", value: "false" },
        { field: "location", op: "Eq", value: loc },
      ],
      max: 10,
    },
  });
  const startupMetric = { key: "startup.enabled_count", before: 14, after: 6, verdict: "Improved" as const };
  return [
    {
      def: base("recipe.perf.clean_user_temp", "تنظيف الملفات المؤقتة للمستخدم", "تحذف الملفات المؤقتة القديمة في مجلد المستخدم لتحرير مساحة على القرص. لا تمسّ الملفات الأحدث من 24 ساعة.", "قد تُحذف ملفات مؤقتة يحتاجها برنامج مفتوح؛ لذلك يُتجاهل كل ملف قيد الاستخدام.", {
        problemIds: ["perf.disk_full", "perf.temp_large"],
        preconditions: [{ evidenceKind: "temp.size", where: [{ field: "scope", op: "Eq", value: "user_temp" }, { field: "bytes", op: "Gte", value: "104857600" }] }],
      }),
      state: "LabPassed", canary: null, updatedAt: "2026-12-20T03:20:00Z",
      history: hist([null, "Proposed", "lab:9876543210/1", "2026-12-19T02:10:00Z"], ["Proposed", "InLab", "lab:9876543210/1", "2026-12-19T02:10:30Z"], ["InLab", "LabPassed", "lab:9876543212/1", "2026-12-20T03:20:00Z"]),
      labRuns: both(),
    },
    {
      def: base("recipe.perf.clean_system_temp", "تنظيف ملفات النظام المؤقتة", "تنظّف مجلد Windows\\Temp وذاكرة التحديثات المؤقتة لتحرير مساحة كبيرة.", "تحتاج صلاحيات مدير. لا تؤثر في تحديثات ويندوز المثبّتة.", {
        problemIds: ["perf.disk_full", "perf.temp_large"],
        preconditions: [{ evidenceKind: "temp.size", where: [{ field: "scope", op: "Eq", value: "windows_temp" }, { field: "bytes", op: "Gte", value: "104857600" }] }],
        steps: [{ brickId: "perf.clean_system_temp", args: { scope: "windows_temp" } }, { brickId: "perf.clean_system_temp", args: { scope: "update_cache" } }],
        verify: { metric: "temp.system_mb", direction: "LowerIsBetter", threshold: 0.1 },
      }),
      state: "LabPassed", canary: null, updatedAt: "2026-12-20T03:21:00Z",
      history: hist([null, "Proposed", "lab:9876543210/1", "2026-12-19T02:10:00Z"], ["Proposed", "InLab", "lab:9876543210/1", "2026-12-19T02:10:30Z"], ["InLab", "LabPassed", "lab:9876543212/1", "2026-12-20T03:21:00Z"]),
      labRuns: both({ metric: { key: "temp.system_mb", before: 2210.1, after: 480.9, verdict: "Improved" }, computed: { level: "Medium", requiresAdmin: true, brickIds: ["perf.clean_system_temp"] } }),
    },
    {
      def: base("recipe.perf.disable_startup_user", "إيقاف برامج الإقلاع غير الأساسية للمستخدم", "تبدأ بعض البرامج تلقائياً مع تشغيل الجهاز فتبطئ الإقلاع. توقف هذه الوصفة تشغيلها التلقائي فقط دون حذفها.", "قد لا تعمل إشعارات بعض البرامج حتى تفتحها بنفسك. يمكن التراجع في أي وقت.", {
        problemIds: ["perf.startup_heavy"],
        steps: [startup("HKCU_Run"), startup("StartupFolder")],
        verify: { metric: "startup.enabled_count", direction: "LowerIsBetter", threshold: 0.1 },
        rollbackPolicy: "auto",
      }),
      state: "Active", canary: null, updatedAt: "2026-12-20T04:05:00Z",
      history: hist([null, "Proposed", "lab:9876543210/1", "2026-12-19T02:10:00Z"], ["InLab", "LabPassed", "lab:9876543212/1", "2026-12-20T03:22:00Z"], ["LabPassed", "Active", ACTOR, "2026-12-20T04:05:00Z"]),
      labRuns: both({ metric: startupMetric, computed: { level: "Safe", requiresAdmin: false, brickIds: ["perf.disable_startup"] }, checks: { detect: "pass", apply: "pass", verify: "pass", rollback: "pass", sideEffects: "pass" } }),
    },
    {
      def: base("recipe.perf.disable_startup_machine", "إيقاف برامج الإقلاع غير الأساسية للجهاز", "توقف تشغيل البرامج غير الأساسية المسجّلة لكل المستخدمين عند الإقلاع.", "تحتاج صلاحيات مدير وتؤثر في كل مستخدمي الجهاز.", {
        problemIds: ["perf.startup_heavy"],
        steps: [startup("HKLM_Run", true)],
        verify: { metric: "startup.enabled_count", direction: "LowerIsBetter", threshold: 0.1 },
        rollbackPolicy: "auto",
      }),
      state: "NeedsRetest", canary: null, updatedAt: "2026-12-20T05:00:00Z",
      history: hist([null, "Proposed", "lab:9876543210/1", "2026-12-19T02:10:00Z"], ["InLab", "LabPassed", "lab:9876543212/1", "2026-12-20T03:22:00Z"], ["LabPassed", "NeedsRetest", "lab:9876543290/1", "2026-12-20T05:00:00Z"]),
      labRuns: [
        run("windows-2025", 2, false, { metric: { key: "startup.enabled_count", before: 9, after: 9, verdict: "NoChange" }, checks: { detect: "pass", apply: "pass", verify: "fail", rollback: "pass", sideEffects: "pass" }, failureKey: "lab.verify_no_change", computed: { level: "Medium", requiresAdmin: true, brickIds: ["perf.disable_startup_machine"] } }),
        run("windows-2022", 1, true, { metric: startupMetric, computed: { level: "Medium", requiresAdmin: true, brickIds: ["perf.disable_startup_machine"] } }),
      ],
    },
    {
      def: base("recipe.perf.power_plan_balanced", "التحويل من خطة توفير الطاقة إلى المتوازنة", "تعيد خطة الطاقة إلى «متوازنة» إذا كانت «توفير الطاقة» مفعّلة وتبطئ الجهاز.", "يزداد استهلاك البطارية قليلاً على الحواسيب المحمولة.", {
        problemIds: ["perf.power_saver"],
        preconditions: [{ evidenceKind: "power.plan", where: [{ field: "scheme", op: "Eq", value: "PowerSaver" }] }],
        steps: [{ brickId: "perf.set_power_plan", args: { scheme: "balanced" } }],
        verify: { metric: "power.saver_active", direction: "LowerIsBetter", threshold: 0.1 },
        rollbackPolicy: "auto",
      }),
      state: "InLab", canary: null, updatedAt: "2026-12-20T06:30:00Z",
      history: hist([null, "Proposed", "lab:9876543210/1", "2026-12-19T02:10:00Z"], ["Proposed", "InLab", "lab:9876543299/1", "2026-12-20T06:30:00Z"]),
      labRuns: [run("windows-2025", 0, true, { metric: { key: "power.saver_active", before: 1, after: 0, verdict: "Improved" }, computed: { level: "Safe", requiresAdmin: false, brickIds: ["perf.set_power_plan"] } })],
    },
    {
      def: base("recipe.perf.clear_browser_cache", "تنظيف ذاكرة التخزين المؤقت للمتصفح", "تمسح ملفات الذاكرة المؤقتة للمتصفحات الشائعة لتحرير مساحة.", "قد يبطؤ فتح المواقع المعتادة مرة واحدة بعد التنظيف.", {
        problemIds: ["perf.disk_full"],
        provenance: { sources: [{ kind: "r2", ref: "توثيق مايكروسوفت: إدارة ملفات التخزين المؤقت", url: "https://learn.microsoft.com/windows/" }, { kind: "hypothesis", ref: "تقدير داخلي لحجم الذاكرة المؤقتة", url: "http://example.invalid/not-https" }], evidenceScore: 0.7 },
      }),
      state: "Approved", canary: 25, updatedAt: "2026-12-20T07:00:00Z",
      history: hist([null, "Proposed", "lab:9876543000/1", "2026-12-18T02:10:00Z"], ["InLab", "LabPassed", "lab:9876543100/1", "2026-12-19T03:00:00Z"], ["LabPassed", "Approved", ACTOR, "2026-12-19T09:00:00Z", 5], ["Approved", "Approved", ACTOR, "2026-12-20T07:00:00Z", 25]),
      labRuns: both(),
    },
    {
      def: base("recipe.perf.reduce_visual_effects", "تقليل المؤثرات البصرية", "تعطّل بعض المؤثرات البصرية على الأجهزة الضعيفة لتسريع الواجهة.", "يتغير مظهر النوافذ قليلاً.", {
        problemIds: ["perf.slow_ui"],
        provenance: { sources: [{ kind: "hypothesis", ref: "فرضية: أثر المؤثرات على الأجهزة بذاكرة 4 غيغابايت", url: null }], evidenceScore: null },
        verify: { metric: "ui.latency_ms", direction: "LowerIsBetter", threshold: 0.2 },
      }),
      state: "Proposed", canary: null, updatedAt: "2026-12-20T07:40:00Z",
      history: hist([null, "Proposed", "lab:9876543300/1", "2026-12-20T07:40:00Z"]),
      labRuns: [],
    },
    {
      def: base("recipe.perf.trim_ssd", "تحسين أداء القرص الصلب SSD", "تشغّل أمر التحسين المدمج لأقراص SSD لاستعادة سرعة الكتابة.", "تستغرق دقائق وقد تُبطئ الجهاز أثناء التنفيذ.", {
        problemIds: ["perf.disk_slow"],
        verify: { metric: "disk.write_mbps", direction: "HigherIsBetter", threshold: 0.1 },
        provenance: { sources: [{ kind: "r1", ref: "دليل Windows Storage", url: "https://learn.microsoft.com/windows-server/storage/" }], evidenceScore: 0.8 },
      }),
      state: "LabPassed", canary: null, updatedAt: "2026-12-20T07:50:00Z",
      history: hist([null, "Proposed", "lab:9876543400/1", "2026-12-19T07:40:00Z"], ["InLab", "LabPassed", "lab:9876543402/1", "2026-12-20T07:50:00Z"]),
      labRuns: both({ metric: { key: "disk.write_mbps", before: 180, after: 260, verdict: "Improved" } }),
    },
    {
      def: base("recipe.perf.stop_indexer_heavy", "إيقاف الفهرسة الثقيلة مؤقتاً", "توقف خدمة الفهرسة عندما تستهلك المعالج بشكل مستمر.", "يتأخر ظهور نتائج البحث في ويندوز.", { problemIds: ["perf.cpu_busy"], rollbackPolicy: "ask", verify: { metric: "cpu.busy_pct", direction: "LowerIsBetter", threshold: 0.15 } }),
      state: "Suspended", canary: null, updatedAt: "2026-12-20T08:10:00Z",
      history: hist([null, "Proposed", "lab:9876543000/1", "2026-12-17T02:10:00Z"], ["LabPassed", "Approved", ACTOR, "2026-12-18T09:00:00Z", 5], ["Approved", "Suspended", ACTOR, "2026-12-20T08:10:00Z"]),
      labRuns: both({ metric: { key: "cpu.busy_pct", before: 88, after: 31, verdict: "Improved" } }),
    },
    {
      def: base("recipe.perf.defrag_hdd", "إلغاء تجزئة القرص الصلب HDD", "تُعيد ترتيب ملفات القرص التقليدي لتسريع القراءة.", "تأخذ وقتاً طويلاً ولا تفيد أقراص SSD.", { problemIds: ["perf.disk_slow"], verify: { metric: "disk.read_mbps", direction: "HigherIsBetter", threshold: 0.1 } }),
      state: "Rejected", canary: null, updatedAt: "2026-12-19T12:00:00Z",
      history: hist([null, "Proposed", "lab:9876543000/1", "2026-12-17T02:10:00Z"], ["InLab", "Rejected", ACTOR, "2026-12-19T12:00:00Z"]),
      labRuns: [run("windows-2025", 0, false, { metric: { key: "disk.read_mbps", before: 100, after: 101, verdict: "NoChange" }, checks: { detect: "pass", apply: "pass", verify: "fail", rollback: "not_reversible", sideEffects: "pass" }, failureKey: "lab.verify_no_change" })],
    },
    {
      def: base("recipe.perf.clear_thumbnail_cache", "تنظيف ذاكرة الصور المصغّرة", "تحذف ذاكرة الصور المصغّرة القديمة لتحرير مساحة وإصلاح الأيقونات التالفة.", "تُعاد بناء الصور المصغّرة عند أول فتح للمجلدات.", { problemIds: ["perf.disk_full"] }),
      state: "Approved", canary: 5, updatedAt: "2026-12-20T08:30:00Z",
      history: hist([null, "Proposed", "lab:9876543000/1", "2026-12-18T02:10:00Z"], ["LabPassed", "Approved", ACTOR, "2026-12-20T08:30:00Z", 5]),
      labRuns: both(),
    },
  ];
}

export function mockRecipeStore() {
  const recs = seed();
  const find = (id: string, version: number) => {
    const r = recs.find((x) => x.def.id === id && x.def.version === version);
    if (!r) throw new ApiError(404, "الوصفة غير موجودة");
    return r;
  };
  const apply = (r: Rec, to: RecipeState, canary: number | null, reason: string, actor = ACTOR): TransitionResult => {
    const at = new Date().toISOString();
    r.history.push({ fromState: r.state, toState: to, canaryPercent: canary, actor, reason, at });
    r.state = to;
    r.canary = canary;
    r.updatedAt = at;
    return { state: r.state, canaryPercent: r.canary };
  };
  const guard = (r: Rec, confirmId: string, reason: string) => {
    if (confirmId !== r.def.id) throw new ApiError(400, "confirm_mismatch");
    if (reason.length < 1 || reason.length > 500) throw new ApiError(400, "invalid_reason");
  };
  const lastPassed = (r: Rec) => r.labRuns.length > 0 && r.labRuns.every((x) => x.passed);
  // محاكاة: الحزمة النشطة (الإصدار 8) تحوي كل وصفة Approved/Active، وإيقاف «من الوصفة» = كل وصفة Suspended لم يُرفع إيقافها.
  // الإيقاف من الوصفة يبقى حتى يُرفع صراحة (حتى بعد NeedsRetest أو إعادة الاعتماد)، كما في السيرفر.
  const fromRecipe = new Map<string, number>();
  for (const r of recs) if (r.state === "Suspended") fromRecipe.set(r.def.id, Math.max(r.def.version, fromRecipe.get(r.def.id) ?? 0));
  const suspensionItems = (manualIds: string[]): SuspensionItem[] => {
    const pack = new Map(recs.filter((r) => r.state === "Approved" || r.state === "Active").map((r) => [r.def.id, r.def.version]));
    return [...new Set([...fromRecipe.keys(), ...manualIds])].sort().map((id) => {
      const manual = manualIds.includes(id);
      const v = fromRecipe.get(id) ?? null;
      const inPack = pack.get(id) ?? null;
      const blockedBy = manual ? "manual_suspension" : v === null ? "not_recipe_suspension" : inPack !== null && inPack <= v ? "pack_contains_suspended_version" : null;
      return { recipeId: id, suspendedVersion: v, manual, packRecipeVersion: inPack, liftable: blockedBy === null, blockedBy };
    });
  };
  return {
    suspensions(manualIds: string[]): SuspensionsView {
      return { activePackVersion: 8, items: suspensionItems(manualIds) };
    },
    lift(id: string, req: LiftRequest, manualIds: string[]): LiftResult {
      if (req.confirmId !== id) throw new ApiError(400, "confirm_mismatch");
      if (req.reason.trim().length < 1 || req.reason.length > 500) throw new ApiError(400, "invalid_reason");
      const item = suspensionItems(manualIds).find((i) => i.recipeId === id);
      if (!item) throw new ApiError(409, "not_suspended");
      if (item.blockedBy) throw new ApiError(409, item.blockedBy);
      fromRecipe.delete(id);
      return { recipeId: id, lifted: true, packVersion: 8 };
    },
    list(): RecipeSummary[] {
      return recs.map((r) => {
        const latest = [...r.labRuns].sort((a, b) => b.at.localeCompare(a.at))[0];
        return {
          recipeId: r.def.id,
          version: r.def.version,
          state: r.state,
          canaryPercent: r.canary,
          titleAr: r.def.titleAr,
          updatedAt: r.updatedAt,
          latestLab: latest ? { passed: latest.passed, at: latest.at } : null,
        };
      });
    },
    get(id: string, version: number): RecipeDetail {
      const r = find(id, version);
      return structuredClone({
        definition: r.def,
        definitionSha256: sha(r.def.id),
        state: r.state,
        canaryPercent: r.canary,
        legacyEligible: LEGACY_IDS.includes(r.def.id) && r.def.version === 1,
        history: [...r.history].reverse(),
        labRuns: r.labRuns,
      });
    },
    transition(id: string, version: number, req: TransitionRequest): TransitionResult {
      const r = find(id, version);
      guard(r, req.confirmId, req.reason);
      const { to } = req;
      const ok = (r.state === "LabPassed" && to === "Approved") || (r.state === "Approved" && to === "Approved");
      if (ok) {
        if (to === "Approved" && !lastPassed(r)) throw new ApiError(409, "lab_not_passed");
        if (![5, 25, 100].includes(req.canaryPercent ?? 0)) throw new ApiError(400, "invalid_canary");
        return apply(r, "Approved", req.canaryPercent!, req.reason);
      }
      if (r.state === "Approved" && to === "Active") throw new ApiError(409, "field_stats_required");
      if ((r.state === "Approved" || r.state === "Active") && to === "Suspended") {
        fromRecipe.set(id, Math.max(version, fromRecipe.get(id) ?? 0));
        return apply(r, "Suspended", null, req.reason);
      }
      if (r.state === "Suspended" && to === "NeedsRetest") return apply(r, "NeedsRetest", null, req.reason);
      if (["Proposed", "InLab", "LabPassed", "NeedsRetest"].includes(r.state) && to === "Rejected") return apply(r, "Rejected", null, req.reason);
      throw new ApiError(409, "transition_not_allowed");
    },
    activateLegacy(id: string, version: number, req: LegacyRequest): TransitionResult {
      const r = find(id, version);
      guard(r, req.confirmId, req.reason);
      if (!LEGACY_IDS.includes(id) || version !== 1 || r.state !== "LabPassed") throw new ApiError(409, "transition_not_allowed");
      return apply(r, "Active", null, req.reason);
    },
    export(): RecipesExport {
      return {
        recipes: recs.filter((r) => r.state === "Approved" || r.state === "Active").map((r) => ({ ...structuredClone(r.def), status: r.state, ...(r.state === "Approved" ? { canaryPercent: r.canary } : {}) })),
        suspendedRecipeIds: recs.filter((r) => r.state === "Suspended").map((r) => r.def.id),
      };
    },
  };
}
