import type { AdminApi } from "../api";
import { ApiError } from "../api";
import { h, toast } from "../dom";
import {
  ACTION_LABELS,
  LIFT_BLOCK_LABELS,
  LIFT_RULE_AR,
  canLift,
  describeSuspension,
  CANARY_CHOICES,
  CHECK_LABELS,
  LEVEL_LABELS,
  ROLLBACK_POLICY_LABELS,
  SOURCE_KIND_LABELS,
  STATE_TONE,
  VERDICT_LABELS,
  actionReady,
  allowedActions,
  approveReady,
  describeForEach,
  describePrecondition,
  describeStepArgs,
  fmtCanary,
  fmtNumber,
  fmtPercent,
  formatDate,
  ltr,
  needsRetestIds,
  safeSourceUrl,
  shortCommit,
  stateLabel,
  type RecipeAction,
} from "../logic";
import type { CanaryPercent, LabRun, LiftBlock, RecipeDetail, RecipeState, SuspensionItem, SuspensionsView } from "../types";

type Page = (api: AdminApi) => Promise<HTMLElement>;

const errText = (e: unknown) => {
  if (!(e instanceof ApiError)) return "تعذّر الاتصال بالخادم.";
  const known: Record<string, string> = {
    confirm_mismatch: "المعرّف المكتوب لا يطابق معرّف الوصفة.",
    transition_not_allowed: "هذا الانتقال غير مسموح من الحالة الحالية.",
    lab_not_passed: "لم تجتز الوصفة المختبر بعد.",
    field_stats_required: "النشر الكامل يحتاج نتائج ميدانية (المرحلة 6) ولا يتوفر الآن.",
    state_changed: "تغيّرت حالة الوصفة قبل تنفيذ طلبك. حدّث الصفحة وأعد المحاولة.",
    invalid_reason: "السبب إلزامي (حتى 500 حرف).",
    invalid_canary: "اختر نسبة Canary صالحة: 5٪ أو 25٪ أو 100٪.",
    invalid_body: "الطلب غير صالح.",
    not_found: "الوصفة غير موجودة.",
    ...LIFT_BLOCK_LABELS,
  };
  return known[e.message] ?? `تعذّر تنفيذ الطلب (${e.status}).`;
};

const pill = (state: RecipeState) => h("span", { class: `pill ${STATE_TONE[state]}` }, stateLabel(state));
const head = (title: string, sub: string) => h("header", { class: "page-head" }, h("h1", {}, title), h("p", { class: "sub" }, sub));
const idCode = (id: string) => h("code", {}, id);

/** ينزّل ملفاً نصياً من المتصفح (بلا innerHTML). */
function download(name: string, text: string) {
  const url = URL.createObjectURL(new Blob([text], { type: "application/json" }));
  const a = h("a", { href: url, download: name });
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

// ───── صفحة قائمة الوصفات ─────

export const recipesPage: Page = async (api) => {
  const rows = await api.listRecipes();
  const sus = await api.listSuspensions();
  const retest = needsRetestIds(rows);
  const alertBox =
    retest.length > 0
      ? h(
          "div",
          { class: "alert amber", role: "alert" },
          h("strong", {}, `${retest.length === 1 ? "وصفة واحدة تحتاج" : `${ltr(String(retest.length))} وصفات تحتاج`} إعادة اختبار`),
          h("p", {}, "فشلت نتيجة مختبر حديثة من الفرع الرئيسي. لا إيقاف تلقائي: راجع الوصفة وقرّر إيقافها أو انتظار نجاح الاختبار التالي."),
          h("ul", {}, ...retest.map((id) => h("li", {}, h("a", { href: `#recipe/${id}/${rows.find((r) => r.recipeId === id)!.version}` }, idCode(id))))),
        )
      : null;

  const tbody = h("tbody", {});
  for (const r of rows) {
    tbody.append(
      h(
        "tr",
        {},
        h("td", {}, h("strong", {}, r.titleAr), idCode(r.recipeId)),
        h("td", { class: "num" }, ltr(`v${r.version}`)),
        h("td", {}, pill(r.state)),
        h("td", { class: "num" }, fmtCanary(r.canaryPercent)),
        h(
          "td",
          {},
          r.latestLab
            ? h("span", { class: r.latestLab.passed ? "pill green" : "pill red" }, r.latestLab.passed ? "نجح" : "فشل")
            : h("span", { class: "pill muted" }, "لا نتائج"),
          r.latestLab ? h("small", {}, ` ${formatDate(r.latestLab.at)}`) : null,
        ),
        h("td", {}, h("small", {}, formatDate(r.updatedAt))),
        h("td", {}, h("a", { class: "btn", href: `#recipe/${r.recipeId}/${r.version}` }, "مراجعة")),
      ),
    );
  }

  const exportBtn = h("button", {
    class: "btn primary",
    onclick: async () => {
      try {
        const data = await api.exportRecipes();
        download("export.json", JSON.stringify(data, null, 2));
        toast("نُزّل ملف export.json.");
      } catch (e) {
        toast(errText(e), "err");
      }
    },
  }, "تصدير للحزمة");

  return h(
    "section",
    {},
    head("الوصفات", "لا تصل وصفة إلى الأجهزة إلا بعد اجتياز المختبر واعتمادك، ثم توقيع الحزمة ورفعها."),
    alertBox,
    suspensionsPanel(api, sus),
    h(
      "div",
      { class: "panel" },
      h("table", {}, h("thead", {}, h("tr", {}, ...["الوصفة", "الإصدار", "الحالة", "Canary", "آخر مختبر", "آخر تحديث", ""].map((t) => h("th", {}, t)))), tbody),
    ),
    h(
      "div",
      { class: "panel" },
      h("h2", {}, "تصدير الوصفات المعتمدة إلى الحزمة"),
      h("p", { class: "sub" }, "ينزّل الملف الوصفات المعتمدة والمنشورة وقائمة الوصفات الموقوفة. بعد التنزيل اتبع الخطوات على جهازك (التوقيع يتم على جهازك فقط، والخادم لا يوقّع أبداً):"),
      h(
        "ol",
        { class: "steps" },
        h("li", {}, "ادمج الوصفات في الحزمة: ", h("code", {}, "PackSigner recipes --pack pack.json --from export.json")),
        h("li", {}, "ارفع رقم إصدار الحزمة: ", h("code", {}, "PackSigner bump")),
        h("li", {}, "وقّع الحزمة بمفتاحك: ", h("code", {}, "PackSigner sign")),
        h("li", {}, "ارفع ", h("code", {}, "pack.json"), " و", h("code", {}, "pack.sig"), " من صفحة «الحزم» ثم فعّلها."),
      ),
      exportBtn,
    ),
  );
};

// ───── إيقافات الوصفات على الأجهزة ورفعها الصريح ─────

function suspensionsPanel(api: AdminApi, v: SuspensionsView): HTMLElement {
  const lift = async (i: SuspensionItem) => {
    const r = await liftDialog(i);
    if (!r) return;
    try {
      await api.liftSuspension(i.recipeId, { reason: r, confirmId: i.recipeId });
      toast("رُفع الإيقاف وسُجّل في السجل. تعود الوصفة إلى الأجهزة خلال دقيقة تقريباً وفق الحزمة النشطة.");
      location.reload();
    } catch (e) {
      toast(errText(e), "err");
    }
  };
  const tbody = h("tbody", {});
  for (const i of v.items) {
    tbody.append(
      h(
        "tr",
        {},
        h("td", {}, idCode(i.recipeId)),
        h("td", {}, h("small", {}, describeSuspension(i))),
        h(
          "td",
          {},
          canLift(i)
            ? h("button", { class: "btn", onclick: () => void lift(i) }, "رفع الإيقاف")
            : h("small", {}, i.blockedBy ? LIFT_BLOCK_LABELS[i.blockedBy as LiftBlock] ?? i.blockedBy : "—"),
        ),
      ),
    );
  }
  return h(
    "div",
    { class: "panel" },
    h("h2", {}, "إيقافات الوصفات على الأجهزة"),
    h("p", { class: "sub" }, LIFT_RULE_AR),
    h("p", { class: "sub" }, v.activePackVersion === null ? "لا توجد حزمة نشطة." : `الحزمة النشطة: الإصدار ${v.activePackVersion}`),
    v.items.length === 0
      ? h("p", { class: "sub" }, "لا توجد وصفات موقوفة على الأجهزة.")
      : h("table", {}, h("thead", {}, h("tr", {}, ...["الوصفة", "الحالة", ""].map((t) => h("th", {}, t)))), tbody),
  );
}

/** تأكيد رفع الإيقاف: سبب إلزامي + كتابة معرّف الوصفة حرفياً. يعيد السبب أو null. */
function liftDialog(i: SuspensionItem): Promise<string | null> {
  return new Promise((resolve) => {
    const dlg = h("dialog", { class: "confirm wide" });
    const reason = h("textarea", { rows: "3", maxlength: "500", "aria-label": "السبب" });
    const typed = h("input", { type: "text", dir: "ltr", autocomplete: "off", spellcheck: "false", "aria-label": "معرّف الوصفة للتأكيد" });
    const ok = h("button", { class: "btn primary", disabled: true }, "رفع الإيقاف");
    const sync = () => {
      ok.disabled = !actionReady({ reason: reason.value, typedId: typed.value }, i.recipeId);
    };
    const done = (v: string | null) => {
      dlg.close();
      dlg.remove();
      resolve(v);
    };
    reason.addEventListener("input", sync);
    typed.addEventListener("input", sync);
    ok.addEventListener("click", () => done(reason.value.trim()));
    dlg.append(
      h("h2", {}, "رفع الإيقاف"),
      h("p", {}, "ستعود الأجهزة إلى تنفيذ هذه الوصفة وفق الحزمة الموقّعة النشطة خلال دقيقة تقريباً. تأكد أن الحزمة النشطة لا تحوي الإصدار الموقوف (يتحقق الخادم من ذلك أيضاً)."),
      h("p", {}, describeSuspension(i)),
      h("label", {}, "السبب (إلزامي)", reason),
      h("label", {}, h("span", {}, "للتأكيد اكتب معرّف الوصفة حرفياً: ", idCode(i.recipeId)), typed),
      h("div", { class: "row" }, ok, h("button", { class: "btn", onclick: () => done(null) }, "إلغاء")),
    );
    dlg.addEventListener("cancel", () => done(null));
    document.body.append(dlg);
    dlg.showModal();
    reason.focus();
  });
}

// ───── نافذة الإجراء (تأكيد مكتوب + سبب + نسبة Canary عند الحاجة) ─────

interface ActionResult {
  canary: CanaryPercent | null;
  reason: string;
}

function actionDialog(opts: {
  recipeId: string;
  action: RecipeAction;
  currentCanary: number | null;
}): Promise<ActionResult | null> {
  const { recipeId, action } = opts;
  const needsCanary = action === "approve" || action === "changeCanary";
  const danger = action === "reject" || action === "suspend";
  const intro: Record<RecipeAction, string> = {
    approve: "ستصل الوصفة إلى نسبة من الأجهزة المشاركة فقط (Canary). تُرفع النسبة تدريجياً: 5% ثم 25% ثم 100%. لا يتم شيء على الأجهزة حتى توقّع الحزمة وترفعها.",
    changeCanary: "تغيير النسبة يغيّر عدد الأجهزة التي تشملها الوصفة بعد نشر الحزمة التالية.",
    reject: "الرفض نهائي ولا يمكن التراجع عنه.",
    suspend: "ستتوقف الوصفة على كل الأجهزة خلال دقيقة تقريباً (مفتاح إيقاف فوري).",
    unsuspend: "ستنتقل الوصفة إلى «تحتاج إعادة اختبار». يبقى إيقاف الأجهزة قائماً، ولا يُرفع تلقائياً حتى لو اعتُمدت من جديد: ارفعه صراحة من «إيقافات الوصفات على الأجهزة» في صفحة الوصفات.",
    activateLegacy: "وصفة قديمة من المرحلة 1 اجتازت المختبر: ستُفعَّل مباشرة لكل الأجهزة بلا Canary. هذا مسموح للوصفات الخمس القديمة فقط.",
  };
  return new Promise((resolve) => {
    let canary: CanaryPercent | null = needsCanary && opts.currentCanary && (CANARY_CHOICES as number[]).includes(opts.currentCanary) ? (opts.currentCanary as CanaryPercent) : null;
    const dlg = h("dialog", { class: "confirm wide" });
    const reason = h("textarea", { rows: "3", maxlength: "500", "aria-label": "السبب" });
    const typed = h("input", { type: "text", dir: "ltr", autocomplete: "off", spellcheck: "false", "aria-label": "معرّف الوصفة للتأكيد" });
    const ok = h("button", { class: danger ? "btn danger" : "btn primary", disabled: true }, ACTION_LABELS[action]);
    const sync = () => {
      const f = { canary, reason: reason.value, typedId: typed.value };
      ok.disabled = !(needsCanary ? approveReady(f, recipeId) : actionReady(f, recipeId));
    };
    const done = (v: ActionResult | null) => {
      dlg.close();
      dlg.remove();
      resolve(v);
    };
    const choices = h("fieldset", { class: "choices" }, h("legend", {}, "نسبة Canary"));
    for (const c of CANARY_CHOICES) {
      choices.append(
        h(
          "label",
          { class: "radio" },
          h("input", {
            type: "radio",
            name: "canary",
            value: String(c),
            ...(canary === c ? { checked: true } : {}),
            onchange: () => {
              canary = c;
              sync();
            },
          }),
          ltr(`${c}%`),
        ),
      );
    }
    reason.addEventListener("input", sync);
    typed.addEventListener("input", sync);
    ok.addEventListener("click", () => done({ canary, reason: reason.value.trim() }));
    dlg.append(
      h("h2", {}, ACTION_LABELS[action]),
      h("p", {}, intro[action]),
      ...(needsCanary ? [choices] : []),
      h("label", {}, "السبب (إلزامي)", reason),
      h("label", {}, h("span", {}, "للتأكيد اكتب معرّف الوصفة حرفياً: ", idCode(recipeId)), typed),
      h("div", { class: "row" }, ok, h("button", { class: "btn", onclick: () => done(null) }, "إلغاء")),
    );
    dlg.addEventListener("cancel", () => done(null));
    document.body.append(dlg);
    dlg.showModal();
    reason.focus();
  });
}

// ───── شاشة الاعتماد ─────

function checkPill(c: string) {
  const tone = c === "pass" ? "green" : c === "fail" ? "red" : "muted";
  return h("span", { class: `pill ${tone}` }, CHECK_LABELS[c as keyof typeof CHECK_LABELS] ?? c);
}

function labTable(runs: LabRun[]) {
  if (runs.length === 0) return h("p", { class: "sub" }, "لا توجد نتائج مختبر بعد.");
  const tbody = h("tbody", {});
  for (const r of runs) {
    tbody.append(
      h(
        "tr",
        {},
        h("td", {}, h("code", {}, r.image)),
        h("td", {}, h("code", {}, shortCommit(r.appCommit))),
        h("td", {}, checkPill(r.checks.detect)),
        h("td", {}, checkPill(r.checks.apply)),
        h("td", {}, checkPill(r.checks.verify)),
        h("td", {}, checkPill(r.checks.rollback)),
        h("td", {}, checkPill(r.checks.sideEffects)),
        h(
          "td",
          { class: "num" },
          h("code", {}, r.metric.key),
          h("small", {}, `${fmtNumber(r.metric.before)} ← ${fmtNumber(r.metric.after)} · ${VERDICT_LABELS[r.metric.verdict] ?? r.metric.verdict}`),
        ),
        h("td", {}, h("small", {}, formatDate(r.at))),
        h("td", {}, r.passed ? h("span", { class: "pill green" }, "ناجحة") : h("span", { class: "pill red" }, "فاشلة"), r.failureKey ? h("code", {}, r.failureKey) : null),
      ),
    );
  }
  return h(
    "div",
    { class: "scroll" },
    h(
      "table",
      {},
      h("thead", {}, h("tr", {}, ...["الصورة", "الإيداع", "اكتشاف", "تنفيذ", "تحقق", "تراجع", "آثار جانبية", "القياس (قبل ← بعد)", "التاريخ", "النتيجة"].map((t) => h("th", {}, t)))),
      tbody,
    ),
  );
}

function sourceItem(s: { kind: string; ref: string; url: string | null }) {
  const safe = safeSourceUrl(s.url);
  return h(
    "li",
    {},
    h("span", { class: "pill muted" }, SOURCE_KIND_LABELS[s.kind] ?? s.kind),
    " ",
    safe ? h("a", { href: safe, rel: "noopener noreferrer", target: "_blank" }, s.ref) : s.ref,
    s.url && !safe ? h("small", {}, " (رابط غير آمن: لا يُعرض كرابط)") : null,
  );
}

function section(title: string, ...body: (Node | string | null)[]) {
  return h("div", { class: "panel" }, h("h2", {}, title), ...body);
}

export function recipeDetailPage(id: string, version: number): Page {
  return async (api) => {
    const d: RecipeDetail = await api.getRecipe(id, version);
    const def = d.definition;
    const latest = [...d.labRuns].sort((a, b) => b.at.localeCompare(a.at))[0];
    const computed = latest?.computed ?? null;

    const run = async (action: RecipeAction) => {
      const r = await actionDialog({ recipeId: def.id, action, currentCanary: d.canaryPercent });
      if (!r) return;
      try {
        if (action === "activateLegacy") {
          await api.activateLegacyRecipe(def.id, def.version, { reason: r.reason, confirmId: def.id });
        } else {
          const to: RecipeState =
            action === "approve" || action === "changeCanary" ? "Approved" : action === "suspend" ? "Suspended" : action === "unsuspend" ? "NeedsRetest" : "Rejected";
          await api.transitionRecipe(def.id, def.version, { to, ...(r.canary ? { canaryPercent: r.canary } : {}), reason: r.reason, confirmId: def.id });
        }
        toast("تم تنفيذ الإجراء وسُجّل في السجل.");
        location.reload();
      } catch (e) {
        toast(errText(e), "err");
      }
    };
    const buttons = allowedActions(d.state, d.legacyEligible).map((a) =>
      h("button", { class: a === "reject" || a === "suspend" ? "btn danger" : a === "approve" || a === "activateLegacy" ? "btn primary" : "btn", onclick: () => void run(a) }, ACTION_LABELS[a]),
    );

    const stepsList = h("ol", { class: "steps" });
    for (const s of def.steps) {
      stepsList.append(
        h(
          "li",
          {},
          h("code", {}, s.brickId),
          describeForEach(s) ? h("small", {}, describeForEach(s)) : null,
          ...describeStepArgs(s).map((a) => h("code", { class: "arg" }, a)),
        ),
      );
    }
    const pre = def.preconditions ?? [];
    const history = h("tbody", {});
    for (const e of d.history) {
      history.append(
        h(
          "tr",
          {},
          h("td", {}, h("small", {}, formatDate(e.at))),
          h("td", {}, e.fromState ? stateLabel(e.fromState) : "—", " ← ", h("strong", {}, stateLabel(e.toState)), e.canaryPercent ? ` (${fmtCanary(e.canaryPercent)})` : ""),
          h("td", {}, h("code", {}, e.actor)),
          h("td", {}, e.reason ?? "—"),
        ),
      );
    }

    return h(
      "section",
      {},
      h("a", { class: "back", href: "#recipes" }, "→ كل الوصفات"),
      head(def.titleAr, ""),
      h(
        "div",
        { class: "meta" },
        pill(d.state),
        h("span", {}, "Canary: ", fmtCanary(d.canaryPercent)),
        idCode(def.id),
        h("span", {}, ltr(`v${def.version}`)),
        h("code", { title: "بصمة التعريف SHA-256" }, d.definitionSha256.slice(0, 16)),
      ),
      d.state === "NeedsRetest" ? h("div", { class: "alert amber", role: "alert" }, "فشلت نتيجة مختبر حديثة لهذه الوصفة. لم يُوقَف شيء تلقائياً؛ راجع النتائج أدناه.") : null,
      section("الإجراءات", buttons.length ? h("div", { class: "row" }, ...buttons) : h("p", { class: "sub" }, "لا إجراءات متاحة في هذه الحالة.")),
      section("الشرح", h("p", {}, def.explanationAr)),
      section("المخاطر", h("p", {}, def.risksAr)),
      section(
        "الأدلة (الشروط المسبقة)",
        pre.length ? h("ul", {}, ...pre.map((p) => h("li", {}, describePrecondition(p)))) : h("p", { class: "sub" }, "لا شروط مسبقة: تُختار الوصفة عند وجود سبب مطابق."),
        h("small", {}, `الأسباب المرتبطة: ${(def.problemIds ?? []).join("، ")}`),
      ),
      section("الخطوات", stepsList),
      section(
        "المستوى والصلاحيات (من آخر نتيجة مختبر)",
        computed
          ? h("p", {}, `المستوى: ${LEVEL_LABELS[computed.level] ?? computed.level} · ${computed.requiresAdmin ? "تحتاج صلاحيات مدير" : "بلا صلاحيات مدير"} · `, h("code", {}, computed.brickIds.join("، ")))
          : h("p", { class: "sub" }, "لا نتيجة مختبر بعد؛ لا يمكن حساب المستوى."),
        h("p", {}, `سياسة التراجع: ${ROLLBACK_POLICY_LABELS[def.rollbackPolicy] ?? def.rollbackPolicy} · التحقق: `, h("code", {}, def.verify.metric), ` · الحد الأدنى للتحسّن ${fmtPercent(def.verify.threshold)}`),
      ),
      section("المصادر", (def.provenance?.sources ?? []).length ? h("ul", {}, ...def.provenance!.sources.map(sourceItem)) : h("p", { class: "sub" }, "لا مصادر.")),
      section("نتائج المختبر", labTable(d.labRuns)),
      section(
        "سجل الحالات",
        h("table", {}, h("thead", {}, h("tr", {}, ...["التاريخ", "الانتقال", "الفاعل", "السبب"].map((t) => h("th", {}, t)))), history),
      ),
    );
  };
}
