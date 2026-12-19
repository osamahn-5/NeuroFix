// نقطة الدخول عند النشر: السيرفر + ملفات لوحة المطوّر الثابتة تحت /dash/.
import app from "../src/index";
// @ts-expect-error ملف مولَّد وقت النشر
import assets from "./dash-assets.generated.js";

const SECURITY_HEADERS: Record<string, string> = {
  "Content-Security-Policy":
    "default-src 'self'; script-src 'self'; style-src 'self' https://fonts.googleapis.com; font-src https://fonts.gstatic.com; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'",
  "X-Content-Type-Options": "nosniff",
  "Referrer-Policy": "no-referrer",
  "X-Frame-Options": "DENY",
  "Cache-Control": "no-store",
};

export default {
  fetch(request: Request, env: unknown, ctx: ExecutionContext): Response | Promise<Response> {
    const url = new URL(request.url);
    if (url.pathname === "/dash") return Response.redirect(new URL("/dash/", url).toString(), 301);
    if (url.pathname.startsWith("/dash/")) {
      if (request.method !== "GET" && request.method !== "HEAD") return new Response(null, { status: 405 });
      const key = url.pathname === "/dash/" ? "/dash/index.html" : url.pathname;
      const a = (assets as Record<string, { type: string; body: string }>)[key];
      if (!a) return new Response("غير موجود", { status: 404, headers: SECURITY_HEADERS });
      return new Response(request.method === "HEAD" ? null : a.body, { headers: { ...SECURITY_HEADERS, "Content-Type": a.type } });
    }
    return app.fetch(request, env as never, ctx);
  },
};
