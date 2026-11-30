"""Storage, linking and the sync loop (no UI)."""
import json
import os
import threading
import time
from datetime import datetime
from pathlib import Path

from . import dpapi, epic, model

HOME = Path(os.environ.get("APPDATA", ".")) / "FortniteSpriteTracker"
CREDS = HOME / "device.bin"
STATE = HOME / "state.json"
HISTORY = HOME / "history.jsonl"
CATALOG_MAX_AGE = 6 * 3600


def _now():
    return datetime.now().isoformat(timespec="seconds")


# ---------- storage ----------

def load_creds():
    try:
        return json.loads(dpapi.unprotect(CREDS.read_bytes()))
    except FileNotFoundError:
        return None


def save_creds(creds):
    HOME.mkdir(parents=True, exist_ok=True)
    CREDS.write_bytes(dpapi.protect(json.dumps(creds).encode()))


def load_state():
    try:
        return json.loads(STATE.read_text(encoding="utf-8"))
    except (FileNotFoundError, ValueError):
        return {}


def save_state(state):
    HOME.mkdir(parents=True, exist_ok=True)
    tmp = STATE.with_suffix(".tmp")
    tmp.write_text(json.dumps(state, indent=1), encoding="utf-8")
    tmp.replace(STATE)


# ---------- linking ----------

class LinkCancelled(Exception):
    pass


def link_in_browser(open_page, cancelled=lambda: False):
    """Sign in through Epic's confirm page; nothing to copy. open_page(url) shows the page to the user.
    Blocks until the user confirms (or the request expires / cancelled() is true). Returns the display name."""
    req = epic.start_browser_login()
    open_page(req["verification_uri_complete"])
    deadline = time.monotonic() + int(req.get("expires_in", 600))
    interval = max(2, int(req.get("interval", 10)))
    switch = None
    while switch is None:
        for _ in range(interval * 4):
            if cancelled():
                raise LinkCancelled()
            time.sleep(0.25)
        if time.monotonic() > deadline:
            raise RuntimeError("The sign-in page expired. Press Sign in to try again.")
        switch = epic.poll_browser_login(req["device_code"])
    android = None
    try:
        android = epic.to_client(switch, epic.ANDROID, "Android client sign-in")
        creds = epic.create_device_auth(android)
        creds["displayName"] = creds.get("displayName") or switch.get("displayName")
    finally:
        epic.kill(android)
        epic.kill(switch)
    save_creds(creds)
    return creds.get("displayName") or creds["accountId"]


def unlink():
    """Delete the device auth on Epic's side and locally."""
    creds = load_creds()
    if creds:
        try:
            tok = epic.login_device(creds)
            try:
                epic.delete_device_auth(tok, creds["deviceId"])
            finally:
                epic.kill(tok)
        finally:
            CREDS.unlink(missing_ok=True)


# ---------- syncing ----------

class Tracker:
    """Reads the collection on demand; on_update(collection, changes, error) runs on the worker thread."""

    def __init__(self, on_update, reader=None):
        """reader: optional callable(module) -> (catalog, inventory_modules) replacing the Epic read
        (used to render saved files without an account)."""
        self.on_update = on_update
        self.reader = reader
        self.state = {} if reader else load_state()
        self._lock = threading.Lock()
        self._timers = []
        self.collection = None
        self.last_sync = None

    @property
    def module(self):
        return self.state.get("activeModule") or model.DATA["activeModule"]

    def _catalog(self, sess, module):
        cache = self.state.setdefault("catalogs", {}).get(module)
        if cache and time.time() - cache["at"] < CATALOG_MAX_AGE:
            return cache["data"]
        start = (cache or {}).get("version") or model.DATA["modules"].get(module, {}).get("catalogVersion", 1)
        found = epic.read_catalog(sess.pc, module, start)
        if not found:
            return (cache or {}).get("data", {})
        ver, data = found
        self.state["catalogs"][module] = {"version": ver, "at": time.time(), "data": data}
        return data

    def sync(self, reason="manual"):
        if not self._lock.acquire(blocking=False):
            return  # a sync is already running
        try:
            module = self.module
            if self.reader:
                catalog, inventory = self.reader(module)
            else:
                creds = load_creds()
                if not creds:
                    self.on_update(self.collection, [], "Not linked: right-click → Link Epic account")
                    return
                with epic.Session(creds) as sess:
                    inventory = epic.read_inventory(sess.eos, sess.account_id, [module])
                    catalog = self._catalog(sess, module)
                    unknown = [r for m in inventory for r in (m.get("counts") or {})
                               if r != model.CURRENCY and r not in catalog]
                    if unknown:  # something new shipped: refresh the catalogue now
                        self.state["catalogs"][module]["at"] = 0
                        catalog = self._catalog(sess, module)
            col = model.build(module, catalog, inventory)
            prev = self.state.get("snapshot")
            changes = model.diff(prev, col)
            snap = model.snapshot(col)
            if self.reader:  # rendering saved files: never touch the real state/history
                self.collection, self.last_sync = col, datetime.now()
                self.on_update(col, changes, None)
                return
            if snap != prev:
                HOME.mkdir(parents=True, exist_ok=True)
                with HISTORY.open("a", encoding="utf-8") as f:
                    f.write(json.dumps({"at": _now(), "reason": reason, "owned": col.owned, "total": col.total,
                                        "changes": [t for _, t in changes], "snapshot": snap}) + "\n")
            if changes:
                self.state["lastChanges"] = {"at": _now(), "items": changes}
            self.state["snapshot"] = snap
            save_state(self.state)
            self.collection, self.last_sync = col, datetime.now()
            self.on_update(col, changes, None)
        except epic.EpicError as e:
            msg = str(e)
            if "device_auth" in e.code or e.code.endswith("invalid_grant") or "account_not_found" in e.code:
                msg = "Sign-in rejected (device auth removed?): right-click → Link Epic account"
            self.on_update(self.collection, [], msg)
        except Exception as e:  # network down etc.
            self.on_update(self.collection, [], f"{type(e).__name__}: {e}")
        finally:
            self._lock.release()

    def sync_async(self, reason="manual", delay=0.0):
        t = threading.Timer(delay, self.sync, kwargs={"reason": reason})
        t.daemon = True
        t.start()
        self._timers = [x for x in self._timers if x.is_alive()] + [t]

    def on_game_event(self, event):
        """Match end: Epic saves extractions server-side a little after the lobby loads."""
        if event == "lobby":
            self.sync_async("after match", delay=20)
            self.sync_async("after match (late)", delay=120)


class LiveWatch:
    """In-match inventory polling: does Epic record a pickup before extraction?

    Keeps one signed-in session for the match, re-reads the relic inventory shortly after
    every pickup toast and once a minute, and reports relics that were not in the account
    before the match. Every read is appended to live.jsonl (evidence for how the backend
    behaves mid-match). on_found(list[Sprite]) runs on the worker thread.
    """

    LIVE_LOG = HOME / "live.jsonl"
    PERIOD = 60

    def __init__(self, tracker, on_found):
        self.tracker, self.on_found = tracker, on_found
        self._sess = None
        self._baseline = {}
        self._reported = set()
        self._active = threading.Event()
        self._wake = threading.Event()
        self._lock = threading.Lock()
        self._last_event = None

    def event(self, ev):
        self._last_event = (ev, _now())
        if ev == "match_start" and not self.tracker.reader:
            self._baseline = {k: v.get("c", 0) for k, v in
                              (self.tracker.state.get("snapshot") or {}).get("sprites", {}).items()}
            self._reported = set()
            self._active.set()
            threading.Thread(target=self._loop, daemon=True, name="livewatch").start()
        elif ev in ("match_end", "lobby"):
            self._active.clear()
            self._wake.set()
        elif ev == "pickup" and self._active.is_set():
            for d in (4, 15):
                t = threading.Timer(d, self._wake.set)
                t.daemon = True
                t.start()

    def _read(self):
        creds = load_creds()
        if not creds:
            return None
        for attempt in (1, 2):
            try:
                if self._sess is None:
                    self._sess = epic.Session(creds).__enter__()
                return epic.read_inventory(self._sess.eos, self._sess.account_id, [self.tracker.module])
            except epic.EpicError as e:
                self._close()
                if e.status != 401 or attempt == 2:
                    raise
        return None

    def _close(self):
        if self._sess:
            self._sess.__exit__(None, None, None)
            self._sess = None

    def _loop(self):
        with self._lock:  # one loop per match
            try:
                while self._active.is_set():
                    self._wake.clear()
                    try:
                        inv = self._read()
                    except Exception as e:
                        self._log({"error": str(e)})
                        inv = None
                    if inv is not None:
                        counts = next((m.get("counts", {}) for m in inv
                                       if m.get("moduleId", "").split(":")[0] == self.tracker.module), {})
                        changed = {k: [self._baseline.get(k, 0), v] for k, v in counts.items()
                                   if k != model.CURRENCY and v != self._baseline.get(k, 0)}
                        self._log({"changed": changed, "dust": counts.get(model.CURRENCY)})
                        new = [k for k in changed if not self._baseline.get(k) and k not in self._reported]
                        self._reported.update(new)
                        if new:
                            col = model.build(self.tracker.module, {}, inv)
                            self.on_found([s for s in col.sprites if s.relic_id in new])
                    self._wake.wait(self.PERIOD)
            finally:
                self._close()

    def _log(self, rec):
        HOME.mkdir(parents=True, exist_ok=True)
        with self.LIVE_LOG.open("a", encoding="utf-8") as f:
            f.write(json.dumps({"at": _now(), "lastEvent": self._last_event, **rec}) + "\n")


class PickupReminder:
    """Tracks 'picked up a sprite but not extracted yet' from log events.

    Ignores the toast the game shows right after match start (the equipped sprite) and the
    one that follows an extraction banner.
    """

    def __init__(self, clock=time.monotonic):
        self.clock = clock
        self.in_match = False
        self.pending = 0
        self._start = self._extracted = -1e9

    def event(self, ev):
        now = self.clock()
        if ev == "match_start":
            self.in_match, self.pending, self._start = True, 0, now
        elif ev in ("match_end", "lobby"):
            self.in_match, self.pending = False, 0
        elif ev == "extracted":
            self.pending, self._extracted = 0, now
        elif ev == "pickup" and self.in_match and now - self._start > 15 and now - self._extracted > 5:
            self.pending += 1
        return self.pending
