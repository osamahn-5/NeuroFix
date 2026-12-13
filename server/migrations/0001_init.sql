-- أجهزة مثبّتة: معرّف عشوائي فقط، بلا أي بيانات شخصية.
CREATE TABLE installs (
  install_id TEXT PRIMARY KEY,
  created_at TEXT NOT NULL
);

-- القياس المجهول: الحقول المسموحة فقط (الخطة، القيود العامة).
CREATE TABLE telemetry_events (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  install_id TEXT NOT NULL,
  app_version TEXT NOT NULL,
  pack_version INTEGER NOT NULL,
  windows_build INTEGER NOT NULL,
  arch TEXT NOT NULL,
  hardware_class TEXT NOT NULL,
  problem_signature TEXT,
  recipe_id TEXT,
  brick_ids TEXT NOT NULL DEFAULT '[]',
  recipe_version INTEGER,
  metric_key TEXT,
  before_value REAL,
  after_value REAL,
  outcome TEXT NOT NULL,
  at_day TEXT NOT NULL
);
CREATE INDEX idx_telemetry_recipe ON telemetry_events(recipe_id, windows_build);
CREATE INDEX idx_telemetry_build ON telemetry_events(windows_build);

CREATE TABLE packs (
  version INTEGER PRIMARY KEY,
  created_at TEXT NOT NULL,
  key_id TEXT NOT NULL,
  r2_key TEXT NOT NULL,
  active INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE audit_log (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  at TEXT NOT NULL,
  actor_email TEXT NOT NULL,
  action TEXT NOT NULL,
  details_json TEXT NOT NULL
);

-- عدّاد معدّل: حدث/جهاز/يوم.
CREATE TABLE rate_counters (
  install_id TEXT NOT NULL,
  day TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (install_id, day)
);
