-- Additive migration for the existing Eclipse licensing D1 database.
-- No pre-migration activation dates are inferred or backfilled.
CREATE TABLE IF NOT EXISTS owner_tester_activity (
  license_id TEXT PRIMARY KEY REFERENCES licenses(id),
  first_observed_at INTEGER NOT NULL,
  last_verified_at INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS owner_license_events (
  event_id INTEGER PRIMARY KEY AUTOINCREMENT,
  license_id TEXT NOT NULL REFERENCES licenses(id),
  event_type TEXT NOT NULL,
  occurred_at INTEGER NOT NULL,
  generation INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS owner_license_events_by_license
ON owner_license_events(license_id, occurred_at DESC, event_id DESC);

CREATE TRIGGER IF NOT EXISTS owner_license_created AFTER INSERT ON licenses
BEGIN
  INSERT INTO owner_license_events(license_id,event_type,occurred_at,generation)
  VALUES(NEW.id,'created',unixepoch(),NEW.generation);
END;
CREATE TRIGGER IF NOT EXISTS owner_license_verified AFTER UPDATE OF device_public_key ON licenses
WHEN NEW.device_public_key IS NOT NULL AND NEW.revoked=0 AND NEW.expires_at>unixepoch()
BEGIN
  INSERT INTO owner_tester_activity(license_id,first_observed_at,last_verified_at)
  VALUES(NEW.id,unixepoch(),unixepoch())
  ON CONFLICT(license_id) DO UPDATE SET last_verified_at=excluded.last_verified_at
  WHERE excluded.last_verified_at-owner_tester_activity.last_verified_at>=300
     OR OLD.device_public_key IS NOT NEW.device_public_key;
END;
CREATE TRIGGER IF NOT EXISTS owner_license_activated AFTER UPDATE OF device_public_key ON licenses
WHEN OLD.device_public_key IS NULL AND NEW.device_public_key IS NOT NULL AND NEW.revoked=0
BEGIN
  INSERT INTO owner_license_events(license_id,event_type,occurred_at,generation)
  VALUES(NEW.id,'device linked',unixepoch(),NEW.generation);
END;
CREATE TRIGGER IF NOT EXISTS owner_license_renewed AFTER UPDATE OF expires_at ON licenses
WHEN NEW.expires_at>OLD.expires_at
BEGIN
  INSERT INTO owner_license_events(license_id,event_type,occurred_at,generation)
  VALUES(NEW.id,'renewed',unixepoch(),NEW.generation);
END;
CREATE TRIGGER IF NOT EXISTS owner_license_reset AFTER UPDATE OF generation ON licenses
WHEN NEW.generation>OLD.generation AND NEW.revoked=0 AND NEW.device_public_key IS NULL
BEGIN
  INSERT INTO owner_license_events(license_id,event_type,occurred_at,generation)
  VALUES(NEW.id,'device reset',unixepoch(),NEW.generation);
END;
CREATE TRIGGER IF NOT EXISTS owner_license_revoked AFTER UPDATE OF revoked ON licenses
WHEN OLD.revoked=0 AND NEW.revoked=1
BEGIN
  INSERT INTO owner_license_events(license_id,event_type,occurred_at,generation)
  VALUES(NEW.id,'revoked',unixepoch(),NEW.generation);
END;
CREATE TRIGGER IF NOT EXISTS owner_license_renamed AFTER UPDATE OF username ON licenses
WHEN OLD.username IS NOT NEW.username
BEGIN
  INSERT INTO owner_license_events(license_id,event_type,occurred_at,generation)
  VALUES(NEW.id,'username changed',unixepoch(),NEW.generation);
END;
