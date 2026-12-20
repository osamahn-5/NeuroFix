-- م3: الوصفات ودورة الاعتماد ونتائج المختبر.
-- المحفّزات أدناه دفاع ثانٍ تحت منطق التطبيق (src/recipes.ts): حتى لو أخطأ الكود لا تُكسر القواعد.

CREATE TABLE recipes (
  recipe_id TEXT NOT NULL CHECK (length(recipe_id) BETWEEN 1 AND 80),
  version INTEGER NOT NULL CHECK (version >= 1),
  definition_json TEXT NOT NULL,
  definition_sha256 TEXT NOT NULL CHECK (length(definition_sha256) = 64),
  state TEXT NOT NULL CHECK (state IN ('Proposed','InLab','LabPassed','Approved','Active','Suspended','Rejected','NeedsRetest')),
  canary_percent INTEGER NULL CHECK (canary_percent IN (5, 25, 100)),
  created_at TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  PRIMARY KEY (recipe_id, version),
  -- نسبة Canary موجودة مع Approved فقط، وإلزامية معها.
  CHECK ((state = 'Approved') = (canary_percent IS NOT NULL))
);

CREATE TABLE recipe_state_history (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  recipe_id TEXT NOT NULL,
  version INTEGER NOT NULL,
  from_state TEXT NULL,
  to_state TEXT NOT NULL,
  canary_percent INTEGER NULL,
  actor TEXT NOT NULL,
  reason TEXT NULL,
  at TEXT NOT NULL
);
CREATE INDEX idx_recipe_history ON recipe_state_history(recipe_id, version, id);

CREATE TABLE lab_runs (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  recipe_id TEXT NOT NULL,
  version INTEGER NOT NULL,
  definition_sha256 TEXT NOT NULL,
  image TEXT NOT NULL CHECK (image IN ('windows-2022','windows-2025')),
  app_commit TEXT NOT NULL,
  run_ref TEXT NOT NULL,
  passed INTEGER NOT NULL CHECK (passed IN (0, 1)),
  checks_json TEXT NOT NULL,
  metric_json TEXT NOT NULL,
  computed_json TEXT NOT NULL,
  failure_key TEXT NULL,
  at TEXT NOT NULL
);
CREATE INDEX idx_lab_runs_recipe ON lab_runs(recipe_id, version, image, id);

-- رموز OIDC المستعملة (منع إعادة الاستخدام).
CREATE TABLE lab_token_uses (
  jti TEXT PRIMARY KEY,
  at TEXT NOT NULL
);

-- ───── سجلات للإضافة فقط ─────
CREATE TRIGGER recipe_history_no_update BEFORE UPDATE ON recipe_state_history
BEGIN SELECT RAISE(ABORT, 'append_only'); END;
CREATE TRIGGER recipe_history_no_delete BEFORE DELETE ON recipe_state_history
BEGIN SELECT RAISE(ABORT, 'append_only'); END;
CREATE TRIGGER lab_runs_no_update BEFORE UPDATE ON lab_runs
BEGIN SELECT RAISE(ABORT, 'append_only'); END;
CREATE TRIGGER lab_runs_no_delete BEFORE DELETE ON lab_runs
BEGIN SELECT RAISE(ABORT, 'append_only'); END;
CREATE TRIGGER audit_log_no_update BEFORE UPDATE ON audit_log
BEGIN SELECT RAISE(ABORT, 'append_only'); END;
CREATE TRIGGER audit_log_no_delete BEFORE DELETE ON audit_log
BEGIN SELECT RAISE(ABORT, 'append_only'); END;

-- ───── آلة الحالات على مستوى القاعدة ─────
-- كل وصفة تولد Proposed (من المختبر فقط).
CREATE TRIGGER recipes_insert_proposed BEFORE INSERT ON recipes
WHEN NEW.state <> 'Proposed'
BEGIN SELECT RAISE(ABORT, 'insert_must_be_proposed'); END;

-- التعريف ومفتاحه لا يتغيران أبداً (أي تغيير = إصدار جديد).
CREATE TRIGGER recipes_definition_immutable BEFORE UPDATE OF recipe_id, version, definition_json, definition_sha256 ON recipes
WHEN NEW.recipe_id IS NOT OLD.recipe_id OR NEW.version IS NOT OLD.version
  OR NEW.definition_json IS NOT OLD.definition_json OR NEW.definition_sha256 IS NOT OLD.definition_sha256
BEGIN SELECT RAISE(ABORT, 'definition_immutable'); END;

CREATE TRIGGER recipes_no_delete BEFORE DELETE ON recipes
BEGIN SELECT RAISE(ABORT, 'append_only'); END;

-- Approved فقط من LabPassed (اعتماد) أو Approved (تغيير النسبة).
CREATE TRIGGER recipes_approved_requires_labpassed BEFORE UPDATE OF state ON recipes
WHEN NEW.state = 'Approved' AND OLD.state NOT IN ('LabPassed', 'Approved')
BEGIN SELECT RAISE(ABORT, 'approved_requires_labpassed'); END;

-- Active فقط من Approved أو LabPassed (الوصفات القديمة).
CREATE TRIGGER recipes_active_requires_approved BEFORE UPDATE OF state ON recipes
WHEN NEW.state = 'Active' AND OLD.state NOT IN ('Approved', 'LabPassed')
BEGIN SELECT RAISE(ABORT, 'active_requires_approved'); END;

-- Rejected نهائية.
CREATE TRIGGER recipes_rejected_final BEFORE UPDATE OF state ON recipes
WHEN OLD.state = 'Rejected'
BEGIN SELECT RAISE(ABORT, 'rejected_is_final'); END;
