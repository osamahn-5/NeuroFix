-- م3 (إصلاحات المراجعة الأمنية): مصدر كل إيقاف وصفة في KV، وتضييق محفّز Active.
-- لا يُعدَّل 0002؛ هذا الترحيل يضيف فقط.

-- مصدر كل معرّف في suspended.recipeIds (KV):
--   'recipe' = أضافه انتقال الوصفة إلى Suspended، مع أعلى إصدار أُوقف (version).
--   'manual' = أضافه المطوّر يدوياً من صفحة الأعلام (/admin/flags)؛ لا يرفعه إلا المطوّر من الصفحة نفسها.
-- معرّف في KV بلا أي صف هنا (أُضيف قبل هذا الترحيل) يُعامل كيدوي.
CREATE TABLE recipe_suspension_origins (
  recipe_id TEXT NOT NULL CHECK (length(recipe_id) BETWEEN 1 AND 80),
  origin TEXT NOT NULL CHECK (origin IN ('recipe', 'manual')),
  version INTEGER NULL,
  actor TEXT NOT NULL,
  at TEXT NOT NULL,
  PRIMARY KEY (recipe_id, origin),
  CHECK ((origin = 'recipe') = (version IS NOT NULL AND version >= 1))
);

-- Active: من Approved (المرحلة 6)، أو من LabPassed للوصفات الخمس القديمة بالإصدار 1 فقط
-- (مرآة transition() و LEGACY_RECIPE_IDS في src/recipe-schema.ts).
DROP TRIGGER recipes_active_requires_approved;
CREATE TRIGGER recipes_active_requires_approved_or_legacy BEFORE UPDATE OF state ON recipes
WHEN NEW.state = 'Active' AND NOT (
  OLD.state = 'Approved'
  OR (
    OLD.state = 'LabPassed' AND NEW.version = 1 AND NEW.recipe_id IN (
      'recipe.perf.clean_user_temp',
      'recipe.perf.clean_system_temp',
      'recipe.perf.disable_startup_user',
      'recipe.perf.disable_startup_machine',
      'recipe.perf.power_plan_balanced'
    )
  )
)
BEGIN SELECT RAISE(ABORT, 'active_requires_approved_or_legacy'); END;
