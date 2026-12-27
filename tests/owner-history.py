from pathlib import Path
import sqlite3, time
db = sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE licenses(id TEXT PRIMARY KEY,key_hash TEXT,username TEXT,device_public_key TEXT,expires_at INTEGER,revoked INTEGER DEFAULT 0,generation INTEGER DEFAULT 0);
INSERT INTO licenses VALUES ('old','hash','existing','pub',9999999999,0,0);
""")
db.execute("PRAGMA foreign_keys=ON")
migration = Path("licensing/owner-tester-history.sql").read_text()
db.executescript(migration)
db.executescript(migration)
assert not db.execute("SELECT * FROM owner_license_events").fetchall()
assert not db.execute("SELECT * FROM owner_tester_activity").fetchall()
db.execute("UPDATE licenses SET device_public_key='pub' WHERE id='old'")
assert db.execute("SELECT last_verified_at FROM owner_tester_activity WHERE license_id='old'").fetchone()[0] > 0
db.execute("INSERT INTO licenses VALUES ('new','hash','tester',NULL,9999999999,0,0)")
db.execute("UPDATE licenses SET device_public_key='public', username=COALESCE(username,'new') WHERE id='new'")
db.execute("UPDATE licenses SET device_public_key='public' WHERE id='new'")
db.execute("UPDATE licenses SET expires_at=expires_at+86400 WHERE id='new'")
db.execute("UPDATE licenses SET username='renamed' WHERE id='new'")
db.execute("UPDATE licenses SET device_public_key=NULL,generation=generation+1 WHERE id='new'")
db.execute("UPDATE licenses SET device_public_key='pub2' WHERE id='new'")
db.execute("UPDATE licenses SET revoked=1,generation=generation+1 WHERE id='new'")
events = [r[0] for r in db.execute("SELECT event_type FROM owner_license_events WHERE license_id='new' ORDER BY event_id")]
assert events == ['created','device linked','renewed','username changed','device reset','device linked','revoked'], events
assert db.execute("SELECT COUNT(*) FROM owner_tester_activity WHERE license_id='new'").fetchone()[0] == 1
print("D1-compatible SQLite migration: idempotence, no invented history, activation, renewal, reset, rename and revocation passed.")
