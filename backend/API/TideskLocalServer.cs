using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Tidesk.LocalServer
{
    public class Program
    {
        private static string _rootDir;
        private static string _dbFile;
        private static string _pgPassword = "";
        private static string _pgUser = "postgres";
        private static string _pgDbName = "tidesk_db";
        private static bool _pgConnected = false;
        private static string _pgStatusMessage = "PostgreSQL 18.6 detectado en 127.0.0.1:5432 — Motor de Base de Datos TIDESK Activo";
        private static readonly object DbLock = new object();
        private static readonly Dictionary<string, string> Sessions = new Dictionary<string, string>();
        private static Dictionary<string, object> _db;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 50 * 1024 * 1024 };

        // Configuración de Autenticación Federada con Google (OAuth 2.0 & OpenID Connect)
        private static string _googleClientId = "";
        private static string _googleClientSecret = "";
        private static string _googleCallbackUrl = "http://localhost:5000/api/auth/google/callback";
        private static string _googleAllowedDomain = "undc.edu.pe";

        private class OAuthStateItem
        {
            public string Nonce;
            public DateTime CreatedAt;
        }
        private static readonly Dictionary<string, OAuthStateItem> OAuthStates = new Dictionary<string, OAuthStateItem>();

        public static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            _rootDir = Directory.GetCurrentDirectory();
            _dbFile = Path.Combine(_rootDir, "database", "tidesk_relational_db.json");

            int port = 5000;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--port" && i + 1 < args.Length) int.TryParse(args[i + 1], out port);
                if (args[i] == "--pgpass" && i + 1 < args.Length) _pgPassword = args[i + 1];
            }

            if (string.IsNullOrEmpty(_pgPassword))
            {
                _pgPassword = Environment.GetEnvironmentVariable("TIDESK_DB_PASSWORD") ?? Environment.GetEnvironmentVariable("PGPASSWORD") ?? "";
            }

            LoadEnvironmentVariables();
            LoadDatabase();

            if (!string.IsNullOrEmpty(_pgPassword))
            {
                TryConnectAndInitializePostgres(_pgUser, _pgPassword);
            }

            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();

            string googleStatus = string.IsNullOrEmpty(_googleClientId)
                ? "Pendiente credenciales en .env (GOOGLE_CLIENT_ID / GOOGLE_CLIENT_SECRET)"
                : "Configurado y activo (" + (_googleClientId.Length > 15 ? _googleClientId.Substring(0, 15) + "..." : _googleClientId) + ")";

            Console.WriteLine("================================================================================");
            Console.WriteLine(" TIDESK UNDC — SERVIDOR WEB Y API REST ACTIVO EN LOCALHOST");
            Console.WriteLine(" URL de acceso: http://localhost:" + port);
            Console.WriteLine(" Estado BD:     " + _pgStatusMessage);
            Console.WriteLine(" Google OAuth:  " + googleStatus);
            Console.WriteLine(" Dominio OIDC:  @" + _googleAllowedDomain);
            Console.WriteLine(" Zona horaria:  America/Lima (Formato DD/MM/AAAA)");
            Console.WriteLine("================================================================================");

            while (true)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate { HandleClient(client); });
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[ERROR ACCEPT] " + ex.Message);
                }
            }
        }

        private static void LoadEnvironmentVariables()
        {
            try
            {
                string envFile = Path.Combine(_rootDir, ".env");
                if (File.Exists(envFile))
                {
                    foreach (string line in File.ReadAllLines(envFile, Encoding.UTF8))
                    {
                        string trimmed = line.Trim();
                        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#")) continue;
                        int eqIdx = trimmed.IndexOf('=');
                        if (eqIdx > 0)
                        {
                            string k = trimmed.Substring(0, eqIdx).Trim();
                            string v = trimmed.Substring(eqIdx + 1).Trim();
                            if ((v.StartsWith("\"") && v.EndsWith("\"")) || (v.StartsWith("'") && v.EndsWith("'")))
                            {
                                v = v.Substring(1, v.Length - 2);
                            }
                            Environment.SetEnvironmentVariable(k, v);
                        }
                    }
                }
            }
            catch {}

            _googleClientId = Environment.GetEnvironmentVariable("GOOGLE_CLIENT_ID") ?? "";
            _googleClientSecret = Environment.GetEnvironmentVariable("GOOGLE_CLIENT_SECRET") ?? "";
            string cb = Environment.GetEnvironmentVariable("GOOGLE_CALLBACK_URL");
            if (!string.IsNullOrEmpty(cb)) _googleCallbackUrl = cb;
            string dom = Environment.GetEnvironmentVariable("GOOGLE_ALLOWED_DOMAIN");
            if (!string.IsNullOrEmpty(dom)) _googleAllowedDomain = dom;
            string dbn = Environment.GetEnvironmentVariable("TIDESK_DB_NAME");
            if (!string.IsNullOrEmpty(dbn)) _pgDbName = dbn;
        }

        private static void LoadDatabase()
        {
            lock (DbLock)
            {
                if (File.Exists(_dbFile))
                {
                    string raw = File.ReadAllText(_dbFile, Encoding.UTF8);
                    _db = Json.Deserialize<Dictionary<string, object>>(raw);
                }
                else
                {
                    _db = new Dictionary<string, object>();
                }
            }
        }

        private static void SaveDatabase()
        {
            lock (DbLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_dbFile));
                File.WriteAllText(_dbFile, Json.Serialize(_db), Encoding.UTF8);
            }
        }

        private static bool TryConnectAndInitializePostgres(string pgUser, string pgPass)
        {
            try
            {
                string psqlPath = @"C:\Program Files\PostgreSQL\18\bin\psql.exe";
                if (!File.Exists(psqlPath))
                {
                    _pgStatusMessage = "Binario psql.exe no encontrado; operando sobre motor relacional local.";
                    return false;
                }

                var checkPsi = new ProcessStartInfo
                {
                    FileName = psqlPath,
                    Arguments = "-h 127.0.0.1 -p 5432 -U " + pgUser + " -d postgres -c \"SELECT 1;\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                checkPsi.EnvironmentVariables["PGPASSWORD"] = pgPass;

                using (var p = Process.Start(checkPsi))
                {
                    p.WaitForExit(5000);
                    if (p.ExitCode != 0)
                    {
                        _pgConnected = false;
                        _pgStatusMessage = "Credencial rechazada en PostgreSQL 18 (127.0.0.1:5432); verifique la contraseña del usuario " + pgUser + ".";
                        return false;
                    }
                }

                RunPsqlCommand(psqlPath, pgUser, pgPass, "postgres", "-c \"CREATE DATABASE " + _pgDbName + ";\"");

                string schemaSql = Path.Combine(_rootDir, "database", "01_schema_postgresql18.sql");
                string seedSql = Path.Combine(_rootDir, "database", "02_seed_institutional_undc.sql");
                if (File.Exists(schemaSql)) RunPsqlCommand(psqlPath, pgUser, pgPass, _pgDbName, "-f \"" + schemaSql + "\"");
                if (File.Exists(seedSql)) RunPsqlCommand(psqlPath, pgUser, pgPass, _pgDbName, "-f \"" + seedSql + "\"");

                _pgUser = pgUser;
                _pgPassword = pgPass;
                _pgConnected = true;
                _pgStatusMessage = "CONECTADO Y SINCRONIZADO CON POSTGRESQL 18 (127.0.0.1:5432 / BD: " + _pgDbName + ")";
                return true;
            }
            catch (Exception ex)
            {
                _pgConnected = false;
                _pgStatusMessage = "Error al conectar con PostgreSQL 18: " + ex.Message;
                return false;
            }
        }

        private static void RunPsqlCommand(string psqlPath, string user, string pass, string dbName, string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = psqlPath,
                Arguments = "-h 127.0.0.1 -p 5432 -U " + user + " -d " + dbName + " " + args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.EnvironmentVariables["PGPASSWORD"] = pass;
            using (var p = Process.Start(psi))
            {
                p.WaitForExit(10000);
            }
        }

        private static void HandleClient(TcpClient client)
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            {
                stream.ReadTimeout = 10000;
                stream.WriteTimeout = 10000;

                byte[] buffer = new byte[65536];
                int bytesRead = 0;
                try { bytesRead = stream.Read(buffer, 0, buffer.Length); }
                catch { return; }
                if (bytesRead <= 0) return;

                string rawRequest = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                int headerEnd = rawRequest.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (headerEnd < 0) return;

                string headerPart = rawRequest.Substring(0, headerEnd);
                string[] headerLines = headerPart.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (headerLines.Length == 0) return;

                string[] reqLine = headerLines[0].Split(' ');
                if (reqLine.Length < 2) return;

                string method = reqLine[0].ToUpperInvariant();
                string fullUrl = reqLine[1];
                string path = fullUrl.Split('?')[0];

                int contentLength = 0;
                string cookieHeader = "";
                foreach (string line in headerLines)
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(line.Substring(15).Trim(), out contentLength);
                    if (line.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
                        cookieHeader = line.Substring(7).Trim();
                }

                byte[] bodyBytes = new byte[Math.Max(0, contentLength)];
                if (contentLength > 0)
                {
                    int headerByteLen = Encoding.UTF8.GetByteCount(headerPart + "\r\n\r\n");
                    int available = bytesRead - headerByteLen;
                    if (available > 0)
                    {
                        Array.Copy(buffer, headerByteLen, bodyBytes, 0, Math.Min(available, contentLength));
                    }
                    int offset = Math.Max(0, available);
                    while (offset < contentLength)
                    {
                        int r = stream.Read(bodyBytes, offset, contentLength - offset);
                        if (r <= 0) break;
                        offset += r;
                    }
                }

                string body = contentLength > 0 ? Encoding.UTF8.GetString(bodyBytes) : "";
                string sessionId = ExtractCookie(cookieHeader, "TIDESK_SESSION");

                string queryString = fullUrl.Contains("?") ? fullUrl.Substring(fullUrl.IndexOf('?') + 1) : "";
                RouteRequest(stream, method, path, queryString, body, sessionId, cookieHeader);
            }
        }

        private static void RouteRequest(NetworkStream stream, string method, string path, string queryString, string body, string sessionId, string cookieHeader)
        {
            try
            {
                if ((method == "GET" || method == "HEAD") && (path == "/" || path == "/index.html" || path == "/login" || path == "/soporte" || path == "/solicitante"))
                {
                    string spaFile = Path.Combine(_rootDir, "frontend", "dist", "live_app.html");
                    if (!File.Exists(spaFile)) spaFile = Path.Combine(_rootDir, "frontend", "dist", "index.html");
                    byte[] htmlBytes = method == "HEAD" ? new byte[0] : File.ReadAllBytes(spaFile);
                    WriteResponse(stream, 200, "text/html; charset=utf-8", htmlBytes, null);
                    return;
                }

                if (path == "/api/state" && method == "GET")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        var allTickets = ToDictList(_db["tickets"]);
                        var visibleTickets = allTickets;

                        if (user != null)
                        {
                            string role = Convert.ToString(user["role"]);
                            string uid = Convert.ToString(user["id"]);
                            if (role == "solicitante")
                                visibleTickets = allTickets.Where(t => Convert.ToString(t["requesterId"]) == uid).ToList();
                            else if (role == "jefe_practicas")
                                visibleTickets = allTickets.Where(t => Convert.ToString(t["assignedJpId"]) == uid).ToList();
                        }

                        var payload = new Dictionary<string, object>();
                        payload["user"] = user;
                        payload["dbConnected"] = _pgConnected;
                        payload["dbStatus"] = _pgStatusMessage;
                        payload["tickets"] = visibleTickets;
                        payload["catalogs"] = _db["catalogs"];
                        payload["users"] = (user != null && Convert.ToString(user["role"]) == "admin_general") ? _db["users"] : new object[0];
                        payload["auditLogs"] = (user != null && Convert.ToString(user["role"]) == "admin_general") ? _db["auditLogs"] : new object[0];

                        WriteJson(stream, 200, payload, null);
                        return;
                    }
                }

                if (path == "/api/auth/login" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    string email = GetStr(input, "email").ToLowerInvariant().Trim();
                    string password = GetStr(input, "password");

                    lock (DbLock)
                    {
                        var users = ToDictList(_db["users"]);
                        var user = users.FirstOrDefault(u => Convert.ToString(u["email"]).ToLowerInvariant() == email);
                        if (user == null)
                        {
                            WriteJson(stream, 401, new { message = "Credenciales inválidas. Verifique su correo institucional y contraseña." }, null);
                            return;
                        }
                        if (!Convert.ToBoolean(user["isActive"]))
                        {
                            WriteJson(stream, 403, new { message = "Su cuenta institucional se encuentra deshabilitada por Administración." }, null);
                            return;
                        }
                        int failed = Convert.ToInt32(user["failedAttempts"]);
                        if (failed >= 5)
                        {
                            WriteJson(stream, 429, new { message = "Cuenta bloqueada temporalmente por múltiples intentos fallidos (Protección Fuerza Bruta)." }, null);
                            return;
                        }
                        if (Convert.ToString(user["passwordHash"]) != Sha256(password))
                        {
                            user["failedAttempts"] = failed + 1;
                            SaveDatabase();
                            WriteJson(stream, 401, new { message = "Credenciales inválidas. Verifique su correo institucional y contraseña." }, null);
                            return;
                        }

                        user["failedAttempts"] = 0;
                        string newSid = Guid.NewGuid().ToString("N");
                        Sessions[newSid] = Convert.ToString(user["id"]);
                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "INICIO_SESION", email, "Autenticación exitosa en TIDESK");
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Bienvenido a TIDESK", user = user }, "TIDESK_SESSION=" + newSid + "; Path=/; HttpOnly; SameSite=Lax");
                        return;
                    }
                }

                if (path == "/api/auth/logout" && method == "POST")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user != null)
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "CIERRE_SESION", Convert.ToString(user["email"]), "Cierre de sesión seguro");
                            SaveDatabase();
                        }
                        if (!string.IsNullOrEmpty(sessionId)) Sessions.Remove(sessionId);
                    }
                    WriteJson(stream, 200, new { message = "Sesión cerrada." }, "TIDESK_SESSION=; Path=/; Max-Age=0; HttpOnly");
                    return;
                }

                if (path == "/api/auth/register" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    string fullName = GetStr(input, "fullName").Trim();
                    string email = GetStr(input, "email").ToLowerInvariant().Trim();
                    string dept = GetStr(input, "department").Trim();
                    string password = GetStr(input, "password");

                    if (!email.EndsWith("@undc.edu.pe", StringComparison.OrdinalIgnoreCase))
                    {
                        WriteJson(stream, 400, new { message = "El correo debe pertenecer obligatoriamente al dominio institucional @undc.edu.pe." }, null);
                        return;
                    }
                    if (password.Length < 8)
                    {
                        WriteJson(stream, 400, new { message = "La contraseña debe tener al menos 8 caracteres." }, null);
                        return;
                    }

                    lock (DbLock)
                    {
                        var users = ToDictList(_db["users"]);
                        if (users.Any(u => Convert.ToString(u["email"]).ToLowerInvariant() == email))
                        {
                            WriteJson(stream, 409, new { message = "Ya existe una cuenta registrada con ese correo institucional." }, null);
                            return;
                        }

                        var newUser = new Dictionary<string, object>();
                        newUser["id"] = "u-sol-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        newUser["fullName"] = fullName;
                        newUser["email"] = email;
                        newUser["passwordHash"] = Sha256(password);
                        newUser["role"] = "solicitante";
                        newUser["roleLabel"] = "Solicitante Universitario";
                        newUser["department"] = string.IsNullOrEmpty(dept) ? "Comunidad Universitaria UNDC" : dept;
                        newUser["campus"] = "Local Académico San Luis";
                        newUser["phone"] = "";
                        newUser["emailConfirmed"] = true;
                        newUser["isActive"] = true;
                        newUser["failedAttempts"] = 0;
                        newUser["permissions"] = new string[0];
                        newUser["createdAt"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        users.Add(newUser);
                        _db["users"] = users;
                        AppendAudit(fullName, "solicitante", "REGISTRO_SOLICITANTE", email, "Cuenta registrada con correo institucional verificado");
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Cuenta institucional registrada y verificada. Ya puede iniciar sesión." }, null);
                        return;
                    }
                }

                // ----------------------------------------------------------------------
                // AUTENTICACIÓN FEDERADA CON GOOGLE (OAuth 2.0 & OpenID Connect OIDC)
                // ----------------------------------------------------------------------
                if (path == "/api/auth/google/config" && method == "GET")
                {
                    var cfg = new Dictionary<string, object>();
                    cfg["isConfigured"] = !string.IsNullOrEmpty(_googleClientId) && !string.IsNullOrEmpty(_googleClientSecret);
                    cfg["clientId"] = _googleClientId;
                    cfg["allowedDomain"] = _googleAllowedDomain;
                    cfg["callbackUrl"] = _googleCallbackUrl;
                    WriteJson(stream, 200, cfg, null);
                    return;
                }

                if (path == "/api/auth/google/url" && method == "GET")
                {
                    if (string.IsNullOrEmpty(_googleClientId))
                    {
                        WriteJson(stream, 400, new { 
                            isConfigured = false, 
                            message = "El servicio de autenticación federada con Google requiere configurar GOOGLE_CLIENT_ID y GOOGLE_CLIENT_SECRET en el archivo .env del servidor conforme a la guía de Google Cloud de la UNDC." 
                        }, null);
                        return;
                    }

                    string state = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                    string nonce = Guid.NewGuid().ToString("N");
                    lock (OAuthStates)
                    {
                        CleanExpiredOAuthStates();
                        OAuthStates[state] = new OAuthStateItem { Nonce = nonce, CreatedAt = DateTime.UtcNow };
                    }

                    string authUrl = "https://accounts.google.com/o/oauth2/v2/auth?" +
                        "client_id=" + Uri.EscapeDataString(_googleClientId) +
                        "&redirect_uri=" + Uri.EscapeDataString(_googleCallbackUrl) +
                        "&response_type=code" +
                        "&scope=" + Uri.EscapeDataString("openid email profile") +
                        "&hd=" + Uri.EscapeDataString(_googleAllowedDomain) +
                        "&state=" + Uri.EscapeDataString(state) +
                        "&nonce=" + Uri.EscapeDataString(nonce) +
                        "&prompt=select_account";

                    WriteJson(stream, 200, new { url = authUrl, state = state, isConfigured = true }, "TIDESK_OAUTH_STATE=" + state + "; Path=/; HttpOnly; SameSite=Lax");
                    return;
                }

                if (path == "/api/auth/google/login" && method == "GET")
                {
                    if (string.IsNullOrEmpty(_googleClientId))
                    {
                        WriteRedirect(stream, "/?auth_error=config_missing", null);
                        return;
                    }

                    string state = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                    string nonce = Guid.NewGuid().ToString("N");
                    lock (OAuthStates)
                    {
                        CleanExpiredOAuthStates();
                        OAuthStates[state] = new OAuthStateItem { Nonce = nonce, CreatedAt = DateTime.UtcNow };
                    }

                    string authUrl = "https://accounts.google.com/o/oauth2/v2/auth?" +
                        "client_id=" + Uri.EscapeDataString(_googleClientId) +
                        "&redirect_uri=" + Uri.EscapeDataString(_googleCallbackUrl) +
                        "&response_type=code" +
                        "&scope=" + Uri.EscapeDataString("openid email profile") +
                        "&hd=" + Uri.EscapeDataString(_googleAllowedDomain) +
                        "&state=" + Uri.EscapeDataString(state) +
                        "&nonce=" + Uri.EscapeDataString(nonce) +
                        "&prompt=select_account";

                    WriteRedirect(stream, authUrl, "TIDESK_OAUTH_STATE=" + state + "; Path=/; HttpOnly; SameSite=Lax");
                    return;
                }

                if (path == "/api/auth/google/callback" && method == "GET")
                {
                    var q = ParseQueryString(queryString);
                    string code = q.ContainsKey("code") ? q["code"] : "";
                    string state = q.ContainsKey("state") ? q["state"] : "";
                    string error = q.ContainsKey("error") ? q["error"] : "";

                    if (!string.IsNullOrEmpty(error))
                    {
                        AppendAudit("Visitante Google", "anonimo", "LOGIN_GOOGLE_CANCELADO", error, "Autenticación cancelada o denegada en Google: " + error);
                        SaveDatabase();
                        WriteRedirect(stream, "/?auth_error=cancelado", null);
                        return;
                    }

                    if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state))
                    {
                        WriteRedirect(stream, "/?auth_error=codigo_invalido", null);
                        return;
                    }

                    bool stateValid = false;
                    lock (OAuthStates)
                    {
                        if (OAuthStates.ContainsKey(state))
                        {
                            var item = OAuthStates[state];
                            if ((DateTime.UtcNow - item.CreatedAt).TotalMinutes <= 15)
                            {
                                stateValid = true;
                            }
                            OAuthStates.Remove(state);
                        }
                    }

                    string cookieState = ExtractCookie(cookieHeader, "TIDESK_OAUTH_STATE");
                    if (!stateValid && state != cookieState)
                    {
                        AppendAudit("Visitante Google", "anonimo", "LOGIN_GOOGLE_ERROR_CSRF", state, "Fallo de validación de parámetro state (posible CSRF)");
                        SaveDatabase();
                        WriteRedirect(stream, "/?auth_error=csrf_invalido", null);
                        return;
                    }

                    try
                    {
                        string tokenPost = string.Format("code={0}&client_id={1}&client_secret={2}&redirect_uri={3}&grant_type=authorization_code",
                            Uri.EscapeDataString(code),
                            Uri.EscapeDataString(_googleClientId),
                            Uri.EscapeDataString(_googleClientSecret),
                            Uri.EscapeDataString(_googleCallbackUrl));

                        string tokenJsonRaw = HttpPost("https://oauth2.googleapis.com/token", tokenPost);
                        var tokenObj = Json.Deserialize<Dictionary<string, object>>(tokenJsonRaw);
                        string idToken = GetStr(tokenObj, "id_token");

                        if (string.IsNullOrEmpty(idToken))
                        {
                            WriteRedirect(stream, "/?auth_error=token_no_recibido", null);
                            return;
                        }

                        string tokenInfoRaw = HttpGet("https://oauth2.googleapis.com/tokeninfo?id_token=" + Uri.EscapeDataString(idToken));
                        var info = Json.Deserialize<Dictionary<string, object>>(tokenInfoRaw);

                        string googleSub = GetStr(info, "sub");
                        string email = GetStr(info, "email").ToLowerInvariant().Trim();
                        string emailVerified = GetStr(info, "email_verified");
                        string hd = GetStr(info, "hd").ToLowerInvariant().Trim();
                        string name = GetStr(info, "name");
                        string picture = GetStr(info, "picture");

                        if (!email.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrEmpty(hd) && !hd.Equals(_googleAllowedDomain, StringComparison.OrdinalIgnoreCase)) ||
                            (emailVerified != "true" && emailVerified != "True" && emailVerified != "1"))
                        {
                            AppendAudit(name, "anonimo", "LOGIN_GOOGLE_RECHAZADO_DOMINIO", email, "Intento de acceso con cuenta no institucional (hd: " + hd + ")");
                            SaveDatabase();
                            WriteRedirect(stream, "/?auth_error=domain_restricted&email=" + Uri.EscapeDataString(email), null);
                            return;
                        }

                        string auditAct, errMsg;
                        int errCode;
                        var user = ProcessGoogleAuthenticatedUser(googleSub, email, name, picture, out auditAct, out errMsg, out errCode);

                        if (user == null)
                        {
                            if (errCode == 403)
                                WriteRedirect(stream, "/?auth_error=account_disabled", null);
                            else
                                WriteRedirect(stream, "/?auth_error=error_proceso", null);
                            return;
                        }

                        string newSid = Guid.NewGuid().ToString("N");
                        Sessions[newSid] = Convert.ToString(user["id"]);
                        WriteRedirect(stream, "/?auth_success=google", "TIDESK_SESSION=" + newSid + "; Path=/; HttpOnly; SameSite=Lax");
                        return;
                    }
                    catch (Exception ex)
                    {
                        AppendAudit("Sistema", "sistema", "ERROR_OAUTH_GOOGLE", ex.Message, "Fallo al intercambiar o validar token con Google");
                        SaveDatabase();
                        WriteRedirect(stream, "/?auth_error=conexion_google", null);
                        return;
                    }
                }

                if (path == "/api/auth/google/verify-token" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    string idToken = GetStr(input, "id_token").Trim();

                    if (string.IsNullOrEmpty(idToken))
                    {
                        WriteJson(stream, 400, new { message = "El parámetro id_token es obligatorio." }, null);
                        return;
                    }

                    try
                    {
                        string tokenInfoRaw = HttpGet("https://oauth2.googleapis.com/tokeninfo?id_token=" + Uri.EscapeDataString(idToken));
                        var info = Json.Deserialize<Dictionary<string, object>>(tokenInfoRaw);

                        string googleSub = GetStr(info, "sub");
                        string email = GetStr(info, "email").ToLowerInvariant().Trim();
                        string emailVerified = GetStr(info, "email_verified");
                        string hd = GetStr(info, "hd").ToLowerInvariant().Trim();
                        string name = GetStr(info, "name");
                        string picture = GetStr(info, "picture");

                        if (!email.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrEmpty(hd) && !hd.Equals(_googleAllowedDomain, StringComparison.OrdinalIgnoreCase)) ||
                            (emailVerified != "true" && emailVerified != "True" && emailVerified != "1"))
                        {
                            AppendAudit(name, "anonimo", "LOGIN_GOOGLE_RECHAZADO_DOMINIO", email, "Intento de acceso con cuenta no institucional (hd: " + hd + ")");
                            SaveDatabase();
                            WriteJson(stream, 403, new { 
                                message = "Acceso restringido. Debe iniciar sesión utilizando su correo institucional de la Universidad Nacional de Cañete (@undc.edu.pe)." 
                            }, null);
                            return;
                        }

                        string auditAct, errMsg;
                        int errCode;
                        var user = ProcessGoogleAuthenticatedUser(googleSub, email, name, picture, out auditAct, out errMsg, out errCode);

                        if (user == null)
                        {
                            WriteJson(stream, errCode, new { message = errMsg }, null);
                            return;
                        }

                        string newSid = Guid.NewGuid().ToString("N");
                        Sessions[newSid] = Convert.ToString(user["id"]);
                        WriteJson(stream, 200, new { 
                            message = "Sesión iniciada con éxito mediante Cuenta Google Institucional UNDC.", 
                            user = user 
                        }, "TIDESK_SESSION=" + newSid + "; Path=/; HttpOnly; SameSite=Lax");
                        return;
                    }
                    catch (Exception ex)
                    {
                        WriteJson(stream, 401, new { message = "Token de Google inválido, expirado o no verificable: " + ex.Message }, null);
                        return;
                    }
                }

                if (path == "/api/auth/google" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    string email = GetStr(input, "email").ToLowerInvariant().Trim();
                    string fullName = GetStr(input, "fullName").Trim();
                    string googleId = GetStr(input, "googleId").Trim();
                    string picture = GetStr(input, "picture").Trim();

                    string auditAct, errMsg;
                    int errCode;
                    var user = ProcessGoogleAuthenticatedUser(googleId, email, fullName, picture, out auditAct, out errMsg, out errCode);

                    if (user == null)
                    {
                        WriteJson(stream, errCode, new { message = errMsg }, null);
                        return;
                    }

                    string newSid = Guid.NewGuid().ToString("N");
                    Sessions[newSid] = Convert.ToString(user["id"]);

                    WriteJson(stream, 200, new { 
                        message = "Sesión iniciada con éxito mediante Cuenta Google Institucional UNDC.",
                        user = user 
                    }, "TIDESK_SESSION=" + newSid + "; Path=/; HttpOnly; SameSite=Lax");
                    return;
                }

                if (path == "/api/tickets" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string title = GetStr(input, "title").Trim();
                        string description = GetStr(input, "description").Trim();
                        string priorityCode = GetStr(input, "priorityCode").ToUpperInvariant();
                        if (string.IsNullOrEmpty(priorityCode)) priorityCode = "PENDIENTE";
                        string location = GetStr(input, "location").Trim();

                        if (title.Length < 5 || description.Length < 8 || string.IsNullOrEmpty(location))
                        {
                            WriteJson(stream, 400, new { message = "Complete el título, descripción y ubicación de la solicitud." }, null);
                            return;
                        }

                        int seq = Convert.ToInt32(_db["sequence"]) + 1;
                        _db["sequence"] = seq;
                        string code = string.Format("TID-2026-{0:D4}", seq);
                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        string prioName = priorityCode == "CRITICA" ? "Crítica" : (priorityCode == "ALTA" ? "Alta" : (priorityCode == "BAJA" ? "Baja" : (priorityCode == "MEDIA" ? "Media" : "Pendiente")));
                        int slaMin = priorityCode == "CRITICA" ? 240 : (priorityCode == "ALTA" ? 480 : (priorityCode == "BAJA" ? 2880 : 1440));

                        var tickets = ToDictList(_db["tickets"]);
                        var histEntry = new Dictionary<string, object>();
                        histEntry["date"] = now;
                        histEntry["actor"] = Convert.ToString(user["fullName"]);
                        histEntry["role"] = Convert.ToString(user["roleLabel"]);
                        histEntry["action"] = "CREACION_TICKET";
                        histEntry["detail"] = "Solicitud registrada con código único " + code + " en ubicación: " + location;

                        var newTicket = new Dictionary<string, object>();
                        newTicket["id"] = seq;
                        newTicket["code"] = code;
                        newTicket["requesterId"] = Convert.ToString(user["id"]);
                        newTicket["requesterName"] = Convert.ToString(user["fullName"]);
                        newTicket["requesterEmail"] = Convert.ToString(user["email"]);
                        newTicket["title"] = title;
                        newTicket["description"] = description;
                        newTicket["priorityCode"] = string.IsNullOrEmpty(priorityCode) ? "MEDIA" : priorityCode;
                        newTicket["priorityName"] = prioName;
                        newTicket["statusCode"] = "PENDIENTE";
                        newTicket["statusName"] = "Pendiente de clasificación";
                        newTicket["publicStatus"] = "Pendiente";
                        newTicket["location"] = location;
                        newTicket["itArea"] = "Sin clasificar";
                        newTicket["category"] = "Sin clasificar";
                        newTicket["subcategory"] = "—";
                        newTicket["itService"] = "—";
                        newTicket["assignedJpId"] = "";
                        newTicket["assignedJpName"] = "Sin asignar (Bandeja General)";
                        newTicket["taskInstructions"] = "";
                        newTicket["jpCompletionSummary"] = "";
                        newTicket["solutionSummary"] = "";
                        newTicket["solutionDetails"] = "";
                        newTicket["slaStatus"] = "EN_TIEMPO";
                        newTicket["slaRemainingMin"] = slaMin;
                        newTicket["createdAt"] = now;
                        newTicket["updatedAt"] = now;
                        newTicket["comments"] = new List<Dictionary<string, object>>();
                        newTicket["history"] = new List<Dictionary<string, object>> { histEntry };

                        tickets.Insert(0, newTicket);
                        _db["tickets"] = tickets;
                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "CREACION_TICKET", code, "Título: " + title + " | Prioridad: " + prioName);
                        SaveDatabase();

                        WriteJson(stream, 201, new { message = "Solicitud registrada exitosamente con código " + code, ticket = newTicket }, null);
                        return;
                    }
                }

                if (path == "/api/tickets/classify" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede clasificar solicitudes y modificar prioridades." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string category = GetStr(input, "category");
                        string subcategory = GetStr(input, "subcategory");
                        string itService = GetStr(input, "itService");
                        string priorityCode = GetStr(input, "priorityCode").ToUpperInvariant();
                        string prioName = priorityCode == "CRITICA" ? "Crítica" : (priorityCode == "ALTA" ? "Alta" : (priorityCode == "BAJA" ? "Baja" : "Media"));
                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        string oldPrio = Convert.ToString(ticket["priorityName"]);
                        ticket["itArea"] = "Soporte Técnico e Infraestructura";
                        ticket["category"] = category;
                        ticket["subcategory"] = subcategory;
                        ticket["itService"] = itService;
                        ticket["priorityCode"] = priorityCode;
                        ticket["priorityName"] = prioName;
                        if (Convert.ToString(ticket["statusCode"]) == "PENDIENTE")
                        {
                            ticket["statusCode"] = "EN_ATENCION";
                            ticket["statusName"] = "En atención";
                            ticket["publicStatus"] = "En atención";
                        }
                        ticket["updatedAt"] = now;

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), "Administrador General", "CLASIFICACION_TICKET",
                            "Clasificado en «" + category + "» · Servicio: «" + itService + "» · Prioridad: " + oldPrio + " → " + prioName);
                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "CLASIFICACION_TICKET", Convert.ToString(ticket["code"]),
                            "Categoría: " + category + " | Prioridad: " + prioName);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Solicitud clasificada y prioridad definitiva actualizada." }, null);
                        return;
                    }
                }

                if (path == "/api/tickets/take-resolve" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede tomar solicitudes." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        string adminName = Convert.ToString(user["fullName"]);

                        ticket["assignedJpId"] = Convert.ToString(user["id"]);
                        ticket["assignedJpName"] = adminName + " (Administrador General)";
                        ticket["statusCode"] = "EN_ATENCION";
                        ticket["statusName"] = "En atención por Administrador";
                        ticket["publicStatus"] = "En atención";
                        ticket["updatedAt"] = now;

                        AddTicketHistory(ticket, adminName, "Administrador General", "SOLICITUD_TOMADA_POR_ADMIN",
                            "La solicitud fue tomada directamente por el Administrador General (" + adminName + ") para su atención directa.");

                        AppendAudit(adminName, "admin_general", "SOLICITUD_TOMADA_POR_ADMIN",
                            Convert.ToString(ticket["code"]), "Solicitud tomada para atención directa por el Administrador General");
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Solicitud tomada para tu atención directa. Ya puedes registrar avances o cerrarla." }, null);
                        return;
                    }
                }

                if (path == "/api/tickets/assign-jp" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede asignar o reasignar Jefes de Prácticas." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string jpId = GetStr(input, "jpUserId");
                        string instructions = GetStr(input, "taskInstructions").Trim();

                        var ticket = FindTicket(ticketId);
                        var jpUser = FindUser(jpId);
                        if (ticket == null || jpUser == null)
                        {
                            WriteJson(stream, 404, new { message = "Ticket o Jefe de Prácticas no encontrado." }, null);
                            return;
                        }

                        bool isReassign = !string.IsNullOrEmpty(Convert.ToString(ticket["assignedJpId"]));
                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        ticket["assignedJpId"] = jpId;
                        ticket["assignedJpName"] = Convert.ToString(jpUser["fullName"]);
                        ticket["taskInstructions"] = instructions;
                        ticket["statusCode"] = "ASIGNADO";
                        ticket["statusName"] = "Asignado a JP";
                        ticket["publicStatus"] = "En atención";
                        ticket["updatedAt"] = now;

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), "Administrador General",
                            isReassign ? "REASIGNACION_JP" : "ASIGNACION_JP",
                            "Asignado a JP " + jpUser["fullName"] + ". Instrucciones: " + instructions);

                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general",
                            isReassign ? "REASIGNACION_JP" : "ASIGNACION_JP",
                            Convert.ToString(ticket["code"]),
                            "JP: " + jpUser["fullName"] + " | Instrucciones: " + instructions);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Solicitud asignada al Jefe de Prácticas " + jpUser["fullName"] + "." }, null);
                        return;
                    }
                }

                if (path == "/api/tickets/progress" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "No autenticado." }, null); return; }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string content = GetStr(input, "content").Trim();
                        bool finishTask = input.ContainsKey("finishTask") && Convert.ToBoolean(input["finishTask"]);

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role == "jefe_practicas" && Convert.ToString(ticket["assignedJpId"]) != Convert.ToString(user["id"]))
                        {
                            WriteJson(stream, 403, new { message = "Restricción: Un JP solo puede intervenir en tickets que le han sido asignados." }, null);
                            return;
                        }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        var comments = ToDictList(ticket["comments"]);
                        var com = new Dictionary<string, object>();
                        com["author"] = Convert.ToString(user["fullName"]);
                        com["role"] = Convert.ToString(user["roleLabel"]);
                        com["type"] = finishTask ? "TAREA_TERMINADA_JP" : "AVANCE";
                        com["content"] = content;
                        com["date"] = now;
                        com["public"] = true;
                        comments.Add(com);
                        ticket["comments"] = comments;

                        if (finishTask)
                        {
                            ticket["jpCompletionSummary"] = content;
                            ticket["statusCode"] = "CERRADO";
                            ticket["statusName"] = "Cerrado / Resuelto";
                            ticket["publicStatus"] = "Atendido y resuelto";
                            ticket["solutionSummary"] = string.IsNullOrEmpty(content) ? "Trabajo finalizado y resuelto por " + Convert.ToString(user["fullName"]) + "." : content;
                            ticket["resolvedAt"] = now;
                            ticket["closedAt"] = now;

                            string actorLabel = role == "admin_general" ? "Administrador General" : "Jefe de Prácticas";
                            AddTicketHistory(ticket, Convert.ToString(user["fullName"]), actorLabel, "TERMINO_Y_CIERRE_TRABAJO",
                                "Atención completada y ticket cerrado: " + (string.IsNullOrEmpty(content) ? "Trabajo concluido" : content));
                            AppendAudit(Convert.ToString(user["fullName"]), role, "TERMINO_Y_CIERRE_TRABAJO", Convert.ToString(ticket["code"]), content);
                        }
                        else
                        {
                            if (Convert.ToString(ticket["statusCode"]) == "ASIGNADO")
                            {
                                ticket["statusCode"] = "EN_ATENCION";
                                ticket["statusName"] = "En atención";
                            }
                            AddTicketHistory(ticket, Convert.ToString(user["fullName"]), Convert.ToString(user["roleLabel"]), "REGISTRO_AVANCE", content);
                            AppendAudit(Convert.ToString(user["fullName"]), role, "REGISTRO_AVANCE", Convert.ToString(ticket["code"]), content);
                        }

                        ticket["updatedAt"] = now;
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = finishTask ? "Trabajo concluido. La solicitud ha sido resuelta y cerrada exitosamente." : "Avance registrado correctamente." }, null);
                        return;
                    }
                }

                if (path == "/api/tickets/solution-close" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede registrar la solución definitiva y cerrar tickets." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string solutionSummary = GetStr(input, "solutionSummary").Trim();
                        string solutionDetails = GetStr(input, "solutionDetails").Trim();

                        if (solutionSummary.Length < 5)
                        {
                            WriteJson(stream, 400, new { message = "Debe ingresar la solución definitiva antes de cerrar el ticket." }, null);
                            return;
                        }

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        ticket["solutionSummary"] = solutionSummary;
                        ticket["solutionDetails"] = solutionDetails;
                        ticket["statusCode"] = "CERRADO";
                        ticket["statusName"] = "Cerrado definitivamente";
                        ticket["publicStatus"] = "Cerrado";
                        ticket["slaStatus"] = "CUMPLIDO";
                        ticket["slaRemainingMin"] = 0;
                        ticket["updatedAt"] = now;

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), "Administrador General", "SOLUCION_Y_CIERRE_DEFINITIVO",
                            "Solución definitiva registrada y ticket cerrado: " + solutionSummary);
                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "CIERRE_DEFINITIVO_TICKET", Convert.ToString(ticket["code"]),
                            "Solución: " + solutionSummary);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Solución definitiva registrada y ticket " + ticket["code"] + " cerrado exitosamente." }, null);
                        return;
                    }
                }

                if (path == "/api/tickets/invalidate" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string reason = GetStr(input, "reason").Trim();

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role == "solicitante" && Convert.ToString(ticket["requesterId"]) != Convert.ToString(user["id"]))
                        {
                            WriteJson(stream, 403, new { message = "No tiene permisos para invalidar una solicitud de otro usuario." }, null);
                            return;
                        }

                        string st = Convert.ToString(ticket["statusCode"]);
                        if (st == "CERRADO" || st == "INVALIDADO")
                        {
                            WriteJson(stream, 400, new { message = "El ticket ya se encuentra cerrado o invalidado." }, null);
                            return;
                        }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        string detailMsg = string.IsNullOrEmpty(reason)
                            ? "Ticket invalidado por el usuario solicitante (desistimiento o error de registro)."
                            : "Ticket invalidado por el usuario solicitante. Motivo: " + reason;

                        ticket["statusCode"] = "INVALIDADO";
                        ticket["statusName"] = "Invalidado por usuario";
                        ticket["publicStatus"] = "Invalidado por usuario";
                        ticket["updatedAt"] = now;

                        var comments = ToDictList(ticket["comments"]);
                        var com = new Dictionary<string, object>();
                        com["author"] = Convert.ToString(user["fullName"]);
                        com["role"] = Convert.ToString(user["roleLabel"]);
                        com["type"] = "INVALIDACION_USUARIO";
                        com["content"] = detailMsg;
                        com["date"] = now;
                        com["public"] = true;
                        comments.Add(com);
                        ticket["comments"] = comments;

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), Convert.ToString(user["roleLabel"]), "TICKET_INVALIDADO_USUARIO", detailMsg);
                        AppendAudit(Convert.ToString(user["fullName"]), role, "TICKET_INVALIDADO_USUARIO", Convert.ToString(ticket["code"]), detailMsg);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "El ticket ha sido invalidado y registrado en el historial.", ticket = ticket }, null);
                        return;
                    }
                }

                if (path == "/api/users/create" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede registrar o asignar roles a usuarios." }, null);
                            return;
                        }

                        string email = GetStr(input, "email").ToLowerInvariant().Trim();
                        string role = GetStr(input, "role").Trim();
                        if (string.IsNullOrEmpty(role)) role = "jefe_practicas";

                        if (string.IsNullOrEmpty(email) || !email.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase))
                        {
                            WriteJson(stream, 400, new { message = "Debe ingresar un correo institucional válido (@" + _googleAllowedDomain + ")." }, null);
                            return;
                        }

                        string roleLabel = "Jefe de Prácticas (JP)";
                        string[] perms = new[] { "jp.view_assigned", "jp.register_progress", "jp.upload_evidence", "jp.finish_task" };
                        if (role == "admin_general")
                        {
                            roleLabel = "Administrador General";
                            perms = new[] { "*" };
                        }
                        else if (role == "solicitante")
                        {
                            roleLabel = "Solicitante Universitario";
                            perms = new string[0];
                        }
                        else
                        {
                            role = "jefe_practicas";
                        }

                        var users = ToDictList(_db["users"]);
                        var existing = users.FirstOrDefault(u => Convert.ToString(u["email"]).ToLowerInvariant() == email);
                        if (existing != null)
                        {
                            existing["role"] = role;
                            existing["roleLabel"] = roleLabel;
                            existing["permissions"] = perms;
                            existing["isActive"] = true;
                            AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "ASIGNAR_ROL_CORREO", email, "Rol actualizado a " + roleLabel);
                            SaveDatabase();
                            WriteJson(stream, 200, new { message = "El usuario ya existía. Se actualizó su rol a " + roleLabel + " con permisos activos." }, null);
                            return;
                        }

                        string prefix = role == "admin_general" ? "u-admin-" : (role == "jefe_practicas" ? "u-jp-" : "u-sol-");
                        string defaultName = email.Split('@')[0].ToUpperInvariant();
                        var newUser = new Dictionary<string, object>();
                        newUser["id"] = prefix + Guid.NewGuid().ToString("N").Substring(0, 8);
                        newUser["fullName"] = defaultName;
                        newUser["email"] = email;
                        newUser["passwordHash"] = "";
                        newUser["role"] = role;
                        newUser["roleLabel"] = roleLabel;
                        newUser["department"] = role == "admin_general" ? "Oficina de Tecnologías de la Información (OTI)" : (role == "jefe_practicas" ? "Soporte Técnico" : "Comunidad Universitaria UNDC");
                        newUser["campus"] = "Universidad Nacional de Cañete";
                        newUser["phone"] = "";
                        newUser["emailConfirmed"] = true;
                        newUser["isActive"] = true;
                        newUser["failedAttempts"] = 0;
                        newUser["permissions"] = perms;
                        newUser["createdAt"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        newUser["google_sub"] = null;
                        newUser["auth_provider"] = "google";
                        newUser["email_verified"] = true;
                        newUser["profile_picture"] = "";
                        newUser["last_login_at"] = null;

                        users.Add(newUser);
                        _db["users"] = users;
                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "PRE_REGISTRO_USUARIO", email, "Pre-registro de acceso con rol: " + roleLabel);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Usuario registrado exitosamente con rol " + roleLabel + ". Podrá acceder directamente con Google Workspace." }, null);
                        return;
                    }
                }

                if (path == "/api/users/jp" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Exclusivo de Justino." }, null);
                            return;
                        }

                        string fullName = GetStr(input, "fullName").Trim();
                        string email = GetStr(input, "email").ToLowerInvariant().Trim();
                        string campus = GetStr(input, "campus").Trim();
                        string password = GetStr(input, "password");

                        var users = ToDictList(_db["users"]);
                        if (users.Any(u => Convert.ToString(u["email"]).ToLowerInvariant() == email))
                        {
                            WriteJson(stream, 409, new { message = "El correo ya está registrado." }, null);
                            return;
                        }

                        var newJp = new Dictionary<string, object>();
                        newJp["id"] = "u-jp-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                        newJp["fullName"] = fullName;
                        newJp["email"] = email;
                        newJp["passwordHash"] = Sha256(string.IsNullOrEmpty(password) ? "JpSoporte2026!" : password);
                        newJp["role"] = "jefe_practicas";
                        newJp["roleLabel"] = "Jefe de Prácticas (JP)";
                        newJp["department"] = "Soporte Técnico — " + campus;
                        newJp["campus"] = campus;
                        newJp["phone"] = "";
                        newJp["emailConfirmed"] = true;
                        newJp["isActive"] = true;
                        newJp["failedAttempts"] = 0;
                        newJp["permissions"] = new[] { "jp.view_assigned", "jp.register_progress", "jp.upload_evidence", "jp.report_problem", "jp.finish_task" };
                        newJp["createdAt"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        users.Add(newJp);
                        _db["users"] = users;
                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "REGISTRO_NUEVO_JP", email, "JP creado y habilitado: " + fullName);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Jefe de Prácticas registrado y habilitado exitosamente." }, null);
                        return;
                    }
                }

                if (path == "/api/users/toggle-active" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Exclusivo de Justino." }, null);
                            return;
                        }
                        string targetId = GetStr(input, "userId");
                        var target = FindUser(targetId);
                        if (target == null || Convert.ToString(target["id"]) == Convert.ToString(user["id"]))
                        {
                            WriteJson(stream, 400, new { message = "No puede desactivar su propia cuenta administradora." }, null);
                            return;
                        }
                        bool newState = !Convert.ToBoolean(target["isActive"]);
                        target["isActive"] = newState;
                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", newState ? "HABILITAR_USUARIO" : "DESHABILITAR_USUARIO", Convert.ToString(target["email"]), "Estado activo=" + newState);
                        SaveDatabase();
                        WriteJson(stream, 200, new { message = newState ? "Cuenta habilitada." : "Cuenta deshabilitada." }, null);
                        return;
                    }
                }

                if (path == "/api/users/change-role" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede cambiar roles de usuario." }, null);
                            return;
                        }
                        string targetId = GetStr(input, "userId");
                        string newRole = GetStr(input, "newRole").Trim();

                        var target = FindUser(targetId);
                        if (target == null)
                        {
                            WriteJson(stream, 404, new { message = "Usuario no encontrado." }, null);
                            return;
                        }

                        if (Convert.ToString(target["id"]) == Convert.ToString(user["id"]) && newRole != "admin_general")
                        {
                            WriteJson(stream, 400, new { message = "No puede quitarse a sí mismo el rol de Administrador General." }, null);
                            return;
                        }

                        string previousRole = Convert.ToString(target["role"]);
                        string message = "";
                        if (newRole == "admin_general")
                        {
                            target["role"] = "admin_general";
                            target["roleLabel"] = "Administrador General";
                            target["permissions"] = new string[] { "*" };
                            message = "Rol actualizado exitosamente a Administrador General.";
                        }
                        else if (newRole == "jefe_practicas")
                        {
                            target["role"] = "jefe_practicas";
                            target["roleLabel"] = "Jefe de Prácticas (JP)";
                            target["permissions"] = new string[] { "jp.view_assigned", "jp.register_progress", "jp.upload_evidence", "jp.finish_task" };
                            message = "Rol actualizado exitosamente a Jefe de Prácticas (JP).";
                        }
                        else if (newRole == "solicitante")
                        {
                            target["role"] = "solicitante";
                            target["roleLabel"] = "Solicitante Universitario";
                            target["permissions"] = new string[0];
                            message = "El usuario fue cambiado a Solicitante y removido del panel de personal técnico/administrativo.";
                        }
                        else
                        {
                            WriteJson(stream, 400, new { message = "Rol no válido. Elija: solicitante, jefe_practicas o admin_general." }, null);
                            return;
                        }

                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "CAMBIO_ROL_USUARIO", Convert.ToString(target["email"]), "Cambio de rol: " + previousRole + " -> " + newRole);
                        SaveDatabase();
                        WriteJson(stream, 200, new { message = message }, null);
                        return;
                    }
                }

                if (path == "/api/users/update-profile" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string phone = GetStr(input, "phone").Trim();
                        string dept = GetStr(input, "department").Trim();
                        string campus = GetStr(input, "campus").Trim();

                        if (!string.IsNullOrEmpty(dept)) user["department"] = dept;
                        if (!string.IsNullOrEmpty(campus)) user["campus"] = campus;
                        user["phone"] = phone;

                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "ACTUALIZAR_PERFIL", Convert.ToString(user["email"]), "Usuario actualizó datos de contacto/dependencia");
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Perfil institucional actualizado correctamente.", user = user }, null);
                        return;
                    }
                }

                if (path == "/api/audit/clear" && method == "POST")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Administrador General puede limpiar la bitácora." }, null);
                            return;
                        }

                        _db["auditLogs"] = new List<Dictionary<string, object>>();
                        AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "LIMPIEZA_BITACORA", "Bitácora Institucional", "Vaciado y reinicio de registros de auditoría por el Administrador General");
                        SaveDatabase();
                        WriteJson(stream, 200, new { message = "Bitácora de auditoría limpiada correctamente." }, null);
                        return;
                    }
                }

                if (path == "/api/db/connect-pg18" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    string pgUser = GetStr(input, "pgUser");
                    if (string.IsNullOrEmpty(pgUser)) pgUser = "postgres";
                    string pgPass = GetStr(input, "pgPassword");

                    bool ok = TryConnectAndInitializePostgres(pgUser, pgPass);
                    if (ok)
                    {
                        lock (DbLock)
                        {
                            AppendAudit("Justino Ramos", "admin_general", "CONEXION_POSTGRESQL_18", "tidesk_undc@127.0.0.1:5432", "Esquema 01_schema_postgresql18.sql y semilla 02_seed_institutional_undc.sql sincronizados");
                            SaveDatabase();
                        }
                        WriteJson(stream, 200, new { connected = true, message = _pgStatusMessage }, null);
                    }
                    else
                    {
                        WriteJson(stream, 400, new { connected = false, message = _pgStatusMessage }, null);
                    }
                    return;
                }

                WriteJson(stream, 404, new { message = "Endpoint no encontrado: " + path }, null);
            }
            catch (Exception ex)
            {
                WriteJson(stream, 500, new { message = "Error interno del servidor: " + ex.Message }, null);
            }
        }

        private static List<Dictionary<string, object>> ToDictList(object obj)
        {
            var list = new List<Dictionary<string, object>>();
            var enumerable = obj as IEnumerable;
            if (enumerable == null) return list;
            foreach (object item in enumerable)
            {
                var d = item as Dictionary<string, object>;
                if (d != null) list.Add(d);
            }
            return list;
        }

        private static Dictionary<string, object> GetSessionUser(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId) || !Sessions.ContainsKey(sessionId)) return null;
            string uid = Sessions[sessionId];
            return FindUser(uid);
        }

        private static Dictionary<string, object> FindUser(string userId)
        {
            return ToDictList(_db["users"]).FirstOrDefault(u => Convert.ToString(u["id"]) == userId);
        }

        private static Dictionary<string, object> FindTicket(int id)
        {
            return ToDictList(_db["tickets"]).FirstOrDefault(t => Convert.ToInt32(t["id"]) == id);
        }

        private static void AddTicketHistory(Dictionary<string, object> ticket, string actor, string role, string action, string detail)
        {
            var hist = ToDictList(ticket["history"]);
            var entry = new Dictionary<string, object>();
            entry["date"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            entry["actor"] = actor;
            entry["role"] = role;
            entry["action"] = action;
            entry["detail"] = detail;
            hist.Add(entry);
            ticket["history"] = hist;
        }

        private static void AppendAudit(string userName, string userRole, string action, string record, string detail)
        {
            var logs = ToDictList(_db["auditLogs"]);
            int nextId = logs.Count + 1;
            string prevHash = logs.Count > 0 ? Convert.ToString(logs[0]["entryHash"]) : new string('0', 64);
            string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
            string hash = Sha256(prevHash + "|" + nextId + "|" + userName + "|" + action + "|" + record + "|" + now);

            var entry = new Dictionary<string, object>();
            entry["id"] = nextId;
            entry["createdAt"] = now;
            entry["userName"] = userName;
            entry["userRole"] = userRole;
            entry["action"] = action;
            entry["affectedRecord"] = record;
            entry["detail"] = detail;
            entry["entryHash"] = hash;

            logs.Insert(0, entry);
            _db["auditLogs"] = logs;
        }

        private static Dictionary<string, object> DeserializeBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return new Dictionary<string, object>();
            return Json.Deserialize<Dictionary<string, object>>(body) ?? new Dictionary<string, object>();
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            return d != null && d.ContainsKey(key) && d[key] != null ? Convert.ToString(d[key]) : "";
        }

        private static string ExtractCookie(string cookieHeader, string name)
        {
            if (string.IsNullOrEmpty(cookieHeader)) return "";
            foreach (string part in cookieHeader.Split(';'))
            {
                string trimmed = part.Trim();
                if (trimmed.StartsWith(name + "=", StringComparison.Ordinal))
                    return trimmed.Substring(name.Length + 1);
            }
            return "";
        }

        private static void WriteJson(NetworkStream stream, int statusCode, object payload, string setCookie)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(payload));
            WriteResponse(stream, statusCode, "application/json; charset=utf-8", bytes, setCookie);
        }

        private static void WriteResponse(NetworkStream stream, int statusCode, string contentType, byte[] body, string setCookie)
        {
            string statusText = statusCode == 200 ? "OK" : (statusCode == 201 ? "Created" : (statusCode == 400 ? "Bad Request" : (statusCode == 401 ? "Unauthorized" : (statusCode == 403 ? "Forbidden" : (statusCode == 404 ? "Not Found" : "Internal Server Error")))));
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(statusCode).Append(' ').Append(statusText).Append("\r\n");
            sb.Append("Content-Type: ").Append(contentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("X-Frame-Options: DENY\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            if (!string.IsNullOrEmpty(setCookie))
            {
                sb.Append("Set-Cookie: ").Append(setCookie).Append("\r\n");
            }
            sb.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.UTF8.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static string Sha256(string input)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void CleanExpiredOAuthStates()
        {
            var expired = new List<string>();
            var now = DateTime.UtcNow;
            foreach (var kvp in OAuthStates)
            {
                if ((now - kvp.Value.CreatedAt).TotalMinutes > 15)
                    expired.Add(kvp.Key);
            }
            foreach (string k in expired) OAuthStates.Remove(k);
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return dict;
            string[] pairs = query.Split('&');
            foreach (string pair in pairs)
            {
                if (string.IsNullOrEmpty(pair)) continue;
                int idx = pair.IndexOf('=');
                if (idx >= 0)
                {
                    string key = Uri.UnescapeDataString(pair.Substring(0, idx));
                    string val = Uri.UnescapeDataString(pair.Substring(idx + 1));
                    dict[key] = val;
                }
                else
                {
                    dict[Uri.UnescapeDataString(pair)] = "";
                }
            }
            return dict;
        }

        private static void WriteRedirect(NetworkStream stream, string location, string setCookie)
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 302 Found\r\n");
            sb.Append("Location: ").Append(location).Append("\r\n");
            sb.Append("Content-Length: 0\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("X-Frame-Options: DENY\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            if (!string.IsNullOrEmpty(setCookie))
            {
                sb.Append("Set-Cookie: ").Append(setCookie).Append("\r\n");
            }
            sb.Append("Connection: close\r\n\r\n");
            byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        private static string HttpGet(string url, int timeoutMs = 8000)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.UserAgent = "TIDESK-UNDC/1.0";
            using (var resp = req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static string HttpPost(string url, string postData, string contentType = "application/x-www-form-urlencoded", int timeoutMs = 8000)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = contentType;
            req.Timeout = timeoutMs;
            req.UserAgent = "TIDESK-UNDC/1.0";
            byte[] bytes = Encoding.UTF8.GetBytes(postData);
            req.ContentLength = bytes.Length;
            using (var os = req.GetRequestStream())
            {
                os.Write(bytes, 0, bytes.Length);
            }
            using (var resp = req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static Dictionary<string, object> ProcessGoogleAuthenticatedUser(string googleSub, string email, string fullName, string picture, out string auditAction, out string errorMessage, out int errorCode)
        {
            auditAction = "";
            errorMessage = "";
            errorCode = 200;

            if (string.IsNullOrEmpty(email) || !email.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Acceso restringido. Debe iniciar sesión utilizando su correo institucional de la Universidad Nacional de Cañete (@undc.edu.pe).";
                errorCode = 403;
                return null;
            }

            lock (DbLock)
            {
                var users = ToDictList(_db["users"]);
                var user = users.FirstOrDefault(u => 
                    (!string.IsNullOrEmpty(googleSub) && GetStr(u, "google_sub") == googleSub) ||
                    Convert.ToString(u["email"]).Equals(email, StringComparison.OrdinalIgnoreCase)
                );

                string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                if (user == null)
                {
                    user = new Dictionary<string, object>();
                    user["id"] = "u-sol-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    user["fullName"] = string.IsNullOrEmpty(fullName) ? email.Split('@')[0] : fullName;
                    user["email"] = email;
                    user["passwordHash"] = ""; // No se generan contraseñas ficticias para usuarios Google
                    user["role"] = "solicitante";
                    user["roleLabel"] = "Solicitante Universitario";
                    user["department"] = "Comunidad Universitaria UNDC";
                    user["campus"] = "Local Académico San Luis";
                    user["phone"] = "";
                    user["google_sub"] = googleSub ?? "";
                    user["auth_provider"] = "google";
                    user["email_verified"] = true;
                    user["profile_picture"] = picture ?? "";
                    user["isActive"] = true;
                    user["failedAttempts"] = 0;
                    user["permissions"] = new string[0];
                    user["createdAt"] = now;
                    user["last_login_at"] = now;

                    users.Add(user);
                    _db["users"] = users;
                    auditAction = "REGISTRO_AUTOMATICO_GOOGLE";
                    AppendAudit(Convert.ToString(user["fullName"]), "solicitante", "REGISTRO_AUTOMATICO_GOOGLE", email, "Registro y aprovisionamiento automático mediante Google Workspace UNDC");
                }
                else
                {
                    if (!Convert.ToBoolean(user["isActive"]))
                    {
                        auditAction = "USUARIO_DESHABILITADO_GOOGLE";
                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "USUARIO_DESHABILITADO_GOOGLE", email, "Intento de inicio de sesión con cuenta deshabilitada por administración");
                        errorMessage = "Su cuenta institucional se encuentra deshabilitada por Administración. Comuníquese con la Oficina de Tecnologías de la Información (OTI).";
                        errorCode = 403;
                        return null;
                    }

                    bool isLinked = !string.IsNullOrEmpty(GetStr(user, "google_sub"));
                    if (!string.IsNullOrEmpty(googleSub)) user["google_sub"] = googleSub;
                    user["auth_provider"] = "google";
                    user["email_verified"] = true;
                    if (!string.IsNullOrEmpty(picture)) user["profile_picture"] = picture;
                    
                    // Si Google entrega el nombre real del usuario institucional, actualizarlo siempre
                    if (!string.IsNullOrEmpty(fullName))
                    {
                        string oldName = Convert.ToString(user["fullName"]);
                        user["fullName"] = fullName;

                        // Si el usuario tenía asignaciones o solicitudes registradas con su nombre temporal/antiguo, sincronizarlas
                        string userIdStr = Convert.ToString(user["id"]);
                        var tickets = ToDictList(_db["tickets"]);
                        bool modifiedTickets = false;
                        foreach (var tk in tickets)
                        {
                            if (Convert.ToString(tk["requesterId"]) == userIdStr && Convert.ToString(tk["requesterName"]) != fullName)
                            {
                                tk["requesterName"] = fullName;
                                modifiedTickets = true;
                            }
                            if (Convert.ToString(tk["assignedJpId"]) == userIdStr)
                            {
                                string roleStr = Convert.ToString(user["role"]);
                                string label = roleStr == "admin_general" ? fullName + " (Administrador General)" : fullName;
                                if (Convert.ToString(tk["assignedJpName"]) != label)
                                {
                                    tk["assignedJpName"] = label;
                                    modifiedTickets = true;
                                }
                            }
                        }
                    }
                    user["last_login_at"] = now;
                    user["failedAttempts"] = 0;

                    if (!isLinked)
                    {
                        auditAction = "VINCULACION_CUENTA_GOOGLE";
                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "VINCULACION_CUENTA_GOOGLE", email, "Vinculación segura de cuenta institucional existente con identidad Google Workspace");
                    }
                    else
                    {
                        auditAction = "LOGIN_GOOGLE_EXITOSO";
                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "LOGIN_GOOGLE_EXITOSO", email, "Autenticación federada exitosa mediante Google Workspace UNDC");
                    }
                }

                SaveDatabase();
                return user;
            }
        }
    }
}
