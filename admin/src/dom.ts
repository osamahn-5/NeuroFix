type Child = Node | string | null | undefined | false;

/** مساعد صغير لإنشاء عناصر DOM بأمان (textContent فقط، لا innerHTML). */
export function h<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  attrs: Record<string, string | boolean | ((e: Event) => void)> = {},
  ...children: Child[]
): HTMLElementTagNameMap[K] {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (typeof v === "function") el.addEventListener(k.replace(/^on/, ""), v);
    else if (v === true) el.setAttribute(k, "");
    else if (v !== false) el.setAttribute(k, v);
  }
  for (const c of children) if (c) el.append(c);
  return el;
}

/** نافذة تأكيد؛ تعيد true عند الموافقة. */
export function confirmDialog(message: string, okLabel: string, danger = false): Promise<boolean> {
  return new Promise((resolve) => {
    const dlg = h("dialog", { class: "confirm" });
    const done = (v: boolean) => {
      dlg.close();
      dlg.remove();
      resolve(v);
    };
    dlg.append(
      h("p", {}, message),
      h(
        "div",
        { class: "row" },
        h("button", { class: danger ? "btn danger" : "btn primary", onclick: () => done(true) }, okLabel),
        h("button", { class: "btn", onclick: () => done(false), autofocus: true }, "إلغاء"),
      ),
    );
    dlg.addEventListener("cancel", () => done(false));
    document.body.append(dlg);
    dlg.showModal();
  });
}

export function toast(text: string, kind: "ok" | "err" = "ok") {
  const t = h("div", { class: `toast ${kind}`, role: "status" }, text);
  document.body.append(t);
  setTimeout(() => t.remove(), 4000);
}
