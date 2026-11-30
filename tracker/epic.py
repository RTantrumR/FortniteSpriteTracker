"""Epic Games account + Fortnite backend calls used by the tracker.

Linking: browser sign-in (device code, Switch client) -> exchange to the Android client -> device auth.
Token chain per sync (every session is killed afterwards, so none linger):
  device auth (Android client)  -> eg1 token
  exchange code                 -> eg1 token for fortnitePCGameClient (EOS only accepts this product)
  EOS external_auth             -> EOS token for Fortnite's live deployment
Sprites are "relics" in the magpie service; their catalogue is a game-service call.
"""
import base64
import json
import secrets
import urllib.error
import urllib.parse
import urllib.request

ANDROID = ("3f69e56c7649492c8cc29f1af08a8a12", "b51ee9cb12234f50a69efa67ef53812e")  # fortniteAndroidGameClient
PC = ("ec684b8c687f479fadea3cb2ad83f5c6", "e1f31c211f28413186262d37a13fc84d")  # fortnitePCGameClient
SWITCH = ("98f7e42c2e3a4f86a74eb43fbb41ed39", "0a2449a2-001a-451e-afec-3e812901c4d7")  # fortniteNewSwitchGameClient

ACCOUNT = "https://account-public-service-prod.ol.epicgames.com"
MCP = "https://fngw-mcp-gc-livefn.ol.epicgames.com"
MAGPIE = "https://fngw-svc-gc-livefn.ol.epicgames.com/api/magpie/v2"
EOS_AUTH = "https://api.epicgames.dev/auth/v1/oauth/token"
DEPLOYMENT = "62a9473a2dca46b29ccf17577fcf42d7"  # live-fn

USER_AGENT = "FortniteSpriteTracker/1.0"


class EpicError(Exception):
    def __init__(self, status, body, what):
        self.status, self.body = status, body
        msg = body.get("errorMessage") if isinstance(body, dict) else str(body)[:200]
        super().__init__(f"{what}: HTTP {status}: {msg}")

    @property
    def code(self):
        return self.body.get("errorCode", "") if isinstance(self.body, dict) else ""


def _http(method, url, headers=None, body=None, what="request", ok=(200,)):
    h = {"User-Agent": USER_AGENT, **(headers or {})}
    req = urllib.request.Request(url, data=body, method=method, headers=h)
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            status, raw = r.status, r.read()
    except urllib.error.HTTPError as e:
        status, raw = e.code, e.read()
    try:
        data = json.loads(raw) if raw else None
    except ValueError:
        data = raw.decode("utf-8", "replace")
    if status not in ok:
        raise EpicError(status, data, what)
    return data


def _basic(client):
    return "basic " + base64.b64encode(f"{client[0]}:{client[1]}".encode()).decode()


def _token(client, what, **form):
    return _http("POST", f"{ACCOUNT}/account/api/oauth/token",
                 {"Content-Type": "application/x-www-form-urlencoded", "Authorization": _basic(client)},
                 urllib.parse.urlencode({**form, "token_type": "eg1"}).encode(), what)


def start_browser_login():
    """Ask Epic for a browser sign-in request (OAuth device code; only the Switch client may).

    Returns verification_uri_complete (the page the user confirms on), device_code, interval, expires_in.
    """
    client = _http("POST", f"{ACCOUNT}/account/api/oauth/token",
                   {"Content-Type": "application/x-www-form-urlencoded", "Authorization": _basic(SWITCH)},
                   b"grant_type=client_credentials", "sign-in request")
    return _http("POST", f"{ACCOUNT}/account/api/oauth/deviceAuthorization",
                 {"Content-Type": "application/x-www-form-urlencoded",
                  "Authorization": f"bearer {client['access_token']}"},
                 b"prompt=login", "sign-in request")


def poll_browser_login(device_code):
    """The eg1 token once the user confirmed in the browser, None while still waiting."""
    try:
        return _token(SWITCH, "browser sign-in", grant_type="device_code", device_code=device_code)
    except EpicError as e:
        if e.code.endswith(("authorization_pending", "slow_down")):
            return None
        raise


def to_client(tok, client, what):
    """Same account on another client, via a one-time exchange code."""
    ex = _http("GET", f"{ACCOUNT}/account/api/oauth/exchange",
               {"Authorization": f"bearer {tok['access_token']}"}, what="exchange code")
    return _token(client, what, grant_type="exchange_code", exchange_code=ex["code"])


def login_device(creds):
    return _token(ANDROID, "sign-in with device auth", grant_type="device_auth",
                  account_id=creds["accountId"], device_id=creds["deviceId"], secret=creds["secret"])


def create_device_auth(tok):
    d = _http("POST", f"{ACCOUNT}/account/api/public/account/{tok['account_id']}/deviceAuth",
              {"Authorization": f"bearer {tok['access_token']}", "Content-Type": "application/json"},
              b"{}", "create device auth")
    return {"accountId": d["accountId"], "deviceId": d["deviceId"], "secret": d["secret"],
            "displayName": tok.get("displayName")}


def delete_device_auth(tok, device_id):
    _http("DELETE", f"{ACCOUNT}/account/api/public/account/{tok['account_id']}/deviceAuth/{device_id}",
          {"Authorization": f"bearer {tok['access_token']}"}, what="remove device auth", ok=(204, 200))


def to_pc_client(tok):
    return to_client(tok, PC, "PC client sign-in")


def eos_token(pc_tok):
    return _http("POST", EOS_AUTH,
                 {"Content-Type": "application/x-www-form-urlencoded", "Authorization": _basic(PC)},
                 urllib.parse.urlencode({
                     "grant_type": "external_auth",
                     "external_auth_type": "epicgames_access_token",
                     "external_auth_token": pc_tok["access_token"],
                     "deployment_id": DEPLOYMENT,
                     "nonce": secrets.token_hex(8),
                 }).encode(), "EOS sign-in")


def kill(tok):
    """End an eg1 session; best effort."""
    if not tok:
        return
    try:
        _http("DELETE", f"{ACCOUNT}/account/api/oauth/sessions/kill/{tok['access_token']}",
              {"Authorization": f"bearer {tok['access_token']}"}, what="sign-out", ok=(204, 200))
    except Exception:
        pass


def read_inventory(eos_tok, account_id, modules):
    """Relic inventory modules for the given module ids (list of dicts with counts/entitlementMetadata)."""
    flt = ",".join(f"{m}:*" for m in modules)
    url = (f"{MAGPIE}/deployment/{DEPLOYMENT}/domain/FN1/account/{account_id}"
           f"/workspace/default/linkMode/live/inventory?moduleFilters={urllib.parse.quote(flt)}&includeMetadata=true")
    data = _http("GET", url, {"Authorization": f"Bearer {eos_tok['access_token']}"}, what="sprite inventory")
    return data.get("inventory", []) if isinstance(data, dict) else []


def read_catalog(pc_tok, module, start_version, lookahead=6):
    """Newest catalogue version that answers, probing upward from start_version.

    Epic keeps older versions answering with stale content, so a 200 is not enough:
    keep climbing and use the highest version that answers. Returns (version, catalogue).
    """
    best, misses, ver = None, 0, max(1, int(start_version))
    while misses < lookahead:
        try:
            data = _http("GET", f"{MCP}/fortnite/api/game/v2/extractablerelics/{module}/{ver}/getBackendCatalog/",
                         {"Authorization": f"bearer {pc_tok['access_token']}"}, what="sprite catalogue")
            if isinstance(data, dict) and data:
                best, misses = (ver, data), 0
            else:
                misses += 1
        except EpicError as e:
            # Versions not published yet: 404/400 until late 2026, since then 500 processing_exception.
            if e.status not in (404, 400) and not e.code.endswith("processing_exception"):
                raise
            misses += 1
        ver += 1
    if best is None and start_version > 1:
        # Version went backwards (new module/season): search from the bottom once.
        return read_catalog(pc_tok, module, 1, lookahead=max(lookahead, 12))
    return best


class Session:
    """with Session(creds) as s: s.pc, s.eos, s.account_id -- signs out on exit."""

    def __init__(self, creds):
        self.creds = creds
        self.android = self.pc = self.eos = None

    def __enter__(self):
        try:
            self.android = login_device(self.creds)
            self.pc = to_pc_client(self.android)
            self.eos = eos_token(self.pc)
        except Exception:
            self.__exit__(None, None, None)
            raise
        self.account_id = self.android["account_id"]
        return self

    def __exit__(self, *exc):
        kill(self.pc)
        kill(self.android)
        self.android = self.pc = None
