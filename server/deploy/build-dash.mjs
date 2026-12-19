// يولّد dash-assets.generated.js من ناتج بناء لوحة المطوّر (admin/dist) لتُخدم من نفس الـWorker تحت /dash/.
// اللوحة نفسها محمية بـ Cloudflare Access على المسار /dash (وواجهتها /admin).
import { readFileSync, readdirSync, statSync, writeFileSync } from "node:fs";
import { join, relative } from "node:path";
const dist = process.argv[2];
const types = { ".html": "text/html; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".css": "text/css; charset=utf-8", ".svg": "image/svg+xml" };
const out = {};
const walk = d => { for (const f of readdirSync(d)) { const p = join(d, f); if (statSync(p).isDirectory()) walk(p); else { const ext = f.slice(f.lastIndexOf(".")); if (!types[ext]) continue; out["/dash/" + relative(dist, p).replaceAll("\\", "/")] = { type: types[ext], body: readFileSync(p, "utf8") }; } } };
walk(dist);
writeFileSync(new URL("./dash-assets.generated.js", import.meta.url), "export default " + JSON.stringify(out) + ";\n");
console.log(Object.keys(out).join("\n"));
