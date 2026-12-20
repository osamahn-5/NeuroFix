import "./style.css";
import { createApi } from "./api";
import { h } from "./dom";
import { recipeDetailPage, recipesPage } from "./views/recipes";
import { auditPage, flagsPage, killSwitches, overview, packsPage, results, type Page } from "./views/pages";

const api = createApi();
const routes: { id: string; label: string; page: Page }[] = [
  { id: "overview", label: "نظرة عامة", page: overview },
  { id: "kill", label: "مفاتيح الإيقاف", page: killSwitches },
  { id: "flags", label: "الأعلام", page: flagsPage },
  { id: "recipes", label: "الوصفات", page: recipesPage },
  { id: "packs", label: "الحزم", page: packsPage },
  { id: "results", label: "نتائج الإصلاحات", page: results },
  { id: "audit", label: "سجل التغييرات", page: auditPage },
];

async function render() {
  const hash = location.hash.slice(1) || "overview";
  const detail = /^recipe\/([^/]+)\/(\d+)$/.exec(hash);
  const id = detail ? "recipes" : hash;
  const found = routes.find((r) => r.id === id) ?? routes[0]!;
  const route = detail ? { ...found, page: recipeDetailPage(decodeURIComponent(detail[1]!), Number(detail[2])) } : found;
  const app = document.getElementById("app")!;
  const nav = h(
    "nav",
    { "aria-label": "الأقسام" },
    ...routes.map((r) => h("a", { href: `#${r.id}`, ...(r.id === route.id ? { "aria-current": "page" } : {}) }, r.label)),
  );
  const side = h(
    "aside",
    {},
    h("div", { class: "brand" }, h("b", {}, "نورو فيكس"), h("small", {}, "لوحة المطوّر")),
    nav,
    import.meta.env.MODE === "mock" ? h("p", { class: "mockbadge" }, "وضع تجريبي: بيانات وهمية") : null,
  );
  const main = h("main", {}, h("p", { class: "loading" }, "جارٍ التحميل…"));
  app.replaceChildren(side, main);
  try {
    main.replaceChildren(await route.page(api));
  } catch {
    main.replaceChildren(h("p", { class: "msg" }, "تعذّر تحميل البيانات. تحقّق من الاتصال ثم أعد المحاولة."));
  }
}

window.addEventListener("hashchange", render);
void render();
