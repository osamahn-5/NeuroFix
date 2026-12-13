import { fileURLToPath } from "node:url";
import { cloudflareTest, readD1Migrations } from "@cloudflare/vitest-pool-workers";
import { defineConfig } from "vitest/config";

export default defineConfig(async () => {
  const migrations = await readD1Migrations(fileURLToPath(new URL("./migrations", import.meta.url)));
  return {
    plugins: [
      cloudflareTest({
        wrangler: { configPath: "./wrangler.jsonc" },
        miniflare: {
          // أسرار اختبار فقط (ليست أسراراً حقيقية)؛ مفاتيح التوقيع تُولَّد داخل الاختبارات.
          bindings: {
            TEST_MIGRATIONS: migrations,
            INSTALL_HMAC_KEY: "test-hmac-key-not-a-secret",
            ACCESS_AUD: "test-aud",
            ACCESS_TEAM_DOMAIN: "test.cloudflareaccess.com",
            TRUSTED_PUBLIC_KEYS: "{}",
            ADMIN_ORIGIN: "https://neurofix.test",
          },
        },
      }),
    ],
    test: { setupFiles: ["./test/apply-migrations.ts"] },
  };
});
