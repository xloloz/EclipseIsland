# Eclipse Island 6.1.8.46

- Optional live tester presence in Control Center → Security, disabled unless explicitly turned on.
- Sends a signed Eclipse app UI status and installed version every two minutes; no other app activity, input, device names, hardware data or diagnostic identity.
- Turning sharing off stops heartbeats and asynchronously clears the server record; failed deletion retries when connected.
- Owner Center shows online / idle / offline / unknown, version, update availability, last heartbeat, remaining license time and counts. Offline means no heartbeat for six minutes. Never-shared status is unknown.
- Existing licensing, signed update and anonymous report paths remain intact. The server migration and deployment are required before the client can report presence.
