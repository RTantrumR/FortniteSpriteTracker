using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace SpriteTracker
{
    public sealed class EpicError : Exception
    {
        public readonly int Status;
        public readonly object Body;

        public EpicError(int status, object body, string what) : base($"{what}: HTTP {status}: {Describe(body)}")
        {
            Status = status;
            Body = body;
        }

        static string Describe(object body)
        {
            var msg = J.Str(J.Get(body, "errorMessage"));
            if (msg != null || body is Dictionary<string, object>) return msg;
            var s = J.Str(body) ?? "";
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }

        public string Code => J.Str(J.Get(Body, "errorCode")) ?? "";
    }

    /// <summary>
    /// Epic account + Fortnite backend calls.
    /// Linking: browser sign-in (device code, Switch client) -> exchange to the Android client -> device auth.
    /// Per sync: device auth (Android) -> exchange code -> fortnitePCGameClient (EOS only accepts this product)
    /// -> EOS external_auth for Fortnite's live deployment. Sprites are "relics" in the magpie service.
    /// Tokens are the JSON objects Epic returns (access_token, account_id, displayName...).
    /// </summary>
    public static class Epic
    {
        public static readonly (string Id, string Secret) Android = ("3f69e56c7649492c8cc29f1af08a8a12", "b51ee9cb12234f50a69efa67ef53812e");
        public static readonly (string Id, string Secret) PC = ("ec684b8c687f479fadea3cb2ad83f5c6", "e1f31c211f28413186262d37a13fc84d");
        public static readonly (string Id, string Secret) Switch = ("98f7e42c2e3a4f86a74eb43fbb41ed39", "0a2449a2-001a-451e-afec-3e812901c4d7");

        const string Account = "https://account-public-service-prod.ol.epicgames.com";
        const string Mcp = "https://fngw-mcp-gc-livefn.ol.epicgames.com";
        const string Magpie = "https://fngw-svc-gc-livefn.ol.epicgames.com/api/magpie/v2";
        const string EosAuth = "https://api.epicgames.dev/auth/v1/oauth/token";
        const string Deployment = "62a9473a2dca46b29ccf17577fcf42d7";  // live-fn
        static readonly string UserAgent = "FortniteSpriteTracker/" + typeof(Epic).Assembly.GetName().Version.ToString(3);
        const string FormType = "application/x-www-form-urlencoded";

        static Epic()
        {
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        static object Http(string method, string url, Dictionary<string, string> headers, byte[] body, string what, params int[] ok)
        {
            if (ok.Length == 0) ok = new[] { 200 };
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.UserAgent = UserAgent;
            req.Timeout = req.ReadWriteTimeout = 30000;
            foreach (var h in headers ?? new Dictionary<string, string>())
            {
                if (h.Key == "Content-Type") req.ContentType = h.Value;
                else req.Headers[h.Key] = h.Value;
            }
            if (body != null || method == "POST")
            {
                body = body ?? new byte[0];
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            int status;
            string raw;
            try
            {
                using (var r = (HttpWebResponse)req.GetResponse()) { status = (int)r.StatusCode; raw = ReadAll(r); }
            }
            catch (WebException e) when (e.Response is HttpWebResponse r)
            {
                using (r) { status = (int)r.StatusCode; raw = ReadAll(r); }
            }
            object data;
            try { data = J.Parse(raw); }
            catch (Exception) { data = raw; }
            if (!ok.Contains(status)) throw new EpicError(status, data, what);
            return data;
        }

        static string ReadAll(HttpWebResponse r)
        {
            using (var s = r.GetResponseStream())
            using (var rd = new StreamReader(s, Encoding.UTF8))
                return rd.ReadToEnd();
        }

        static byte[] Form(params (string K, string V)[] kv) =>
            Encoding.ASCII.GetBytes(string.Join("&", kv.Select(p => Uri.EscapeDataString(p.K) + "=" + Uri.EscapeDataString(p.V ?? ""))));

        static string Basic((string Id, string Secret) c) => "basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(c.Id + ":" + c.Secret));
        static Dictionary<string, string> Bearer(object tok, string scheme = "bearer") =>
            new Dictionary<string, string> { ["Authorization"] = scheme + " " + J.Str(J.Get(tok, "access_token")) };

        static Dictionary<string, object> Token((string Id, string Secret) client, string what, params (string, string)[] form) =>
            J.D(Http("POST", Account + "/account/api/oauth/token",
                new Dictionary<string, string> { ["Content-Type"] = FormType, ["Authorization"] = Basic(client) },
                Form(form.Concat(new[] { ("token_type", "eg1") }).ToArray()), what));

        /// <summary>Browser sign-in request (OAuth device code; only the Switch client may start one).
        /// Returns verification_uri_complete (the page the user confirms on), device_code, interval, expires_in.</summary>
        public static Dictionary<string, object> StartBrowserLogin()
        {
            var client = J.D(Http("POST", Account + "/account/api/oauth/token",
                new Dictionary<string, string> { ["Content-Type"] = FormType, ["Authorization"] = Basic(Switch) },
                Form(("grant_type", "client_credentials")), "sign-in request"));
            var h = Bearer(client);
            h["Content-Type"] = FormType;
            return J.D(Http("POST", Account + "/account/api/oauth/deviceAuthorization", h, Form(("prompt", "login")), "sign-in request"));
        }

        /// <summary>The eg1 token once the user confirmed in the browser, null while still waiting.</summary>
        public static Dictionary<string, object> PollBrowserLogin(string deviceCode)
        {
            try { return Token(Switch, "browser sign-in", ("grant_type", "device_code"), ("device_code", deviceCode)); }
            catch (EpicError e) when (e.Code.EndsWith("authorization_pending") || e.Code.EndsWith("slow_down")) { return null; }
        }

        /// <summary>Same account on another client, via a one-time exchange code.</summary>
        public static Dictionary<string, object> ToClient(object tok, (string Id, string Secret) client, string what)
        {
            var ex = Http("GET", Account + "/account/api/oauth/exchange", Bearer(tok), null, "exchange code");
            return Token(client, what, ("grant_type", "exchange_code"), ("exchange_code", J.Str(J.Get(ex, "code"))));
        }

        public static Dictionary<string, object> LoginDevice(Dictionary<string, object> creds) =>
            Token(Android, "sign-in with device auth", ("grant_type", "device_auth"), ("account_id", J.Str(creds["accountId"])),
                ("device_id", J.Str(creds["deviceId"])), ("secret", J.Str(creds["secret"])));

        public static Dictionary<string, object> CreateDeviceAuth(object tok)
        {
            var h = Bearer(tok);
            h["Content-Type"] = "application/json";
            var d = Http("POST", $"{Account}/account/api/public/account/{J.Str(J.Get(tok, "account_id"))}/deviceAuth", h,
                Encoding.ASCII.GetBytes("{}"), "create device auth");
            return new Dictionary<string, object>
            {
                ["accountId"] = J.Get(d, "accountId"), ["deviceId"] = J.Get(d, "deviceId"), ["secret"] = J.Get(d, "secret"),
                ["displayName"] = J.Get(tok, "displayName"),
            };
        }

        public static void DeleteDeviceAuth(object tok, string deviceId) =>
            Http("DELETE", $"{Account}/account/api/public/account/{J.Str(J.Get(tok, "account_id"))}/deviceAuth/{deviceId}",
                Bearer(tok), null, "remove device auth", 204, 200);

        public static Dictionary<string, object> ToPcClient(object tok) => ToClient(tok, PC, "PC client sign-in");

        public static Dictionary<string, object> EosToken(object pcTok)
        {
            var nonce = new byte[8];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(nonce);
            return J.D(Http("POST", EosAuth,
                new Dictionary<string, string> { ["Content-Type"] = FormType, ["Authorization"] = Basic(PC) },
                Form(("grant_type", "external_auth"), ("external_auth_type", "epicgames_access_token"),
                    ("external_auth_token", J.Str(J.Get(pcTok, "access_token"))), ("deployment_id", Deployment),
                    ("nonce", BitConverter.ToString(nonce).Replace("-", "").ToLowerInvariant())), "EOS sign-in"));
        }

        /// <summary>End an eg1 session; best effort.</summary>
        public static void Kill(object tok)
        {
            if (tok == null) return;
            try
            {
                Http("DELETE", $"{Account}/account/api/oauth/sessions/kill/{J.Str(J.Get(tok, "access_token"))}", Bearer(tok), null,
                    "sign-out", 204, 200);
            }
            catch (Exception) { }
        }

        /// <summary>Relic inventory modules for the given module ids (counts / entitlementMetadata per module).</summary>
        public static object[] ReadInventory(object eosTok, string accountId, IEnumerable<string> modules)
        {
            var flt = string.Join(",", modules.Select(m => m + ":*"));
            var url = $"{Magpie}/deployment/{Deployment}/domain/FN1/account/{accountId}" +
                      $"/workspace/default/linkMode/live/inventory?moduleFilters={Uri.EscapeDataString(flt)}&includeMetadata=true";
            var data = Http("GET", url, Bearer(eosTok, "Bearer"), null, "sprite inventory");  // magpie wants a capital B
            return J.Arr(J.Get(data, "inventory")) ?? new object[0];
        }

        /// <summary>Newest catalogue version that answers, probing upward from startVersion. Epic keeps older versions
        /// answering with stale content, so a 200 is not enough: keep climbing and use the highest that answers.</summary>
        public static (int Version, Dictionary<string, object> Data)? ReadCatalog(object pcTok, string module, int startVersion, int lookahead = 6)
        {
            (int, Dictionary<string, object>)? best = null;
            int misses = 0, ver = Math.Max(1, startVersion);
            while (misses < lookahead)
            {
                try
                {
                    var data = J.D(Http("GET", $"{Mcp}/fortnite/api/game/v2/extractablerelics/{module}/{ver}/getBackendCatalog/",
                        Bearer(pcTok), null, "sprite catalogue"));
                    if (data != null && data.Count > 0) { best = (ver, data); misses = 0; }
                    else misses++;
                }
                catch (EpicError e)
                {
                    // Versions not published yet: 404/400 until late 2026, since then 500 processing_exception.
                    if (e.Status != 404 && e.Status != 400 && !e.Code.EndsWith("processing_exception")) throw;
                    misses++;
                }
                ver++;
            }
            if (best == null && startVersion > 1)  // version went backwards (new module/season): search from the bottom once
                return ReadCatalog(pcTok, module, 1, Math.Max(lookahead, 12));
            return best;
        }
    }

    /// <summary>using (var s = new EpicSession(creds)) { s.Pc, s.Eos, s.AccountId } -- signs out on dispose.</summary>
    public sealed class EpicSession : IDisposable
    {
        public Dictionary<string, object> AndroidTok, Pc, Eos;
        public readonly string AccountId;

        public EpicSession(Dictionary<string, object> creds)
        {
            try
            {
                AndroidTok = Epic.LoginDevice(creds);
                Pc = Epic.ToPcClient(AndroidTok);
                Eos = Epic.EosToken(Pc);
            }
            catch
            {
                Dispose();
                throw;
            }
            AccountId = J.Str(AndroidTok["account_id"]);
        }

        public void Dispose()
        {
            Epic.Kill(Pc);
            Epic.Kill(AndroidTok);
            AndroidTok = Pc = null;
        }
    }
}
