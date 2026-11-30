"""Follow Fortnite's own log file and report match events.

Only reads FortniteGame.log (the game writes it for crash reports); never touches the game.
"""
import os
import threading
import time
from pathlib import Path

LOG = Path(os.environ.get("LOCALAPPDATA", "")) / "FortniteGame" / "Saved" / "Logs" / "FortniteGame.log"

# line fragment -> event name. The game logs that a sprite was picked up / extracted,
# but not which one.
MARKERS = {
    "current=InProgress": "match_start",
    "current=WaitingPostMatch": "match_end",
    "UFortGameInstance::ReturnToMainMenu()": "lobby",
    "Adding scene: UIScene_SpriteExtraction_AcquisitionToast": "pickup",
    "Adding scene: UIScene_SpriteExtraction_SuccessfulExtractionBanner": "extracted",
}


def classify(line):
    for frag, event in MARKERS.items():
        if frag in line:
            return event
    return None


class LogWatcher(threading.Thread):
    """Calls on_event(name) for each marker seen in lines written after start."""

    def __init__(self, on_event, path=LOG, poll=1.0):
        super().__init__(daemon=True, name="logwatch")
        self.on_event, self.path, self.poll = on_event, Path(path), poll
        self._stop = threading.Event()

    def stop(self):
        self._stop.set()

    def run(self):
        pos, ident, buf = None, None, b""
        while not self._stop.is_set():
            try:
                st = self.path.stat()
                cur = (st.st_ctime_ns,)
                if pos is None:  # first look: skip history
                    pos, ident = st.st_size, cur
                elif cur != ident or st.st_size < pos:  # game restarted -> new log file
                    pos, ident, buf = 0, cur, b""
                if st.st_size > pos:
                    with open(self.path, "rb") as f:
                        f.seek(pos)
                        chunk = f.read(st.st_size - pos)
                    pos += len(chunk)
                    buf += chunk
                    *lines, buf = buf.split(b"\n")
                    for raw in lines:
                        ev = classify(raw.decode("utf-8", "replace"))
                        if ev:
                            self.on_event(ev)
            except FileNotFoundError:
                pos, ident, buf = (0 if pos is not None else None), None, b""
            except OSError:
                pass
            self._stop.wait(self.poll)
