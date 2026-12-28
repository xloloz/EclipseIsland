-- Additive, latest-only, opt-in Eclipse presence: no IP, machine names, input,
-- game names, or report IDs. Existing licensing and history tables are unchanged.
CREATE TABLE IF NOT EXISTS owner_tester_presence (
  license_id TEXT PRIMARY KEY REFERENCES licenses(id) ON DELETE CASCADE,
  generation INTEGER NOT NULL,
  app_version TEXT NOT NULL,
  app_state TEXT NOT NULL CHECK(app_state IN ('online','idle')),
  last_seen_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS owner_tester_presence_seen
ON owner_tester_presence(last_seen_at);
-- Keep presence out of a revoked or reset license's next device generation.
CREATE TRIGGER IF NOT EXISTS owner_tester_presence_invalidate
AFTER UPDATE OF generation,revoked,device_public_key ON licenses
WHEN NEW.generation<>OLD.generation OR NEW.revoked<>0 OR NEW.device_public_key IS NULL
BEGIN
  DELETE FROM owner_tester_presence WHERE license_id=NEW.id;
END;
