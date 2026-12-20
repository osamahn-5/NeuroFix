import type { AdminApi } from "../api";
import { ApiError } from "../api";
import { confirmDialog, h, toast } from "../dom";
import { FLAG_LABELS, KNOWN_BRICKS } from "../known";
import {
  actionLabel,
  confirmMessage,
  formatCount,
  formatDate,
  formatRatio,
  ltr,
  validatePackFiles,
  withBrickSuspended,
  withFlag,
} from "../logic";
import type { Outcome } from "../types";

export type Page = (api: AdminApi) => Promise<HTMLElement>;

const OUTCOMES: { key: Outcome; label: string; color: string }[] = [
  { key: "improved", label: "تحسّن", color: "var(--green)" },
  { key: "no_change", label: "بلا تغيّر", color: "var(--muted)" },
  { key: "inconclusive", label: "غير حاسم", color: "var(--blue)" },
  { key: "worse", label: "ساء", color: "var(--amber)" },
  { key: "failed", label: "فشل", color: "var(--red)" },
  { key: "rolled_back", label: "تراجع", color: "var(--red)" },
];

const errText = (e: unknown) => {
  if (!(e instanceof ApiError)) return "تعذّر الاتصال بالخادم.";
  // الحزمة فيها وصفة لا تطابق حالتها المعتمدة على السيرفر: نعرض المعرّفات لتصحيح export.json ثم إعادة التوقيع.
  if (e.message === "recipe_state_mismatch") {
    return `رُفضت الحزمة: وصفات لا تطابق حالتها المعتمدة على الخادم (${e.recipeIds.join("، ")}). صدّر الوصفات من جديد ثم وقّع الحزمة.`;
  }
  return `تعذّر تنفيذ الطلب (${e.status}): ${e.message}`;
};

function head(title: string, sub: string) {
  return h("header", { class: "page-head" }, h("h1", {}, title), h("p", { class: "sub" }, sub));
}

export const overview: Page = async (api) => {
  const [o, packs, flags] = await Promise.all([api.overview(), api.listPacks(), api.getFlags()]);
  const active = packs.find((p) => p.active);
  const suspendedCount = flags.suspended.brickIds.length + flags.suspended.recipeIds.length;
  const numeric = OUTCOMES.map((x) => ({ ...x, v: typeof o.outcomes[x.key] === "number" ? (o.outcomes[x.key] as number) : 0 }));
  const total = numeric.reduce((s, x) => s + x.v, 0);
  const bar = h("div", { class: "bar", role: "img", "aria-label": "توزيع نتائج الإصلاحات" });
  for (const x of numeric) {
    if (x.v > 0) bar.append(h("span", { style: `flex:${x.v};background:${x.color}`, title: `${x.label}: ${formatRatio(x.v, total)}` }));
  }
  const legend = h("ul", { class: "legend" });
  for (const x of OUTCOMES) {
    legend.append(
      h(
        "li",
        {},
        h("i", { style: `background:${x.color}` }),
        h("span", {}, x.label),
        h("b", {}, formatCount(o.outcomes[x.key])),
        h("small", {}, formatRatio(o.outcomes[x.key], total)),
      ),
    );
  }
  const builds = h("table", {}, h("thead", {}, h("tr", {}, h("th", {}, "بناء ويندوز"), h("th", {}, "الأجهزة المُبلِغة"))), h("tbody", {}));
  for (const b of o.windowsBuilds) builds.tBodyAdd(b.build, formatCount(b.devices));
  return h(
    "section",
    {},
    head("نظرة عامة", "أرقام مجمّعة؛ كل مجموعة أقل من 5 أجهزة تظهر «أقل من 5»."),
    h(
      "div",
      { class: "stats" },
      stat("التثبيتات", formatCount(o.installs)),
      stat("أجهزة أرسلت نتائج", formatCount(o.reportingDevices)),
      stat("الحزمة الفعّالة", active ? ltr(`v${active.version}`) : "لا توجد"),
      stat("عناصر موقوفة", String(suspendedCount), suspendedCount > 0 ? "amber" : ""),
    ),
    h("div", { class: "panel" }, h("h2", {}, "نتائج الإصلاحات المقيسة"), bar, legend),
    h("div", { class: "panel" }, h("h2", {}, "إصدارات ويندوز"), builds),
  );
};

declare global {
  interface HTMLTableElement {
    tBodyAdd(...cells: string[]): void;
  }
}
HTMLTableElement.prototype.tBodyAdd = function (...cells: string[]) {
  this.tBodies[0]!.append(h("tr", {}, ...cells.map((c) => h("td", {}, c))));
};

function stat(label: string, value: string, tone = "") {
  return h("div", { class: `stat ${tone}` }, h("span", { class: "k" }, label), h("strong", {}, value));
}

export const killSwitches: Page = async (api) => {
  let state = await api.getFlags();
  const list = h("div", { class: "list" });
  const render = () => {
    list.replaceChildren();
    const known = new Set(KNOWN_BRICKS.map((b) => b.id));
    const unknown = state.suspended.brickIds.filter((id) => !known.has(id)).map((id) => ({ id, title: id, hint: "لبنة غير معروفة للوحة" }));
    for (const b of [...KNOWN_BRICKS, ...unknown]) {
      const off = state.suspended.brickIds.includes(b.id);
      const btn = h(
        "button",
        {
          class: off ? "btn" : "btn danger",
          onclick: async () => {
            if (!(await confirmDialog(confirmMessage(b.id, b.title, !off), off ? "إعادة التفعيل" : "إيقاف", !off))) return;
            try {
              state = await api.setFlags(withBrickSuspended(state, b.id, !off));
              toast(off ? "أُعيد التفعيل." : "تم الإيقاف.");
              render();
            } catch (e) {
              toast(errText(e), "err");
            }
          },
        },
        off ? "إعادة التفعيل" : "إيقاف",
      );
      list.append(
        h(
          "div",
          { class: "item" },
          h("div", {}, h("strong", {}, b.title), h("code", {}, b.id), h("small", {}, b.hint)),
          h("span", { class: `pill ${off ? "red" : "green"}` }, off ? "موقوفة" : "تعمل"),
          btn,
        ),
      );
    }
  };
  render();
  return h("section", {}, head("مفاتيح الإيقاف", "الإيقاف يصل إلى الأجهزة خلال دقيقة تقريباً، ويرفض التطبيق أي خطة تحتوي اللبنة."), list);
};

export const flagsPage: Page = async (api) => {
  let state = await api.getFlags();
  const list = h("div", { class: "list" });
  const render = () => {
    list.replaceChildren();
    for (const [k, v] of Object.entries(state.flags)) {
      const label = FLAG_LABELS[k] ?? k;
      list.append(
        h(
          "div",
          { class: "item" },
          h("div", {}, h("strong", {}, label), h("code", {}, k)),
          h("span", { class: `pill ${v ? "green" : "muted"}` }, v ? "مفعّل" : "معطّل"),
          h(
            "button",
            {
              class: "btn",
              onclick: async () => {
                if (!(await confirmDialog(`${v ? "تعطيل" : "تفعيل"} «${label}» لكل الأجهزة؟`, v ? "تعطيل" : "تفعيل", v))) return;
                try {
                  state = await api.setFlags(withFlag(state, k, !v));
                  toast("حُفظ التعديل.");
                  render();
                } catch (e) {
                  toast(errText(e), "err");
                }
              },
            },
            v ? "تعطيل" : "تفعيل",
          ),
        ),
      );
    }
  };
  render();
  return h(
    "section",
    {},
    head("الأعلام", `أدنى إصدار للتطبيق: ${state.minAppVersion} · مدة الصلاحية في الجهاز: ${state.ttlSeconds} ثانية.`),
    list,
  );
};

const readFile = (f: File | undefined) => (f ? f.text() : Promise.resolve(null));

export const packsPage: Page = async (api) => {
  const packs = await api.listPacks();
  const packIn = h("input", { type: "file", accept: ".json,application/json", id: "pack-file" });
  const sigIn = h("input", { type: "file", accept: ".sig,.json,application/json", id: "sig-file" });
  const msg = h("p", { class: "msg", role: "alert" });
  const uploadBtn = h("button", { class: "btn primary" }, "رفع الحزمة");
  uploadBtn.addEventListener("click", async () => {
    const [p, s] = [await readFile(packIn.files?.[0]), await readFile(sigIn.files?.[0])];
    const check = validatePackFiles(p, s);
    if (!check.ok) {
      msg.textContent = check.error ?? "";
      return;
    }
    msg.textContent = "";
    if (!(await confirmDialog(`سيُرفع الإصدار ${check.version} (المفتاح ${check.keyId}). يتحقق الخادم من التوقيع قبل القبول.`, "رفع", false))) return;
    try {
      const r = await api.uploadPack(p!, s!);
      toast(`قُبلت الحزمة v${r.version}. فعّلها من القائمة لتصل إلى الأجهزة.`);
      location.reload();
    } catch (e) {
      msg.textContent = errText(e);
    }
  });
  const tbody = h("tbody", {});
  for (const p of packs) {
    tbody.append(
      h(
        "tr",
        {},
        h("td", {}, ltr(`v${p.version}`)),
        h("td", {}, formatDate(p.createdAt)),
        h("td", {}, h("code", {}, p.keyId)),
        h(
          "td",
          {},
          p.active
            ? h("span", { class: "pill green" }, "الأحدث")
            : h(
                "button",
                {
                  class: "btn",
                  onclick: async () => {
                    if (!(await confirmDialog(`ستصبح الحزمة v${p.version} هي الأحدث على كل الأجهزة. تذكّر أن الأجهزة لا تقبل رجوعاً لرقم أقل؛ للإرجاع ارفع إصداراً جديداً بمحتوى قديم.`, "تفعيل", false))) return;
                    try {
                      await api.activatePack(p.version);
                      toast("فُعّلت الحزمة.");
                      location.reload();
                    } catch (e) {
                      toast(errText(e), "err");
                    }
                  },
                },
                "تفعيل",
              ),
        ),
      ),
    );
  }
  return h(
    "section",
    {},
    head("الحزم", "ارفع pack.json مع pack.sig الناتج عن أداة التوقيع على جهازك. لا تُقبل حزمة بلا توقيع."),
    h(
      "div",
      { class: "panel" },
      h("h2", {}, "رفع حزمة جديدة"),
      h("div", { class: "fields" }, h("label", { for: "pack-file" }, "ملف pack.json", packIn), h("label", { for: "sig-file" }, "ملف pack.sig", sigIn)),
      uploadBtn,
      msg,
    ),
    h(
      "div",
      { class: "panel" },
      h("h2", {}, "الحزم المرفوعة"),
      h("table", {}, h("thead", {}, h("tr", {}, ...["الإصدار", "تاريخ الرفع", "المفتاح", "الحالة"].map((t) => h("th", {}, t)))), tbody),
    ),
  );
};

export const results: Page = async (api) => {
  const rows = await api.byBrick();
  const title = (id: string) => KNOWN_BRICKS.find((b) => b.id === id)?.title ?? id;
  const tbody = h("tbody", {});
  for (const r of rows) {
    tbody.append(
      h(
        "tr",
        {},
        h("td", {}, h("strong", {}, title(r.id)), h("code", {}, r.id)),
        h("td", {}, r.windowsBuild),
        h("td", { class: "num" }, formatCount(r.n)),
        h("td", { class: "num" }, formatRatio(r.improved, r.n)),
        h("td", { class: "num" }, formatRatio(r.rolledBack, r.n)),
      ),
    );
  }
  return h(
    "section",
    {},
    head("نتائج الإصلاحات", "لكل لبنة وبناء ويندوز. النسبة لا تظهر إن قلّ عدد الأجهزة عن 5."),
    h(
      "div",
      { class: "panel" },
      h("table", {}, h("thead", {}, h("tr", {}, ...["اللبنة", "بناء ويندوز", "عدد التنفيذات", "نسبة التحسّن", "نسبة التراجع"].map((t) => h("th", {}, t)))), tbody),
    ),
  );
};

export const auditPage: Page = async (api) => {
  const entries = await api.audit();
  const tbody = h("tbody", {});
  for (const a of entries) {
    tbody.append(h("tr", {}, h("td", {}, formatDate(a.at)), h("td", {}, h("code", {}, a.actor)), h("td", {}, actionLabel(a.action)), h("td", {}, a.detail)));
  }
  return h(
    "section",
    {},
    head("سجل التغييرات", "كل تعديل من هذه اللوحة يُسجَّل باسم صاحبه."),
    h("div", { class: "panel" }, h("table", {}, h("thead", {}, h("tr", {}, ...["الوقت", "المستخدم", "الإجراء", "التفاصيل"].map((t) => h("th", {}, t)))), tbody)),
  );
};
