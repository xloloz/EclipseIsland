from pathlib import Path
import sqlite3,re
db=sqlite3.connect(":memory:")
db.executescript("""
PRAGMA foreign_keys=ON;
CREATE TABLE licenses(id TEXT PRIMARY KEY, device_public_key TEXT, expires_at INTEGER, revoked INTEGER DEFAULT 0, generation INTEGER DEFAULT 0);
INSERT INTO licenses VALUES ('old','pub',9999999999,0,1);
INSERT INTO licenses VALUES ('unused',NULL,9999999999,0,1);
""")
migration=Path("licensing/owner-tester-presence.sql").read_text()
db.executescript(migration)
db.executescript(migration)
assert db.execute("SELECT * FROM owner_tester_presence").fetchall()==[]
worker=Path("diagnostics/eclipse-licensing-worker.mjs").read_text()
upsert=re.search(r'`(INSERT INTO owner_tester_presence.*?RETURNING license_id)`',worker,re.S).group(1)
def pulse(id="old",g=1,pub="pub",now=100,status="online",version="6.1.8.46"):
    return db.execute(upsert,(version,status,now,id,now,g,pub)).fetchone()
assert pulse()==("old",)
assert pulse(now=200,status="idle",version="6.1.8.45")==("old",)
assert db.execute("SELECT * FROM owner_tester_presence").fetchall()==[("old",1,"6.1.8.45","idle",200)]
assert pulse(now=150) is None
assert pulse(id="unused") is None
assert pulse(pub="bad") is None
db.execute("UPDATE licenses SET expires_at=150 WHERE id='old'")
assert pulse(now=300) is None
db.execute("UPDATE licenses SET expires_at=9999999999 WHERE id='old'")
db.execute("UPDATE licenses SET generation=2,device_public_key=NULL WHERE id='old'")
assert db.execute("SELECT * FROM owner_tester_presence").fetchall()==[]
assert pulse() is None
db.execute("UPDATE licenses SET device_public_key='new' WHERE id='old'")
assert pulse(g=2,pub="new")==("old",)
db.execute("UPDATE licenses SET revoked=1 WHERE id='old'")
assert db.execute("SELECT * FROM owner_tester_presence").fetchall()==[]
assert pulse(g=2,pub="new") is None
print("PASS: actual Worker SQL against SQLite: additive idempotent migration, latest-only row, stale update guard, activated device, expiry, device reset, revocation.")
