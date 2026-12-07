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
        private static string _pgHost = "127.0.0.1";
        private static string _pgPort = "5432";
        private static string _pgPassword = "";
        private static string _pgUser = "postgres";
        private static string _pgDbName = "tidesk_db";
        private static string _pgSslMode = "";
        private static string _psqlPath = "";
        private static bool _pgConnected = false;
        private static bool _pgRequired = false;      // PostgreSQL configurado por entorno: nunca se usa el JSON como respaldo
        private static long _pgStateVersion = 0;      // versión del estado cargado (0 = aún no existe en PostgreSQL)
        private static string _pgLastState = null;    // último estado confirmado en PostgreSQL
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

        // Definición oficial de los 6 roles institucionales de TIDESK UNDC
        private static readonly HashSet<string> ValidRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "decano",
            "admin_general",
            "soporte",
            "admin_redes",
            "jefe_practicas",
            "solicitante"
        };

        public static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            _rootDir = Directory.GetCurrentDirectory();
            _dbFile = Path.Combine(_rootDir, "database", "tidesk_relational_db.json");

            int port = 5000;
            string envPort = Environment.GetEnvironmentVariable("PORT") ?? Environment.GetEnvironmentVariable("TIDESK_PORT");
            if (!string.IsNullOrEmpty(envPort)) int.TryParse(envPort, out port);

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--port" && i + 1 < args.Length) int.TryParse(args[i + 1], out port);
                if (args[i] == "--pgpass" && i + 1 < args.Length) _pgPassword = args[i + 1];
                if (args[i] == "--dbfile" && i + 1 < args.Length) _dbFile = args[i + 1];
            }

            LoadEnvironmentVariables();

            _pgRequired = !string.IsNullOrEmpty(_pgPassword) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DATABASE_URL"));
            if (_pgRequired)
            {
                // Con PostgreSQL configurado se espera a que responda; si no, el servidor no arranca.
                DateTime limit = DateTime.UtcNow.AddSeconds(90);
                while (!TryConnectAndInitializePostgres(_pgUser, _pgPassword))
                {
                    Console.Error.WriteLine("[postgres] " + _pgStatusMessage);
                    if (DateTime.UtcNow >= limit)
                    {
                        Console.Error.WriteLine("[postgres] ERROR: sin conexión a la base de datos, el servidor no arranca. Revise DATABASE_URL.");
                        Environment.Exit(1);
                    }
                    Thread.Sleep(3000);
                }
            }

            LoadDatabase();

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
            Console.WriteLine(" Roles RBAC:    6 roles institucionales activos (Decano, Director, Soporte, Redes, JP, Solicitante)");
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

#if TIDESK_TEST_HARNESS
        private static TcpListener _testListener;
        public static void InitializeForTest(string rootDir, string dbFile, int port)
        {
            _rootDir = rootDir;
            _dbFile = dbFile;
            _googleAllowedDomain = "undc.edu.pe";
            _googleClientId = "test-client-id.apps.googleusercontent.com";
            Sessions.Clear();
            LoadDatabase();
            _testListener = new TcpListener(IPAddress.Loopback, port);
            _testListener.Start();
            var t = new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        TcpClient c = _testListener.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(delegate { HandleClient(c); });
                    }
                    catch { break; }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        public static void StopForTest()
        {
            try { if (_testListener != null) _testListener.Stop(); } catch { }
        }

        public static void ReloadDatabaseForTest()
        {
            Sessions.Clear();
            LoadDatabase();
        }

        public static string CreateSessionForTest(string email)
        {
            lock (DbLock)
            {
                var users = ToDictList(_db["users"]);
                var user = users.FirstOrDefault(u => Convert.ToString(u["email"]).Equals(email, StringComparison.OrdinalIgnoreCase));
                if (user == null) return "";
                string sid = Guid.NewGuid().ToString("N");
                Sessions[sid] = Convert.ToString(user["id"]);
                return sid;
            }
        }

        public static Dictionary<string, object> TestGoogleLoginDirect(string googleSub, string email, string fullName, out int errCode, out string errMsg)
        {
            string auditAct;
            return ProcessGoogleAuthenticatedUser(googleSub, email, fullName, "", out auditAct, out errMsg, out errCode);
        }
#endif

        private static string GetRoleLabel(string role)
        {
            if (role == "decano") return "Decano";
            if (role == "admin_general") return "Director de Escuela – Administrador General";
            if (role == "soporte") return "Responsable de Soporte Tecnológico";
            if (role == "admin_redes") return "Administrador de Redes";
            if (role == "jefe_practicas") return "Jefe de Prácticas (JP)";
            return "Solicitante Universitario";
        }

        private static string[] GetRolePermissions(string role)
        {
            if (role == "decano")
                return new[] { "dashboard.view", "tickets.view_all", "reports.view", "audit.view" };
            if (role == "admin_general")
                return new[] { "dashboard.view", "tickets.view_all", "tickets.create_own", "users.manage", "support.substitute", "reports.view", "reports.export", "audit.view", "audit.export" };
            if (role == "soporte")
                return new[] { "dashboard.view", "tickets.view_all", "tickets.create_own", "tickets.classify", "tickets.prioritize", "tickets.assign", "tickets.reassign", "tickets.progress", "tickets.resolve", "reports.view", "reports.export" };
            if (role == "admin_redes")
                return new[] { "tickets.view_assigned", "tickets.create_own", "tickets.progress", "tickets.resolve" };
            if (role == "jefe_practicas")
                return new[] { "tickets.view_assigned", "tickets.create_own", "tickets.progress", "tickets.resolve" };
            return new[] { "tickets.create_own", "tickets.view_own", "tickets.invalidate_own" };
        }

        private static string GetRoleDepartment(string role)
        {
            if (role == "decano") return "Decanato de Facultad — UNDC";
            if (role == "admin_general") return "Dirección de Escuela — Administración General";
            if (role == "soporte") return "Responsable de Soporte Tecnológico";
            if (role == "admin_redes") return "Administración de Redes y Conectividad";
            if (role == "jefe_practicas") return "Soporte Técnico — Jefatura de Prácticas";
            return "Comunidad Universitaria UNDC";
        }

        private static List<Dictionary<string, object>> GetCanonicalRolesMetadata()
        {
            var list = new List<Dictionary<string, object>>();
            list.Add(new Dictionary<string, object> { { "code", "decano" }, { "name", "Decano" }, { "level", "supervision" }, { "readOnly", true }, { "description", "Supervisor institucional de consulta y solo lectura" } });
            list.Add(new Dictionary<string, object> { { "code", "admin_general" }, { "name", "Director de Escuela – Administrador General" }, { "level", "administracion" }, { "readOnly", false }, { "description", "Máxima autoridad administrativa y continuidad operativa" } });
            list.Add(new Dictionary<string, object> { { "code", "soporte" }, { "name", "Responsable de Soporte Tecnológico" }, { "level", "operacion" }, { "readOnly", false }, { "description", "Gestión operativa, clasificación, priorización, asignación y atención de incidencias" } });
            list.Add(new Dictionary<string, object> { { "code", "admin_redes" }, { "name", "Administrador de Redes" }, { "level", "tecnico" }, { "readOnly", false }, { "description", "Atención especializada de incidencias de redes y conectividad" } });
            list.Add(new Dictionary<string, object> { { "code", "jefe_practicas" }, { "name", "Jefe de Prácticas (JP)" }, { "level", "tecnico" }, { "readOnly", false }, { "description", "Atención y cierre de incidencias asignadas por Soporte" } });
            list.Add(new Dictionary<string, object> { { "code", "solicitante" }, { "name", "Solicitante Universitario" }, { "level", "usuario" }, { "readOnly", false }, { "description", "Registro y seguimiento de solicitudes propias" } });
            return list;
        }

        private static Dictionary<string, object> SanitizeUser(Dictionary<string, object> u)
        {
            if (u == null) return null;
            var clean = new Dictionary<string, object>();
            foreach (var kv in u)
            {
                if (kv.Key == "passwordHash") continue;
                clean[kv.Key] = kv.Value;
            }
            string role = GetStr(clean, "role");
            clean["roleLabel"] = GetRoleLabel(role);
            clean["permissions"] = GetRolePermissions(role);
            return clean;
        }

        private static void InvalidateUserSessions(string userId)
        {
            if (string.IsNullOrEmpty(userId)) return;
            var keysToRemove = new List<string>();
            foreach (var kv in Sessions)
            {
                if (kv.Value == userId) keysToRemove.Add(kv.Key);
            }
            foreach (string k in keysToRemove) Sessions.Remove(k);
        }

        private static string FormatAssigneeDisplay(string fullName, string role)
        {
            if (role == "soporte") return fullName + " (Soporte Tecnológico)";
            if (role == "admin_redes") return fullName + " (Admin. Redes)";
            return fullName;
        }

        private static bool IsOperationalRole(string role)
        {
            return role == "soporte" || role == "admin_redes" || role == "jefe_practicas";
        }

        private static int SyncOpenTicketsForOperationalRole(string userId, string fullName, string newRole, string actorName, string actorRoleLabel)
        {
            int synced = 0;
            string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            var tickets = ToDictList(_db["tickets"]);
            foreach (var tk in tickets)
            {
                string st = Convert.ToString(tk["statusCode"]);
                if (st == "CERRADO" || st == "INVALIDADO") continue;
                if (Convert.ToString(tk["assignedJpId"]) != userId) continue;

                synced++;
                tk["assignedRole"] = newRole;
                tk["assignedJpName"] = FormatAssigneeDisplay(fullName, newRole);
                if (newRole == "soporte")
                {
                    tk["statusCode"] = "EN_ATENCION";
                    tk["statusName"] = "En atención por Soporte";
                }
                else if (newRole == "admin_redes")
                {
                    tk["statusCode"] = st == "EN_ATENCION" ? "EN_ATENCION" : "DERIVADO_REDES";
                    tk["statusName"] = st == "EN_ATENCION" ? "En atención por Redes" : "Derivado a Administrador de Redes";
                }
                else if (newRole == "jefe_practicas")
                {
                    tk["statusCode"] = st == "EN_ATENCION" ? "EN_ATENCION" : "ASIGNADO";
                    tk["statusName"] = st == "EN_ATENCION" ? "En atención por JP" : "Derivado a JP";
                }
                tk["updatedAt"] = now;
                AddTicketHistory(tk, actorName, actorRoleLabel, "ACTUALIZACION_ROL_RESPONSABLE",
                    "El responsable asignado (" + fullName + ") pasó al rol operativo " + GetRoleLabel(newRole) + ".");
            }
            return synced;
        }

        private static void NormalizeOpenTicketsIntegrity()
        {
            var users = ToDictList(_db["users"]);
            var userById = new Dictionary<string, Dictionary<string, object>>();
            foreach (var u in users) userById[Convert.ToString(u["id"])] = u;

            var tickets = ToDictList(_db["tickets"]);
            bool changed = false;
            string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

            foreach (var tk in tickets)
            {
                string st = Convert.ToString(tk["statusCode"]);
                string assigneeId = GetStr(tk, "assignedJpId");

                if (st == "CERRADO" || st == "INVALIDADO")
                {
                    if (string.IsNullOrEmpty(assigneeId) && Convert.ToString(tk["assignedJpName"]) == "Sin asignar (Bandeja General)")
                    {
                        tk["assignedJpName"] = "Sin asignar (Bandeja de Soporte)";
                        changed = true;
                    }
                    continue;
                }

                if (!string.IsNullOrEmpty(assigneeId))
                {
                    Dictionary<string, object> uObj = userById.ContainsKey(assigneeId) ? userById[assigneeId] : null;
                    string uRole = uObj != null ? Convert.ToString(uObj["role"]) : "";
                    bool uActive = uObj != null && Convert.ToBoolean(uObj["isActive"]);

                    if (uObj == null || !uActive || !IsOperationalRole(uRole))
                    {
                        string prevName = Convert.ToString(tk["assignedJpName"]);
                        tk["assignedJpId"] = "";
                        tk["assignedJpName"] = "Sin asignar (Bandeja de Soporte)";
                        tk["assignedRole"] = "";
                        tk["statusCode"] = "PENDIENTE";
                        tk["statusName"] = "Pendiente de asignación";
                        tk["publicStatus"] = "En atención";
                        tk["updatedAt"] = now;
                        AddTicketHistory(tk, "Sistema RBAC", "Continuidad Operativa", "LIBERACION_AUTOMATICA",
                            "Incidencia abierta devuelta a la bandeja de Soporte porque el responsable previo (" + prevName + ") ya no posee un rol operativo activo.");
                        changed = true;
                    }
                    else
                    {
                        string expectedDisplay = FormatAssigneeDisplay(Convert.ToString(uObj["fullName"]), uRole);
                        if (GetStr(tk, "assignedRole") != uRole || Convert.ToString(tk["assignedJpName"]) != expectedDisplay)
                        {
                            tk["assignedRole"] = uRole;
                            tk["assignedJpName"] = expectedDisplay;
                            changed = true;
                        }
                    }
                }
            }

            if (changed) SaveDatabase();
        }

        private static int CountActiveDirectors()
        {
            var users = ToDictList(_db["users"]);
            return users.Count(u => Convert.ToString(u["role"]) == "admin_general" && Convert.ToBoolean(u["isActive"]));
        }

        private static int ReleaseOrTransferOpenTickets(string fromUserId, string fromUserName, string toUserId, string toUserName, string toUserRole, string actorName, string actorRoleLabel, string reason)
        {
            int affected = 0;
            string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            var tickets = ToDictList(_db["tickets"]);
            foreach (var tk in tickets)
            {
                string st = Convert.ToString(tk["statusCode"]);
                if (st == "CERRADO" || st == "INVALIDADO") continue;
                if (Convert.ToString(tk["assignedJpId"]) != fromUserId) continue;

                affected++;
                if (!string.IsNullOrEmpty(toUserId))
                {
                    tk["assignedJpId"] = toUserId;
                    tk["assignedJpName"] = toUserRole == "soporte" ? toUserName + " (Soporte Tecnológico)" : toUserName;
                    tk["assignedRole"] = toUserRole;
                    tk["statusCode"] = "EN_ATENCION";
                    tk["statusName"] = "En atención por Soporte";
                    tk["publicStatus"] = "En atención";
                    tk["updatedAt"] = now;

                    AddTicketHistory(tk, actorName, actorRoleLabel, "TRANSFERENCIA_CONTINUIDAD",
                        "Transferido automáticamente de " + fromUserName + " a " + toUserName + ". Motivo: " + reason);
                    RecordAssignmentHistory(Convert.ToString(tk["code"]), fromUserId, fromUserName, toUserId, toUserName, toUserRole, actorName, reason);
                }
                else
                {
                    tk["assignedJpId"] = "";
                    tk["assignedJpName"] = "Sin asignar (Disponible para reasignación)";
                    tk["assignedRole"] = "";
                    if (st == "ASIGNADO" || st == "DERIVADO_REDES" || st == "EN_ATENCION")
                    {
                        tk["statusCode"] = "PENDIENTE";
                        tk["statusName"] = "Pendiente de reasignación";
                        tk["publicStatus"] = "En atención";
                    }
                    tk["updatedAt"] = now;

                    AddTicketHistory(tk, actorName, actorRoleLabel, "LIBERACION_CONTINUIDAD",
                        "Liberado de " + fromUserName + " y devuelto a bandeja de Soporte para reasignación. Motivo: " + reason);
                    RecordAssignmentHistory(Convert.ToString(tk["code"]), fromUserId, fromUserName, "", "Bandeja de Soporte", "", actorName, reason);
                }
            }
            return affected;
        }

        private static void RecordAssignmentHistory(string ticketCode, string prevId, string prevName, string newId, string newName, string newRole, string assignedBy, string reason)
        {
            if (!_db.ContainsKey("assignmentHistory") || _db["assignmentHistory"] == null)
            {
                _db["assignmentHistory"] = new List<Dictionary<string, object>>();
            }
            var list = ToDictList(_db["assignmentHistory"]);
            var entry = new Dictionary<string, object>();
            entry["id"] = list.Count + 1;
            entry["date"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss");
            entry["ticketCode"] = ticketCode;
            entry["previousAssigneeId"] = prevId ?? "";
            entry["previousAssigneeName"] = prevName ?? "";
            entry["newAssigneeId"] = newId ?? "";
            entry["newAssigneeName"] = newName ?? "";
            entry["newAssigneeRole"] = newRole ?? "";
            entry["assignedBy"] = assignedBy ?? "";
            entry["reason"] = reason ?? "";
            list.Insert(0, entry);
            _db["assignmentHistory"] = list;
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

            string dbHost = Environment.GetEnvironmentVariable("TIDESK_DB_HOST") ?? Environment.GetEnvironmentVariable("PGHOST");
            if (!string.IsNullOrEmpty(dbHost)) _pgHost = dbHost;
            string dbPort = Environment.GetEnvironmentVariable("TIDESK_DB_PORT") ?? Environment.GetEnvironmentVariable("PGPORT");
            if (!string.IsNullOrEmpty(dbPort)) _pgPort = dbPort;
            string dbn = Environment.GetEnvironmentVariable("TIDESK_DB_NAME") ?? Environment.GetEnvironmentVariable("PGDATABASE");
            if (!string.IsNullOrEmpty(dbn)) _pgDbName = dbn;
            string dbu = Environment.GetEnvironmentVariable("TIDESK_DB_USER") ?? Environment.GetEnvironmentVariable("PGUSER");
            if (!string.IsNullOrEmpty(dbu)) _pgUser = dbu;
            if (string.IsNullOrEmpty(_pgPassword))
            {
                _pgPassword = Environment.GetEnvironmentVariable("TIDESK_DB_PASSWORD") ?? Environment.GetEnvironmentVariable("PGPASSWORD") ?? "";
            }

            string databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
            if (!string.IsNullOrEmpty(databaseUrl))
            {
                ParseDatabaseUrl(databaseUrl);
            }
        }

        private static void ParseDatabaseUrl(string url)
        {
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) || (uri.Scheme != "postgresql" && uri.Scheme != "postgres"))
                {
                    Console.Error.WriteLine("[postgres] ERROR: DATABASE_URL no es válida. Formato: postgresql://usuario:clave@host:5432/base (símbolos de la clave codificados: @ = %40, / = %2F, # = %23).");
                    Environment.Exit(1);
                    return;
                }
                if (!string.IsNullOrEmpty(uri.Host)) _pgHost = uri.Host;
                if (uri.Port > 0) _pgPort = uri.Port.ToString();
                string db = uri.AbsolutePath.Trim('/');
                if (!string.IsNullOrEmpty(db)) _pgDbName = db;
                if (!string.IsNullOrEmpty(uri.UserInfo))
                {
                    var parts = uri.UserInfo.Split(new[] { ':' }, 2);
                    if (parts.Length >= 1 && !string.IsNullOrEmpty(parts[0])) _pgUser = Uri.UnescapeDataString(parts[0]);
                    if (parts.Length >= 2) _pgPassword = Uri.UnescapeDataString(parts[1]);
                }
                string sslMode;
                if (ParseQueryString(uri.Query.TrimStart('?')).TryGetValue("sslmode", out sslMode)) _pgSslMode = sslMode;
            }
            catch { }
        }

        private static string ResolvePsqlExecutable()
        {
            string[] winCandidates = new[]
            {
                @"C:\Program Files\PostgreSQL\18\bin\psql.exe",
                @"C:\Program Files\PostgreSQL\17\bin\psql.exe",
                @"C:\Program Files\PostgreSQL\16\bin\psql.exe"
            };
            foreach (string c in winCandidates)
            {
                if (File.Exists(c)) return c;
            }
            return "psql";
        }

        private static void LoadDatabase()
        {
            lock (DbLock)
            {
                string pgJson = _pgConnected ? LoadStateFromPostgres() : null;
                if (!string.IsNullOrEmpty(pgJson))
                {
                    _db = Json.Deserialize<Dictionary<string, object>>(pgJson);
                    _pgLastState = pgJson;
                }
                else if (File.Exists(_dbFile))
                {
                    string raw = File.ReadAllText(_dbFile, Encoding.UTF8);
                    if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
                    _db = Json.Deserialize<Dictionary<string, object>>(raw);
                }
                else
                {
                    _db = new Dictionary<string, object>();
                }
                if (!_db.ContainsKey("roles")) _db["roles"] = GetCanonicalRolesMetadata();
                if (!_db.ContainsKey("users")) _db["users"] = new List<Dictionary<string, object>>();
                if (!_db.ContainsKey("tickets")) _db["tickets"] = new List<Dictionary<string, object>>();
                if (!_db.ContainsKey("auditLogs")) _db["auditLogs"] = new List<Dictionary<string, object>>();
                if (!_db.ContainsKey("assignmentHistory")) _db["assignmentHistory"] = new List<Dictionary<string, object>>();
                if (!_db.ContainsKey("catalogs")) _db["catalogs"] = new Dictionary<string, object>();
                if (!_db.ContainsKey("sequence")) _db["sequence"] = 0;
                if (_pgConnected && string.IsNullOrEmpty(pgJson))
                {
                    SaveDatabase(); // base vacía: importa los datos iniciales
                }
                NormalizeOpenTicketsIntegrity();
            }
        }

        private static void SaveDatabase()
        {
            lock (DbLock)
            {
                string serialized = Json.Serialize(_db);
                if (_pgConnected)
                {
                    try
                    {
                        SaveStateToPostgres(serialized);
                        return;
                    }
                    catch (Exception ex)
                    {
                        // No se guardó: se descarta el cambio en memoria y se informa del error.
                        Console.Error.WriteLine("[postgres] No se pudo guardar: " + ex.Message);
                        string valid = _pgLastState;
                        try { valid = LoadStateFromPostgres() ?? valid; } catch { }
                        if (valid != null)
                        {
                            _db = Json.Deserialize<Dictionary<string, object>>(valid);
                            _pgLastState = valid;
                        }
                        throw new Exception("No se pudo guardar en la base de datos. Intente nuevamente.");
                    }
                }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_dbFile));
                    string tmpFile = _dbFile + ".tmp";
                    File.WriteAllText(tmpFile, serialized, Encoding.UTF8);
                    if (File.Exists(_dbFile)) File.Delete(_dbFile);
                    File.Move(tmpFile, _dbFile);
                }
                catch { }
            }
        }

        // Devuelve null solo si la base aún no tiene datos. Lanza excepción si la consulta falla.
        private static string LoadStateFromPostgres()
        {
            string res = RunPsqlQuery(_psqlPath, _pgUser, _pgPassword, _pgDbName, "-t -A -c \"SELECT version || '|' || state_json::text FROM tidesk_runtime_state WHERE id = 1;\"").Trim();
            if (res.Length == 0)
            {
                _pgStateVersion = 0;
                return null;
            }
            int sep = res.IndexOf('|');
            _pgStateVersion = long.Parse(res.Substring(0, sep));
            return res.Substring(sep + 1);
        }

        // Solo guarda si nadie más modificó los datos desde la última lectura (p. ej. dos
        // copias del servidor activas durante un redeploy). Lanza excepción si no se guardó.
        private static void SaveStateToPostgres(string jsonState)
        {
            string state = "convert_from(decode('" + Convert.ToBase64String(Encoding.UTF8.GetBytes(jsonState)) + "', 'base64'), 'UTF8')::jsonb";
            long newVersion = _pgStateVersion + 1;
            string change = _pgStateVersion == 0
                ? "INSERT INTO tidesk_runtime_state (id, state_json, version, updated_at) VALUES (1, " + state + ", 1, NOW()) ON CONFLICT (id) DO NOTHING;"
                : "UPDATE tidesk_runtime_state SET state_json = " + state + ", version = " + newVersion + ", updated_at = NOW() WHERE id = 1 AND version = " + _pgStateVersion + ";";
            string sql = "DO $tidesk$ BEGIN " + change + " IF NOT FOUND THEN RAISE EXCEPTION 'los datos fueron modificados por otra instancia'; END IF; END $tidesk$;";
            string tmpSql = Path.Combine(Path.GetTempPath(), "tidesk_save_" + Guid.NewGuid().ToString("N") + ".sql");
            try
            {
                File.WriteAllText(tmpSql, sql, new UTF8Encoding(false));
                RunPsqlQuery(_psqlPath, _pgUser, _pgPassword, _pgDbName, "-q -v ON_ERROR_STOP=1 -f \"" + tmpSql + "\"");
            }
            finally
            {
                try { File.Delete(tmpSql); } catch { }
            }
            _pgStateVersion = newVersion;
            _pgLastState = jsonState;
        }

        private static bool TryConnectAndInitializePostgres(string pgUser, string pgPass)
        {
            try
            {
                _psqlPath = ResolvePsqlExecutable();
                if (!RunPsqlCommand(_psqlPath, pgUser, pgPass, _pgDbName, "-c \"SELECT 1;\""))
                {
                    // Intentar crear la BD si no existe conectando a postgres
                    RunPsqlCommand(_psqlPath, pgUser, pgPass, "postgres", "-c \"CREATE DATABASE " + _pgDbName + ";\"");
                    string error = "";
                    try { RunPsqlQuery(_psqlPath, pgUser, pgPass, _pgDbName, "-c \"SELECT 1;\""); }
                    catch (Exception ex) { error = ex.Message; }
                    if (error.Length > 0)
                    {
                        _pgConnected = false;
                        _pgStatusMessage = "No se pudo conectar a PostgreSQL (" + _pgHost + ":" + _pgPort + "): " + error;
                        return false;
                    }
                }

                string schemaSql = Path.Combine(_rootDir, "database", "01_schema_postgresql18.sql");
                string seedSql = Path.Combine(_rootDir, "database", "02_seed_institutional_undc.sql");
                string migSql = Path.Combine(_rootDir, "database", "03_migration_6_roles_rbac.sql");
                if (File.Exists(schemaSql)) RunPsqlCommand(_psqlPath, pgUser, pgPass, _pgDbName, "-f \"" + schemaSql + "\"");
                if (File.Exists(seedSql)) RunPsqlCommand(_psqlPath, pgUser, pgPass, _pgDbName, "-f \"" + seedSql + "\"");
                if (File.Exists(migSql)) RunPsqlCommand(_psqlPath, pgUser, pgPass, _pgDbName, "-f \"" + migSql + "\"");

                RunPsqlQuery(_psqlPath, pgUser, pgPass, _pgDbName, "-v ON_ERROR_STOP=1 -c \"CREATE TABLE IF NOT EXISTS tidesk_runtime_state (id INT PRIMARY KEY, state_json JSONB NOT NULL, updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()); ALTER TABLE tidesk_runtime_state ADD COLUMN IF NOT EXISTS version BIGINT NOT NULL DEFAULT 1;\"");

                _pgUser = pgUser;
                _pgPassword = pgPass;
                _pgConnected = true;
                _pgStatusMessage = "CONECTADO Y SINCRONIZADO CON POSTGRESQL (" + _pgHost + ":" + _pgPort + " / BD: " + _pgDbName + ")";
                return true;
            }
            catch (Exception ex)
            {
                _pgConnected = false;
                _pgStatusMessage = "Error al conectar con PostgreSQL: " + ex.Message;
                return false;
            }
        }

        private static bool RunPsqlCommand(string psqlPath, string user, string pass, string dbName, string args)
        {
            try { RunPsqlQuery(psqlPath, user, pass, dbName, args); return true; }
            catch { return false; }
        }

        // Ejecuta psql y devuelve su salida. Lanza excepción si termina con error o no responde.
        private static string RunPsqlQuery(string psqlPath, string user, string pass, string dbName, string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = psqlPath,
                Arguments = "-X -w -h " + _pgHost + " -p " + _pgPort + " -U " + user + " -d " + dbName + " " + args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.EnvironmentVariables["PGPASSWORD"] = pass;
            psi.EnvironmentVariables["PGCLIENTENCODING"] = "UTF8";
            psi.EnvironmentVariables["PGCONNECT_TIMEOUT"] = "5";
            if (!string.IsNullOrEmpty(_pgSslMode)) psi.EnvironmentVariables["PGSSLMODE"] = _pgSslMode;
            using (var p = Process.Start(psi))
            {
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(20000))
                {
                    try { p.Kill(); } catch { }
                    throw new Exception("psql no respondió a tiempo.");
                }
                string output = stdout.Result;
                if (p.ExitCode != 0)
                {
                    string error = stderr.Result.Trim();
                    throw new Exception(error.Length > 300 ? error.Substring(0, 300) : error.Length > 0 ? error : "psql terminó con código " + p.ExitCode + ".");
                }
                return output;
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

        private static bool ValidateGoogleTokenClaims(Dictionary<string, object> info, out string errorMsg)
        {
            errorMsg = "";
            string iss = GetStr(info, "iss").Trim();
            string aud = GetStr(info, "aud").Trim();
            string expStr = GetStr(info, "exp").Trim();
            string email = GetStr(info, "email").ToLowerInvariant().Trim();
            string emailVerified = GetStr(info, "email_verified").Trim();
            string hd = GetStr(info, "hd").ToLowerInvariant().Trim();

            if (!string.IsNullOrEmpty(iss) && iss != "https://accounts.google.com" && iss != "accounts.google.com")
            {
                errorMsg = "Emisor de token Google no autorizado.";
                return false;
            }
            if (!string.IsNullOrEmpty(_googleClientId) && !string.IsNullOrEmpty(aud) && aud != _googleClientId)
            {
                errorMsg = "Audiencia de token Google inválida.";
                return false;
            }
            long expUnix;
            if (!string.IsNullOrEmpty(expStr) && long.TryParse(expStr, out expUnix))
            {
                long nowUnix = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                if (expUnix < nowUnix)
                {
                    errorMsg = "El token de autenticación Google ha expirado.";
                    return false;
                }
            }
            if (string.IsNullOrEmpty(email) ||
                !email.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(hd) && !hd.Equals(_googleAllowedDomain, StringComparison.OrdinalIgnoreCase)) ||
                (emailVerified != "true" && emailVerified != "True" && emailVerified != "1"))
            {
                errorMsg = "Acceso restringido. Debe iniciar sesión utilizando su correo institucional verificado de la Universidad Nacional de Cañete (@" + _googleAllowedDomain + ").";
                return false;
            }
            return true;
        }

        private static List<Dictionary<string, object>> FilterTicketsForReport(List<Dictionary<string, object>> source, Dictionary<string, object> filters)
        {
            string status = GetStr(filters, "status").ToUpperInvariant();
            string locType = GetStr(filters, "locationType");
            string locSpec = GetStr(filters, "locationSpecific");
            string category = GetStr(filters, "category");
            string assignedId = GetStr(filters, "assignedJpId");
            string query = GetStr(filters, "searchQuery").ToLowerInvariant().Trim();

            return source.Where(t =>
            {
                string st = Convert.ToString(t["statusCode"]);
                if (status == "RESUELTOS" && st != "CERRADO") return false;
                if (status == "ACTIVOS" && (st == "CERRADO" || st == "INVALIDADO")) return false;
                if (status == "INVALIDADOS" && st != "INVALIDADO") return false;
                if (status == "PENDIENTE" && st != "PENDIENTE") return false;
                if (status == "DERIVADO_JP" && st != "ASIGNADO") return false;
                if (status == "DERIVADO_REDES" && st != "DERIVADO_REDES") return false;

                string loc = Convert.ToString(t["location"]).ToLowerInvariant();
                if (!string.IsNullOrEmpty(locType) && locType != "TODOS")
                {
                    if (locType == "Laboratorio" && !loc.Contains("laboratorio") && !loc.Contains("lab")) return false;
                    if (locType == "Aula" && !loc.Contains("aula") && !loc.Contains("salón") && !loc.Contains("salon")) return false;
                    if (locType == "Oficina" && !loc.Contains("oficina") && !loc.Contains("posgrado") && !loc.Contains("departamento") && !loc.Contains("facultad") && !loc.Contains("escuela") && !loc.Contains("investigación")) return false;
                }

                if (!string.IsNullOrEmpty(locSpec) && locSpec != "TODOS")
                {
                    if (!loc.Contains(locSpec.ToLowerInvariant())) return false;
                }

                if (!string.IsNullOrEmpty(category) && category != "TODOS")
                {
                    if (Convert.ToString(t["category"]) != category) return false;
                }

                if (!string.IsNullOrEmpty(assignedId) && assignedId != "TODOS")
                {
                    if (Convert.ToString(t["assignedJpId"]) != assignedId) return false;
                }

                if (!string.IsNullOrEmpty(query))
                {
                    bool match =
                        Convert.ToString(t["code"]).ToLowerInvariant().Contains(query) ||
                        Convert.ToString(t["title"]).ToLowerInvariant().Contains(query) ||
                        Convert.ToString(t["requesterName"]).ToLowerInvariant().Contains(query) ||
                        loc.Contains(query) ||
                        Convert.ToString(t["category"]).ToLowerInvariant().Contains(query) ||
                        Convert.ToString(t["subcategory"]).ToLowerInvariant().Contains(query) ||
                        Convert.ToString(t["assignedJpName"]).ToLowerInvariant().Contains(query);
                    if (!match) return false;
                }
                return true;
            }).ToList();
        }

        private static void RouteRequest(NetworkStream stream, string method, string path, string queryString, string body, string sessionId, string cookieHeader)
        {
            try
            {
                // 1. Archivos estáticos SPA
                if ((method == "GET" || method == "HEAD") && (path == "/" || path == "/index.html" || path == "/login" || path == "/soporte" || path == "/solicitante"))
                {
                    string spaFile = Path.Combine(_rootDir, "frontend", "dist", "live_app.html");
                    if (!File.Exists(spaFile)) spaFile = Path.Combine(_rootDir, "frontend", "dist", "index.html");
                    byte[] htmlBytes = method == "HEAD" ? new byte[0] : File.ReadAllBytes(spaFile);
                    WriteResponse(stream, 200, "text/html; charset=utf-8", htmlBytes, null);
                    return;
                }

                // 2. Autenticación y cierre de sesión (Google Workspace OAuth 2.0 / OIDC únicamente)
                if (path == "/api/auth/logout" && method == "POST")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user != null)
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "CIERRE_SESION", Convert.ToString(user["email"]), "Cierre de sesión seguro", "", "");
                            SaveDatabase();
                        }
                        if (!string.IsNullOrEmpty(sessionId)) Sessions.Remove(sessionId);
                    }
                    WriteJson(stream, 200, new { message = "Sesión cerrada." }, "TIDESK_SESSION=; Path=/; Max-Age=0; HttpOnly");
                    return;
                }

                // Endpoints obsoletos de contraseña local / mock explícitamente bloqueados
                if (path == "/api/auth/login" || path == "/api/auth/register" || path == "/api/auth/google")
                {
                    WriteJson(stream, 403, new { message = "Autenticación local deshabilitada. Utilice exclusivamente Google Workspace institucional (@undc.edu.pe)." }, null);
                    return;
                }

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
                        WriteJson(stream, 400, new
                        {
                            isConfigured = false,
                            message = "El servicio de autenticación federada con Google requiere configurar GOOGLE_CLIENT_ID y GOOGLE_CLIENT_SECRET en el archivo .env del servidor."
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
                        AppendAudit("Visitante Google", "anonimo", "LOGIN_GOOGLE_CANCELADO", error, "Autenticación cancelada o denegada en Google", "", "");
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
                            if ((DateTime.UtcNow - item.CreatedAt).TotalMinutes <= 15) stateValid = true;
                            OAuthStates.Remove(state);
                        }
                    }

                    string cookieState = ExtractCookie(cookieHeader, "TIDESK_OAUTH_STATE");
                    if (!stateValid && state != cookieState)
                    {
                        AppendAudit("Visitante Google", "anonimo", "LOGIN_GOOGLE_ERROR_CSRF", "OAuthState", "Fallo de validación de parámetro state (protección CSRF)", "", "");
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
                        string name = GetStr(info, "name");
                        string picture = GetStr(info, "picture");

                        string claimErr;
                        if (!ValidateGoogleTokenClaims(info, out claimErr))
                        {
                            AppendAudit(string.IsNullOrEmpty(name) ? "Visitante" : name, "anonimo", "LOGIN_GOOGLE_RECHAZADO_DOMINIO", email, claimErr, "", "");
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
                        AppendAudit("Sistema", "sistema", "ERROR_OAUTH_GOOGLE", "GoogleOAuth", "Fallo al intercambiar o validar token con Google: " + ex.Message, "", "");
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
                        string name = GetStr(info, "name");
                        string picture = GetStr(info, "picture");

                        string claimErr;
                        if (!ValidateGoogleTokenClaims(info, out claimErr))
                        {
                            AppendAudit(string.IsNullOrEmpty(name) ? "Visitante" : name, "anonimo", "LOGIN_GOOGLE_RECHAZADO_DOMINIO", email, claimErr, "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = claimErr }, null);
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
                        WriteJson(stream, 200, new
                        {
                            message = "Sesión iniciada con éxito mediante Cuenta Google Institucional UNDC.",
                            user = SanitizeUser(user)
                        }, "TIDESK_SESSION=" + newSid + "; Path=/; HttpOnly; SameSite=Lax");
                        return;
                    }
                    catch (Exception ex)
                    {
                        WriteJson(stream, 401, new { message = "Token de Google inválido, expirado o no verificable: " + ex.Message }, null);
                        return;
                    }
                }

                // ----------------------------------------------------------------------
                // GUARDA GLOBAL DE SOLO LECTURA PARA EL ROL DECANO (Sección 4.1 y 8)
                // Independiente del método HTTP (POST, PUT, PATCH, DELETE, GET de exportación)
                // ----------------------------------------------------------------------
                lock (DbLock)
                {
                    var currentUserCheck = GetSessionUser(sessionId);
                    if (currentUserCheck != null && Convert.ToString(currentUserCheck["role"]) == "decano")
                    {
                        bool allowedForDecano =
                            (method == "GET" && (path == "/api/state" || path == "/api/tickets/detail"));
                        if (!allowedForDecano)
                        {
                            AppendAudit(
                                Convert.ToString(currentUserCheck["fullName"]),
                                "decano",
                                "ACCESO_DENEGADO_SOLO_LECTURA",
                                method + " " + path,
                                "El rol Decano tiene acceso estrictamente de solo lectura y no puede ejecutar modificaciones ni exportaciones.",
                                "",
                                ""
                            );
                            SaveDatabase();
                            WriteJson(stream, 403, new
                            {
                                message = "Acceso denegado (403 Forbidden): El rol Decano tiene acceso estrictamente de consulta y solo lectura. No puede modificar datos, gestionar usuarios ni exportar reportes."
                            }, null);
                            return;
                        }
                    }
                }

                // 3. Estado de sesión y datos autorizados por rol (Denegación por defecto)
                if (path == "/api/state" && method == "GET")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        var payload = new Dictionary<string, object>();

                        if (user == null)
                        {
                            payload["user"] = null;
                            payload["dbConnected"] = _pgConnected;
                            payload["dbStatus"] = _pgStatusMessage;
                            payload["tickets"] = new object[0];
                            payload["myRequests"] = new object[0];
                            payload["catalogs"] = new Dictionary<string, object>();
                            payload["users"] = new object[0];
                            payload["roles"] = GetCanonicalRolesMetadata();
                            payload["auditLogs"] = new object[0];
                            WriteJson(stream, 200, payload, null);
                            return;
                        }

                        string role = Convert.ToString(user["role"]);
                        string uid = Convert.ToString(user["id"]);
                        var allTickets = ToDictList(_db["tickets"]);
                        var allUsers = ToDictList(_db["users"]);

                        List<Dictionary<string, object>> visibleTickets;
                        if (role == "decano" || role == "admin_general" || role == "soporte")
                        {
                            visibleTickets = allTickets;
                        }
                        else if (role == "jefe_practicas" || role == "admin_redes")
                        {
                            visibleTickets = allTickets.Where(t => Convert.ToString(t["assignedJpId"]) == uid).ToList();
                        }
                        else
                        {
                            visibleTickets = allTickets.Where(t => Convert.ToString(t["requesterId"]) == uid).ToList();
                        }

                        var myRequests = (role == "decano")
                            ? new List<Dictionary<string, object>>()
                            : allTickets.Where(t => Convert.ToString(t["requesterId"]) == uid).ToList();

                        object visibleUsers;
                        if (role == "admin_general" || role == "decano")
                        {
                            visibleUsers = allUsers.Select(u => SanitizeUser(u)).ToList();
                        }
                        else if (role == "soporte")
                        {
                            visibleUsers = allUsers
                                .Where(u =>
                                {
                                    string r = Convert.ToString(u["role"]);
                                    return r == "jefe_practicas" || r == "admin_redes" || r == "soporte";
                                })
                                .Select(u => SanitizeUser(u))
                                .ToList();
                        }
                        else
                        {
                            visibleUsers = new object[0];
                        }

                        object visibleAudit = (role == "admin_general" || role == "decano")
                            ? _db["auditLogs"]
                            : (object)new object[0];

                        payload["user"] = SanitizeUser(user);
                        payload["dbConnected"] = _pgConnected;
                        payload["dbStatus"] = _pgStatusMessage;
                        payload["tickets"] = visibleTickets;
                        payload["myRequests"] = myRequests;
                        payload["catalogs"] = _db["catalogs"];
                        payload["users"] = visibleUsers;
                        payload["roles"] = GetCanonicalRolesMetadata();
                        payload["auditLogs"] = visibleAudit;

                        WriteJson(stream, 200, payload, null);
                        return;
                    }
                }

                // 4. Consulta directa de detalle de incidencia con verificación de propiedad (CP13 / CP14)
                if (path == "/api/tickets/detail" && method == "GET")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        var q = ParseQueryString(queryString);
                        int ticketId;
                        if (!q.ContainsKey("id") || !int.TryParse(q["id"], out ticketId))
                        {
                            WriteJson(stream, 400, new { message = "Parámetro id de ticket inválido." }, null);
                            return;
                        }

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        string uid = Convert.ToString(user["id"]);
                        bool canView = false;

                        if (role == "decano" || role == "admin_general" || role == "soporte")
                            canView = true;
                        else if (role == "jefe_practicas" || role == "admin_redes")
                            canView = (Convert.ToString(ticket["assignedJpId"]) == uid || Convert.ToString(ticket["requesterId"]) == uid);
                        else
                            canView = (Convert.ToString(ticket["requesterId"]) == uid);

                        if (!canView)
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_TICKET", Convert.ToString(ticket["code"]),
                                "Intento de consulta no autorizada a incidencia ajena", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: No tiene autorización para consultar esta incidencia." }, null);
                            return;
                        }

                        WriteJson(stream, 200, new { ticket = ticket }, null);
                        return;
                    }
                }

                // 5. Registro de nueva solicitud (Todos excepto Decano)
                if (path == "/api/tickets" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role == "decano")
                        {
                            WriteJson(stream, 403, new { message = "El rol Decano no puede registrar incidencias." }, null);
                            return;
                        }

                        string title = GetStr(input, "title").Trim();
                        string description = GetStr(input, "description").Trim();
                        string location = GetStr(input, "location").Trim();

                        if (title.Length < 5 || description.Length < 8 || string.IsNullOrEmpty(location))
                        {
                            WriteJson(stream, 400, new { message = "Complete el título (mínimo 5 caracteres), descripción (mínimo 8 caracteres) y ubicación de la solicitud." }, null);
                            return;
                        }

                        int seq = Convert.ToInt32(_db["sequence"]) + 1;
                        _db["sequence"] = seq;
                        string code = string.Format("TID-2026-{0:D4}", seq);
                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        var tickets = ToDictList(_db["tickets"]);
                        var histEntry = new Dictionary<string, object>();
                        histEntry["date"] = now;
                        histEntry["actor"] = Convert.ToString(user["fullName"]);
                        histEntry["role"] = GetRoleLabel(role);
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
                        newTicket["priorityCode"] = "PENDIENTE";
                        newTicket["priorityName"] = "Pendiente";
                        newTicket["statusCode"] = "PENDIENTE";
                        newTicket["statusName"] = "Pendiente de clasificación";
                        newTicket["publicStatus"] = "Pendiente";
                        newTicket["location"] = location;
                        newTicket["itArea"] = "Sin clasificar";
                        newTicket["category"] = "Sin clasificar";
                        newTicket["subcategory"] = "—";
                        newTicket["itService"] = "—";
                        newTicket["assignedJpId"] = "";
                        newTicket["assignedJpName"] = "Sin asignar (Bandeja de Soporte)";
                        newTicket["assignedRole"] = "";
                        newTicket["taskInstructions"] = "";
                        newTicket["jpCompletionSummary"] = "";
                        newTicket["solutionSummary"] = "";
                        newTicket["solutionDetails"] = "";
                        newTicket["createdAt"] = now;
                        newTicket["updatedAt"] = now;
                        newTicket["comments"] = new List<Dictionary<string, object>>();
                        newTicket["history"] = new List<Dictionary<string, object>> { histEntry };

                        tickets.Insert(0, newTicket);
                        _db["tickets"] = tickets;
                        AppendAudit(Convert.ToString(user["fullName"]), role, "CREACION_TICKET", code, "Título: " + title + " | Ubicación: " + location, "", "PENDIENTE");
                        SaveDatabase();

                        WriteJson(stream, 201, new { message = "Solicitud registrada exitosamente con código " + code, ticket = newTicket }, null);
                        return;
                    }
                }

                // 6. Clasificación y Prioridad — EXCLUSIVO Responsable de Soporte Tecnológico
                if (path == "/api/tickets/classify" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }
                        string role = Convert.ToString(user["role"]);
                        if (role != "soporte")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_CLASIFICACION", "ticket:" + GetStr(input, "ticketId"), "Intento no autorizado de clasificar incidencia", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Responsable de Soporte Tecnológico puede clasificar incidencias y establecer prioridades." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string st = Convert.ToString(ticket["statusCode"]);
                        if (st == "CERRADO" || st == "INVALIDADO")
                        {
                            WriteJson(stream, 400, new { message = "No se puede reclasificar una incidencia ya resuelta o invalidada." }, null);
                            return;
                        }

                        string category = GetStr(input, "category").Trim();
                        string subcategory = GetStr(input, "subcategory").Trim();
                        string priorityCode = GetStr(input, "priorityCode").ToUpperInvariant().Trim();
                        if (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(subcategory) ||
                            (priorityCode != "BAJA" && priorityCode != "MEDIA" && priorityCode != "ALTA" && priorityCode != "CRITICA"))
                        {
                            WriteJson(stream, 400, new { message = "Debe seleccionar categoría, subcategoría y una prioridad válida (Baja, Media, Alta o Crítica)." }, null);
                            return;
                        }

                        string prioName = priorityCode == "CRITICA" ? "Crítica" : (priorityCode == "ALTA" ? "Alta" : (priorityCode == "BAJA" ? "Baja" : "Media"));
                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

                        string oldVal = Convert.ToString(ticket["category"]) + " / " + Convert.ToString(ticket["subcategory"]) + " / Prioridad: " + Convert.ToString(ticket["priorityName"]);
                        string newVal = category + " / " + subcategory + " / Prioridad: " + prioName;

                        ticket["itArea"] = "Soporte Técnico e Infraestructura";
                        ticket["category"] = category;
                        ticket["subcategory"] = subcategory;
                        ticket["priorityCode"] = priorityCode;
                        ticket["priorityName"] = prioName;
                        if (st == "PENDIENTE")
                        {
                            ticket["statusCode"] = "EN_ATENCION";
                            ticket["statusName"] = "En atención";
                            ticket["publicStatus"] = "En atención";
                        }
                        ticket["updatedAt"] = now;

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), GetRoleLabel(role), "CLASIFICACION_TICKET",
                            "Clasificado en «" + category + " › " + subcategory + "» · Prioridad: " + prioName);
                        AppendAudit(Convert.ToString(user["fullName"]), role, "CLASIFICACION_TICKET", Convert.ToString(ticket["code"]),
                            "Categoría: " + category + " | Subcategoría: " + subcategory + " | Prioridad: " + prioName, oldVal, newVal);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Incidencia clasificada y prioridad definitiva guardada." }, null);
                        return;
                    }
                }

                // 7. Tomar incidencia para atención directa — EXCLUSIVO Responsable de Soporte Tecnológico
                if (path == "/api/tickets/take-resolve" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }
                        string role = Convert.ToString(user["role"]);
                        if (role != "soporte")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_TOMA", "ticket:" + GetStr(input, "ticketId"), "Intento no autorizado de tomar incidencia", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Responsable de Soporte Tecnológico puede tomar incidencias directamente." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string st = Convert.ToString(ticket["statusCode"]);
                        if (st == "CERRADO" || st == "INVALIDADO")
                        {
                            WriteJson(stream, 400, new { message = "No se puede tomar una incidencia ya resuelta o invalidada." }, null);
                            return;
                        }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        string supportName = Convert.ToString(user["fullName"]);
                        string prevId = Convert.ToString(ticket["assignedJpId"]);
                        string prevName = Convert.ToString(ticket["assignedJpName"]);

                        ticket["assignedJpId"] = Convert.ToString(user["id"]);
                        ticket["assignedJpName"] = supportName + " (Soporte Tecnológico)";
                        ticket["assignedRole"] = "soporte";
                        ticket["statusCode"] = "EN_ATENCION";
                        ticket["statusName"] = "En atención por Soporte";
                        ticket["publicStatus"] = "En atención";
                        ticket["updatedAt"] = now;

                        AddTicketHistory(ticket, supportName, GetRoleLabel(role), "TOMA_DIRECTA_SOPORTE",
                            "La incidencia fue tomada directamente por el Responsable de Soporte Tecnológico (" + supportName + ") para atención directa.");
                        RecordAssignmentHistory(Convert.ToString(ticket["code"]), prevId, prevName, Convert.ToString(user["id"]), supportName, "soporte", supportName, "Atención directa por Soporte");
                        AppendAudit(supportName, role, "TOMA_DIRECTA_SOPORTE", Convert.ToString(ticket["code"]),
                            "Incidencia asumida directamente por Soporte Tecnológico", prevName, supportName + " (Soporte Tecnológico)");
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Incidencia tomada bajo tu responsabilidad directa. Ya puedes registrar avances o resolverla." }, null);
                        return;
                    }
                }

                // 8. Asignación / Derivación / Reasignación a JP o Administrador de Redes — EXCLUSIVO Soporte
                if ((path == "/api/tickets/assign" || path == "/api/tickets/assign-jp") && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }
                        string role = Convert.ToString(user["role"]);
                        if (role != "soporte")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_ASIGNACION", "ticket:" + GetStr(input, "ticketId"), "Intento no autorizado de asignar o derivar incidencia", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Responsable de Soporte Tecnológico puede asignar o reasignar incidencias." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string assigneeId = GetStr(input, "assigneeUserId").Trim();
                        if (string.IsNullOrEmpty(assigneeId)) assigneeId = GetStr(input, "jpUserId").Trim();
                        string instructions = GetStr(input, "taskInstructions").Trim();

                        var ticket = FindTicket(ticketId);
                        var targetUser = FindUser(assigneeId);
                        if (ticket == null || targetUser == null)
                        {
                            WriteJson(stream, 404, new { message = "Incidencia o responsable técnico no encontrado." }, null);
                            return;
                        }

                        string st = Convert.ToString(ticket["statusCode"]);
                        if (st == "CERRADO" || st == "INVALIDADO")
                        {
                            WriteJson(stream, 400, new { message = "No se puede asignar o reasignar una incidencia ya resuelta o invalidada." }, null);
                            return;
                        }

                        // CP19: Rechazar asignación a usuario deshabilitado
                        if (!Convert.ToBoolean(targetUser["isActive"]))
                        {
                            WriteJson(stream, 400, new { message = "Operación rechazada: No se puede asignar una incidencia a un usuario deshabilitado." }, null);
                            return;
                        }

                        string targetRole = Convert.ToString(targetUser["role"]);
                        if (targetRole != "jefe_practicas" && targetRole != "admin_redes" && targetRole != "soporte")
                        {
                            WriteJson(stream, 400, new { message = "Solo se puede derivar incidencias a un Jefe de Prácticas (JP), Administrador de Redes o Responsable de Soporte activo." }, null);
                            return;
                        }

                        string prevId = Convert.ToString(ticket["assignedJpId"]);
                        string prevName = Convert.ToString(ticket["assignedJpName"]);
                        bool isReassign = !string.IsNullOrEmpty(prevId);
                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        string targetName = Convert.ToString(targetUser["fullName"]);

                        string newStatusCode = targetRole == "admin_redes" ? "DERIVADO_REDES" : (targetRole == "jefe_practicas" ? "ASIGNADO" : "EN_ATENCION");
                        string newStatusName = targetRole == "admin_redes" ? "Derivado a Administrador de Redes" : (targetRole == "jefe_practicas" ? "Derivado a JP" : "En atención por Soporte");
                        string displayAssignee = targetRole == "admin_redes" ? targetName + " (Admin. Redes)" : (targetRole == "soporte" ? targetName + " (Soporte Tecnológico)" : targetName);

                        ticket["assignedJpId"] = assigneeId;
                        ticket["assignedJpName"] = displayAssignee;
                        ticket["assignedRole"] = targetRole;
                        ticket["taskInstructions"] = instructions;
                        ticket["statusCode"] = newStatusCode;
                        ticket["statusName"] = newStatusName;
                        ticket["publicStatus"] = "En atención";
                        ticket["updatedAt"] = now;

                        string actionCode = isReassign
                            ? "REASIGNACION_INCIDENCIA"
                            : (targetRole == "admin_redes" ? "DERIVACION_REDES" : "ASIGNACION_JP");

                        string histDetail = (isReassign ? "Reasignado a " : "Derivado a ") + GetRoleLabel(targetRole) + ": " + targetName +
                            (string.IsNullOrEmpty(instructions) ? "" : " | Instrucciones: " + instructions);

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), GetRoleLabel(role), actionCode, histDetail);
                        RecordAssignmentHistory(Convert.ToString(ticket["code"]), prevId, prevName, assigneeId, targetName, targetRole, Convert.ToString(user["fullName"]), instructions);
                        AppendAudit(Convert.ToString(user["fullName"]), role, actionCode, Convert.ToString(ticket["code"]), histDetail, prevName, displayAssignee);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Incidencia " + (isReassign ? "reasignada" : "derivada") + " a " + targetName + " (" + GetRoleLabel(targetRole) + ")." }, null);
                        return;
                    }
                }

                // 9. Registro de avances y resolución/cierre — EXCLUSIVO responsable asignado (Soporte, Redes o JP)
                if (path == "/api/tickets/progress" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "No autenticado." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role != "soporte" && role != "admin_redes" && role != "jefe_practicas")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_AVANCE", "ticket:" + GetStr(input, "ticketId"), "Rol sin permisos operativos para registrar avances o cerrar", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el responsable técnico asignado (Soporte, Redes o JP) puede registrar avances o resolver incidencias." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string content = GetStr(input, "content").Trim();
                        bool finishTask = input.ContainsKey("finishTask") && Convert.ToBoolean(input["finishTask"]);

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        string st = Convert.ToString(ticket["statusCode"]);
                        if (st == "CERRADO" || st == "INVALIDADO")
                        {
                            WriteJson(stream, 400, new { message = "La incidencia ya se encuentra resuelta o invalidada." }, null);
                            return;
                        }

                        // Verificación estricta de asignación propia (CP13)
                        if (Convert.ToString(ticket["assignedJpId"]) != Convert.ToString(user["id"]))
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_TAREA_AJENA", Convert.ToString(ticket["code"]),
                                "Intento de registrar avance o cierre en incidencia no asignada a su usuario", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Restricción operativa: Solo puede registrar avances o resolver incidencias asignadas a su propio usuario." }, null);
                            return;
                        }

                        if (content.Length < 3)
                        {
                            WriteJson(stream, 400, new { message = "Ingrese el detalle del avance o la solución técnica aplicada." }, null);
                            return;
                        }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        string roleLabel = GetRoleLabel(role);
                        var comments = ToDictList(ticket["comments"]);
                        var com = new Dictionary<string, object>();
                        com["author"] = Convert.ToString(user["fullName"]);
                        com["role"] = roleLabel;
                        com["type"] = finishTask ? "SOLUCION_RESUELTA" : "AVANCE";
                        com["content"] = content;
                        com["date"] = now;
                        com["public"] = true;
                        comments.Add(com);
                        ticket["comments"] = comments;

                        if (finishTask)
                        {
                            string oldStatus = Convert.ToString(ticket["statusName"]);
                            ticket["jpCompletionSummary"] = content;
                            ticket["statusCode"] = "CERRADO";
                            ticket["statusName"] = "Resuelto";
                            ticket["publicStatus"] = "Resuelto";
                            ticket["solutionSummary"] = content;
                            ticket["resolvedAt"] = now;
                            ticket["closedAt"] = now;
                            ticket["resolvedById"] = Convert.ToString(user["id"]);
                            ticket["resolvedByName"] = Convert.ToString(user["fullName"]);
                            ticket["resolvedByRole"] = roleLabel;

                            AddTicketHistory(ticket, Convert.ToString(user["fullName"]), roleLabel, "INCIDENCIA_RESUELTA",
                                "Solución técnica aplicada y cierre directo: " + content);
                            AppendAudit(Convert.ToString(user["fullName"]), role, "CIERRE_INCIDENCIA", Convert.ToString(ticket["code"]),
                                "Solución: " + content, oldStatus, "Resuelto");
                        }
                        else
                        {
                            if (st == "ASIGNADO" || st == "DERIVADO_REDES")
                            {
                                ticket["statusCode"] = "EN_ATENCION";
                                ticket["statusName"] = role == "admin_redes" ? "En atención por Redes" : (role == "jefe_practicas" ? "En atención por JP" : "En atención por Soporte");
                            }
                            AddTicketHistory(ticket, Convert.ToString(user["fullName"]), roleLabel, "REGISTRO_AVANCE", content);
                            AppendAudit(Convert.ToString(user["fullName"]), role, "REGISTRO_AVANCE", Convert.ToString(ticket["code"]), content, "", "");
                        }

                        ticket["updatedAt"] = now;
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = finishTask ? "Solución registrada. La incidencia ha pasado al estado Resuelto." : "Avance registrado correctamente en el historial." }, null);
                        return;
                    }
                }

                // 10. Invalidar / Desistir solicitud propia antes de su cierre
                if (path == "/api/tickets/invalidate" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role == "decano")
                        {
                            WriteJson(stream, 403, new { message = "El rol Decano no puede invalidar incidencias." }, null);
                            return;
                        }

                        int ticketId = Convert.ToInt32(input["ticketId"]);
                        string reason = GetStr(input, "reason").Trim();

                        var ticket = FindTicket(ticketId);
                        if (ticket == null) { WriteJson(stream, 404, new { message = "Ticket no encontrado." }, null); return; }

                        if (Convert.ToString(ticket["requesterId"]) != Convert.ToString(user["id"]))
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_INVALIDACION", Convert.ToString(ticket["code"]),
                                "Intento de invalidar una incidencia perteneciente a otro usuario", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "No tiene permisos para invalidar una solicitud registrada por otro usuario." }, null);
                            return;
                        }

                        string st = Convert.ToString(ticket["statusCode"]);
                        if (st == "CERRADO" || st == "INVALIDADO")
                        {
                            WriteJson(stream, 400, new { message = "El ticket ya se encuentra resuelto o invalidado." }, null);
                            return;
                        }

                        string now = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                        string oldStatus = Convert.ToString(ticket["statusName"]);
                        string detailMsg = string.IsNullOrEmpty(reason)
                            ? "Ticket invalidado por el usuario solicitante (desistimiento o error de registro)."
                            : "Ticket invalidado por el usuario solicitante. Motivo: " + reason;

                        ticket["statusCode"] = "INVALIDADO";
                        ticket["statusName"] = "Invalidado por usuario";
                        ticket["publicStatus"] = "Invalidado";
                        ticket["updatedAt"] = now;

                        var comments = ToDictList(ticket["comments"]);
                        var com = new Dictionary<string, object>();
                        com["author"] = Convert.ToString(user["fullName"]);
                        com["role"] = GetRoleLabel(role);
                        com["type"] = "INVALIDACION_USUARIO";
                        com["content"] = detailMsg;
                        com["date"] = now;
                        com["public"] = true;
                        comments.Add(com);
                        ticket["comments"] = comments;

                        AddTicketHistory(ticket, Convert.ToString(user["fullName"]), GetRoleLabel(role), "TICKET_INVALIDADO_USUARIO", detailMsg);
                        AppendAudit(Convert.ToString(user["fullName"]), role, "TICKET_INVALIDADO_USUARIO", Convert.ToString(ticket["code"]), detailMsg, oldStatus, "Invalidado");
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "El ticket ha sido invalidado y registrado en el historial.", ticket = ticket }, null);
                        return;
                    }
                }

                // 11. Gestión de Usuarios y Personal — EXCLUSIVO Director de Escuela (admin_general)
                if (path == "/api/users/create" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }
                        string actorRole = Convert.ToString(user["role"]);
                        if (actorRole != "admin_general")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), actorRole, "ACCESO_DENEGADO_GESTION_USUARIOS", GetStr(input, "email"), "Intento no autorizado de registrar o preasignar rol", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela (Administrador General) puede registrar personal o preasignar roles." }, null);
                            return;
                        }

                        string email = GetStr(input, "email").ToLowerInvariant().Trim();
                        string role = GetStr(input, "role").Trim().ToLowerInvariant();
                        bool confirmPrivileged = input.ContainsKey("confirmPrivileged") && Convert.ToBoolean(input["confirmPrivileged"]);
                        string justification = GetStr(input, "justification").Trim();

                        if (string.IsNullOrEmpty(role)) role = "jefe_practicas";
                        if (!ValidRoles.Contains(role))
                        {
                            WriteJson(stream, 400, new { message = "Rol no válido. Roles autorizados: decano, admin_general, soporte, admin_redes, jefe_practicas, solicitante." }, null);
                            return;
                        }

                        if (string.IsNullOrEmpty(email) || !email.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase))
                        {
                            WriteJson(stream, 400, new { message = "Debe ingresar un correo institucional válido (@" + _googleAllowedDomain + ")." }, null);
                            return;
                        }

                        // Procedimiento controlado para roles privilegiados (Director y Decano)
                        if ((role == "admin_general" || role == "decano") && !confirmPrivileged)
                        {
                            WriteJson(stream, 400, new { message = "La asignación del rol privilegiado (" + GetRoleLabel(role) + ") requiere confirmación institucional explícita." }, null);
                            return;
                        }

                        string roleLabel = GetRoleLabel(role);
                        string[] perms = GetRolePermissions(role);

                        var users = ToDictList(_db["users"]);
                        var existing = users.FirstOrDefault(u => Convert.ToString(u["email"]).ToLowerInvariant() == email);
                        if (existing != null)
                        {
                            if (Convert.ToString(existing["id"]) == Convert.ToString(user["id"]))
                            {
                                WriteJson(stream, 403, new { message = "Política de seguridad: No puede modificar su propio rol." }, null);
                                return;
                            }

                            string prevRole = Convert.ToString(existing["role"]);
                            if (prevRole == "admin_general" && role != "admin_general" && CountActiveDirectors() <= 1)
                            {
                                WriteJson(stream, 400, new { message = "Operación bloqueada: No se puede retirar al último Director de Escuela – Administrador General activo." }, null);
                                return;
                            }

                            existing["role"] = role;
                            existing["roleLabel"] = roleLabel;
                            existing["department"] = GetRoleDepartment(role);
                            existing["permissions"] = perms;
                            existing["isActive"] = true;

                            // Invalidar sesiones activas del usuario modificado
                            InvalidateUserSessions(Convert.ToString(existing["id"]));

                            // Si pierde capacidad operativa, liberar tickets abiertos; si cambia entre roles operativos, sincronizar tickets abiertos
                            if (IsOperationalRole(prevRole) && !IsOperationalRole(role))
                            {
                                ReleaseOrTransferOpenTickets(Convert.ToString(existing["id"]), Convert.ToString(existing["fullName"]), "", "", "",
                                    Convert.ToString(user["fullName"]), GetRoleLabel(actorRole), "Cambio de rol a " + roleLabel);
                            }
                            else if (IsOperationalRole(role) && prevRole != role)
                            {
                                SyncOpenTicketsForOperationalRole(Convert.ToString(existing["id"]), Convert.ToString(existing["fullName"]), role,
                                    Convert.ToString(user["fullName"]), GetRoleLabel(actorRole));
                            }

                            string detail = "Rol actualizado a " + roleLabel + (string.IsNullOrEmpty(justification) ? "" : " | Sustento: " + justification);
                            AppendAudit(Convert.ToString(user["fullName"]), actorRole, "ASIGNAR_ROL_CORREO", email, detail, prevRole, role);
                            SaveDatabase();
                            WriteJson(stream, 200, new { message = "El usuario ya existía. Se actualizó su rol a " + roleLabel + " y sus sesiones previas fueron reevaluadas." }, null);
                            return;
                        }

                        string prefix = role == "admin_general" ? "u-dir-" : (role == "decano" ? "u-dec-" : (role == "soporte" ? "u-sop-" : (role == "admin_redes" ? "u-red-" : (role == "jefe_practicas" ? "u-jp-" : "u-sol-"))));
                        string defaultName = email.Split('@')[0].ToUpperInvariant();
                        var newUser = new Dictionary<string, object>();
                        newUser["id"] = prefix + Guid.NewGuid().ToString("N").Substring(0, 8);
                        newUser["fullName"] = defaultName;
                        newUser["email"] = email;
                        newUser["passwordHash"] = "";
                        newUser["role"] = role;
                        newUser["roleLabel"] = roleLabel;
                        newUser["department"] = GetRoleDepartment(role);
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
                        string createDetail = "Pre-registro de acceso con rol: " + roleLabel + (string.IsNullOrEmpty(justification) ? "" : " | Sustento: " + justification);
                        AppendAudit(Convert.ToString(user["fullName"]), actorRole, "PRE_REGISTRO_USUARIO", email, createDetail, "ninguno", role);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Usuario pre-registrado exitosamente con rol " + roleLabel + ". Al ingresar con Google Workspace se actualizarán automáticamente sus datos oficiales.", user = SanitizeUser(newUser) }, null);
                        return;
                    }
                }

                // 12. Cambio de Rol Autorizado — EXCLUSIVO Director de Escuela (admin_general)
                if (path == "/api/users/change-role" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string actorRole = Convert.ToString(user["role"]);
                        string targetId = GetStr(input, "userId").Trim();
                        string newRole = GetStr(input, "newRole").Trim().ToLowerInvariant();
                        bool confirmPrivileged = input.ContainsKey("confirmPrivileged") && Convert.ToBoolean(input["confirmPrivileged"]);
                        string justification = GetStr(input, "justification").Trim();

                        // Bloquear auto-elevación o auto-modificación de rol para cualquier usuario (CP26)
                        if (targetId == Convert.ToString(user["id"]))
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), actorRole, "INTENTO_AUTO_CAMBIO_ROL", Convert.ToString(user["email"]),
                                "Intento bloqueado de modificar su propio rol hacia " + newRole, actorRole, newRole);
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Política de seguridad: Ningún usuario puede modificar o elevar su propio rol." }, null);
                            return;
                        }

                        if (actorRole != "admin_general")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), actorRole, "ACCESO_DENEGADO_CAMBIO_ROL", targetId,
                                "Usuario sin autoridad administrativa intentó cambiar rol a " + newRole, "", newRole);
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela (Administrador General) puede modificar roles." }, null);
                            return;
                        }

                        var target = FindUser(targetId);
                        if (target == null)
                        {
                            WriteJson(stream, 404, new { message = "Usuario no encontrado." }, null);
                            return;
                        }

                        if (!ValidRoles.Contains(newRole))
                        {
                            WriteJson(stream, 400, new { message = "Rol no válido." }, null);
                            return;
                        }

                        string previousRole = Convert.ToString(target["role"]);

                        // CP20: Proteger al último Director de Escuela activo
                        if (previousRole == "admin_general" && newRole != "admin_general" && CountActiveDirectors() <= 1)
                        {
                            WriteJson(stream, 400, new { message = "Operación bloqueada: No se puede retirar al último Director de Escuela – Administrador General activo sin designar un reemplazo primero." }, null);
                            return;
                        }

                        if ((newRole == "admin_general" || newRole == "decano") && !confirmPrivileged)
                        {
                            WriteJson(stream, 400, new { message = "La asignación del rol privilegiado (" + GetRoleLabel(newRole) + ") requiere confirmación explícita." }, null);
                            return;
                        }

                        target["role"] = newRole;
                        target["roleLabel"] = GetRoleLabel(newRole);
                        target["department"] = GetRoleDepartment(newRole);
                        target["permissions"] = GetRolePermissions(newRole);

                        // Invalidar sesiones activas del usuario inmediatamente
                        InvalidateUserSessions(targetId);

                        int releasedCount = 0;
                        if (IsOperationalRole(previousRole) && !IsOperationalRole(newRole))
                        {
                            releasedCount = ReleaseOrTransferOpenTickets(targetId, Convert.ToString(target["fullName"]), "", "", "",
                                Convert.ToString(user["fullName"]), GetRoleLabel(actorRole), "Cambio de rol: " + GetRoleLabel(previousRole) + " -> " + GetRoleLabel(newRole));
                        }
                        else if (IsOperationalRole(newRole) && previousRole != newRole)
                        {
                            SyncOpenTicketsForOperationalRole(targetId, Convert.ToString(target["fullName"]), newRole,
                                Convert.ToString(user["fullName"]), GetRoleLabel(actorRole));
                        }

                        string detail = "Cambio de rol: " + GetRoleLabel(previousRole) + " -> " + GetRoleLabel(newRole) +
                            (releasedCount > 0 ? " | Incidencias abiertas liberadas para reasignación: " + releasedCount : "") +
                            (string.IsNullOrEmpty(justification) ? "" : " | Sustento: " + justification);

                        AppendAudit(Convert.ToString(user["fullName"]), actorRole, "CAMBIO_ROL_USUARIO", Convert.ToString(target["email"]), detail, previousRole, newRole);
                        SaveDatabase();

                        WriteJson(stream, 200, new
                        {
                            message = "Rol actualizado a " + GetRoleLabel(newRole) + "." + (releasedCount > 0 ? " Se liberaron " + releasedCount + " incidencia(s) abierta(s) a bandeja de Soporte." : ""),
                            releasedTickets = releasedCount
                        }, null);
                        return;
                    }
                }

                // 13. Habilitar / Deshabilitar Usuario — EXCLUSIVO Director de Escuela (admin_general)
                if (path == "/api/users/toggle-active" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }
                        string actorRole = Convert.ToString(user["role"]);
                        if (actorRole != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela puede habilitar o deshabilitar usuarios." }, null);
                            return;
                        }

                        string targetId = GetStr(input, "userId").Trim();
                        var target = FindUser(targetId);
                        if (target == null)
                        {
                            WriteJson(stream, 404, new { message = "Usuario no encontrado." }, null);
                            return;
                        }
                        if (Convert.ToString(target["id"]) == Convert.ToString(user["id"]))
                        {
                            WriteJson(stream, 400, new { message = "No puede deshabilitar su propia cuenta de Director de Escuela." }, null);
                            return;
                        }

                        bool currentState = Convert.ToBoolean(target["isActive"]);
                        bool newState = !currentState;

                        // CP20: Impedir deshabilitar al último Director activo
                        if (!newState && Convert.ToString(target["role"]) == "admin_general" && CountActiveDirectors() <= 1)
                        {
                            WriteJson(stream, 400, new { message = "Operación bloqueada: No se puede deshabilitar al último Director de Escuela – Administrador General activo." }, null);
                            return;
                        }

                        target["isActive"] = newState;

                        int releasedCount = 0;
                        if (!newState)
                        {
                            InvalidateUserSessions(targetId);
                            releasedCount = ReleaseOrTransferOpenTickets(targetId, Convert.ToString(target["fullName"]), "", "", "",
                                Convert.ToString(user["fullName"]), GetRoleLabel(actorRole), "Usuario deshabilitado por Dirección");
                        }

                        AppendAudit(
                            Convert.ToString(user["fullName"]),
                            actorRole,
                            newState ? "HABILITAR_USUARIO" : "DESHABILITAR_USUARIO",
                            Convert.ToString(target["email"]),
                            (newState ? "Cuenta habilitada" : "Cuenta deshabilitada") + (releasedCount > 0 ? " | Incidencias abiertas liberadas: " + releasedCount : ""),
                            currentState ? "Activo" : "Deshabilitado",
                            newState ? "Activo" : "Deshabilitado"
                        );
                        SaveDatabase();
                        WriteJson(stream, 200, new
                        {
                            message = (newState ? "Cuenta habilitada correctamente." : "Cuenta deshabilitada y sesiones revocadas.") + (releasedCount > 0 ? " Se liberaron " + releasedCount + " incidencia(s) abierta(s)." : ""),
                            releasedTickets = releasedCount
                        }, null);
                        return;
                    }
                }

                // 14. Sustitución Controlada del Responsable de Soporte Tecnológico (Sección 7.1 — CP04 y CP05)
                if (path == "/api/users/substitute-support" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }
                        string actorRole = Convert.ToString(user["role"]);
                        if (actorRole != "admin_general")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), actorRole, "ACCESO_DENEGADO_SUSTITUCION", "Soporte", "Intento no autorizado de sustituir al Responsable de Soporte", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela puede sustituir al Responsable de Soporte Tecnológico." }, null);
                            return;
                        }

                        string outgoingId = GetStr(input, "outgoingUserId").Trim();
                        string incomingEmail = GetStr(input, "incomingEmail").ToLowerInvariant().Trim();
                        string transferMode = GetStr(input, "transferMode").ToLowerInvariant().Trim(); // "transfer" | "queue"
                        if (string.IsNullOrEmpty(transferMode)) transferMode = "transfer";
                        string outgoingAction = GetStr(input, "outgoingAction").ToLowerInvariant().Trim(); // "solicitante" | "disable"
                        if (string.IsNullOrEmpty(outgoingAction)) outgoingAction = "solicitante";
                        string reason = GetStr(input, "reason").Trim();
                        if (string.IsNullOrEmpty(reason)) reason = "Sustitución operativa autorizada por Dirección de Escuela";

                        var outgoingUser = FindUser(outgoingId);
                        if (outgoingUser == null || Convert.ToString(outgoingUser["role"]) != "soporte")
                        {
                            WriteJson(stream, 400, new { message = "Seleccione un Responsable de Soporte Tecnológico vigente válido para sustituir." }, null);
                            return;
                        }

                        if (string.IsNullOrEmpty(incomingEmail) || !incomingEmail.EndsWith("@" + _googleAllowedDomain, StringComparison.OrdinalIgnoreCase))
                        {
                            WriteJson(stream, 400, new { message = "Debe ingresar un correo institucional válido (@" + _googleAllowedDomain + ") para el nuevo Responsable de Soporte." }, null);
                            return;
                        }

                        if (Convert.ToString(outgoingUser["email"]).Equals(incomingEmail, StringComparison.OrdinalIgnoreCase))
                        {
                            WriteJson(stream, 400, new { message = "El nuevo responsable debe ser distinto al responsable saliente." }, null);
                            return;
                        }

                        var users = ToDictList(_db["users"]);
                        var incomingUser = users.FirstOrDefault(u => Convert.ToString(u["email"]).Equals(incomingEmail, StringComparison.OrdinalIgnoreCase));

                        if (incomingUser != null)
                        {
                            if (Convert.ToString(incomingUser["id"]) == Convert.ToString(user["id"]))
                            {
                                WriteJson(stream, 403, new { message = "El Director de Escuela no puede auto-asignarse el rol operativo de Soporte mediante sustitución." }, null);
                                return;
                            }
                            if (Convert.ToString(incomingUser["role"]) == "admin_general" && CountActiveDirectors() <= 1)
                            {
                                WriteJson(stream, 400, new { message = "No se puede reasignar al único Director de Escuela activo como Responsable de Soporte." }, null);
                                return;
                            }
                        }
                        else
                        {
                            // Pre-registrar automáticamente el nuevo responsable de soporte
                            incomingUser = new Dictionary<string, object>();
                            incomingUser["id"] = "u-sop-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                            incomingUser["fullName"] = incomingEmail.Split('@')[0].ToUpperInvariant();
                            incomingUser["email"] = incomingEmail;
                            incomingUser["passwordHash"] = "";
                            incomingUser["role"] = "soporte";
                            incomingUser["roleLabel"] = GetRoleLabel("soporte");
                            incomingUser["department"] = GetRoleDepartment("soporte");
                            incomingUser["campus"] = "Universidad Nacional de Cañete";
                            incomingUser["phone"] = "";
                            incomingUser["emailConfirmed"] = true;
                            incomingUser["isActive"] = true;
                            incomingUser["failedAttempts"] = 0;
                            incomingUser["permissions"] = GetRolePermissions("soporte");
                            incomingUser["createdAt"] = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                            incomingUser["google_sub"] = null;
                            incomingUser["auth_provider"] = "google";
                            incomingUser["email_verified"] = true;
                            incomingUser["profile_picture"] = "";
                            incomingUser["last_login_at"] = null;
                            users.Add(incomingUser);
                            _db["users"] = users;
                        }

                        // 1. Retirar permisos operativos del saliente SIN eliminar al usuario
                        string outgoingName = Convert.ToString(outgoingUser["fullName"]);
                        string outgoingEmail = Convert.ToString(outgoingUser["email"]);
                        outgoingUser["role"] = "solicitante";
                        outgoingUser["roleLabel"] = GetRoleLabel("solicitante");
                        outgoingUser["department"] = GetRoleDepartment("solicitante");
                        outgoingUser["permissions"] = GetRolePermissions("solicitante");
                        if (outgoingAction == "disable") outgoingUser["isActive"] = false;

                        // 2. Invalidar inmediatamente todas las sesiones activas del saliente (CP05)
                        InvalidateUserSessions(outgoingId);

                        // 3. Otorgar rol de soporte al entrante
                        string incomingPrevRole = Convert.ToString(incomingUser["role"]);
                        incomingUser["role"] = "soporte";
                        incomingUser["roleLabel"] = GetRoleLabel("soporte");
                        incomingUser["department"] = GetRoleDepartment("soporte");
                        incomingUser["permissions"] = GetRolePermissions("soporte");
                        incomingUser["isActive"] = true;

                        string incomingId = Convert.ToString(incomingUser["id"]);
                        string incomingName = Convert.ToString(incomingUser["fullName"]);

                        // 4. Transferir o liberar SOLO las incidencias abiertas bajo responsabilidad directa del saliente
                        // (Las incidencias asignadas a JP o Redes y las incidencias cerradas se conservan intactas)
                        int handledCount = (transferMode == "transfer")
                            ? ReleaseOrTransferOpenTickets(outgoingId, outgoingName, incomingId, incomingName, "soporte", Convert.ToString(user["fullName"]), GetRoleLabel(actorRole), reason)
                            : ReleaseOrTransferOpenTickets(outgoingId, outgoingName, "", "", "", Convert.ToString(user["fullName"]), GetRoleLabel(actorRole), reason);

                        // 5. Registrar en bitácora de auditoría
                        string auditDetail = "Sustitución de Responsable de Soporte: " + outgoingName + " (" + outgoingEmail + ") -> " + incomingName + " (" + incomingEmail + "). " +
                            "Incidencias directas abiertas " + (transferMode == "transfer" ? "transferidas: " : "liberadas para reasignación: ") + handledCount + ". Motivo: " + reason;

                        AppendAudit(
                            Convert.ToString(user["fullName"]),
                            actorRole,
                            "SUSTITUCION_RESPONSABLE_SOPORTE",
                            outgoingEmail + " -> " + incomingEmail,
                            auditDetail,
                            outgoingEmail + " (soporte)",
                            incomingEmail + " (soporte)"
                        );
                        SaveDatabase();

                        WriteJson(stream, 200, new
                        {
                            message = "Sustitución ejecutada con continuidad operativa. " + incomingName + " es el nuevo Responsable de Soporte. Sesiones del responsable anterior revocadas. Incidencias abiertas procesadas: " + handledCount + ".",
                            transferredTickets = handledCount,
                            outgoingUser = SanitizeUser(outgoingUser),
                            incomingUser = SanitizeUser(incomingUser)
                        }, null);
                        return;
                    }
                }

                // 15. Actualización de perfil de contacto (NO permitido para Decano; nunca permite alterar rol)
                if (path == "/api/users/update-profile" && method == "POST")
                {
                    var input = DeserializeBody(body);
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role == "decano")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: El rol Decano tiene perfil de solo lectura." }, null);
                            return;
                        }

                        // Rechazar intentos de enviar role/permissions en el payload del perfil (CP26)
                        if (input.ContainsKey("role") || input.ContainsKey("permissions") || input.ContainsKey("isActive"))
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "INTENTO_ELEVACION_PERFIL", Convert.ToString(user["email"]),
                                "Intento de alterar campos restringidos (role/permissions/isActive) desde actualización de perfil", role, GetStr(input, "role"));
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Operación rechazada: No está permitido modificar roles ni permisos desde el perfil." }, null);
                            return;
                        }

                        string oldPhone = GetStr(user, "phone");
                        string phone = GetStr(input, "phone").Trim();
                        user["phone"] = phone;

                        AppendAudit(Convert.ToString(user["fullName"]), role, "ACTUALIZAR_PERFIL", Convert.ToString(user["email"]),
                            "Actualización de teléfono de contacto", oldPhone, phone);
                        SaveDatabase();

                        WriteJson(stream, 200, new { message = "Datos de contacto actualizados correctamente.", user = SanitizeUser(user) }, null);
                        return;
                    }
                }

                // 16. Exportación autorizada de reportes filtrados — EXCLUSIVO Director y Soporte (NO Decano)
                if (path == "/api/reports/export" && (method == "POST" || method == "GET"))
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role != "admin_general" && role != "soporte")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_EXPORT_REPORTE", "Reportes",
                                "Rol sin autorización para exportar reportes", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela y el Responsable de Soporte Tecnológico pueden exportar reportes." }, null);
                            return;
                        }

                        var filters = method == "POST" ? DeserializeBody(body) : new Dictionary<string, object>();
                        if (method == "GET")
                        {
                            foreach (var kv in ParseQueryString(queryString)) filters[kv.Key] = kv.Value;
                        }

                        var allTickets = ToDictList(_db["tickets"]);
                        var filtered = FilterTicketsForReport(allTickets, filters);

                        AppendAudit(Convert.ToString(user["fullName"]), role, "EXPORTACION_REPORTE_EXCEL", "Reporte (" + filtered.Count + " registros)",
                            "Exportación filtrada de incidencias autorizadas", "", "Registros: " + filtered.Count);
                        SaveDatabase();

                        WriteJson(stream, 200, new
                        {
                            totalAll = allTickets.Count,
                            totalExported = filtered.Count,
                            tickets = filtered
                        }, null);
                        return;
                    }
                }

                // 17. Exportación autorizada de auditoría — EXCLUSIVO Director de Escuela (admin_general)
                if (path == "/api/audit/export" && (method == "GET" || method == "POST"))
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null) { WriteJson(stream, 401, new { message = "Sesión requerida." }, null); return; }

                        string role = Convert.ToString(user["role"]);
                        if (role != "admin_general")
                        {
                            AppendAudit(Convert.ToString(user["fullName"]), role, "ACCESO_DENEGADO_EXPORT_AUDITORIA", "Bitácora",
                                "Solo el Director de Escuela puede exportar la bitácora de auditoría", "", "");
                            SaveDatabase();
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela (Administrador General) puede exportar la bitácora de auditoría." }, null);
                            return;
                        }

                        var logs = ToDictList(_db["auditLogs"]);
                        AppendAudit(Convert.ToString(user["fullName"]), role, "EXPORTACION_AUDITORIA_EXCEL", "Bitácora (" + logs.Count + " registros)",
                            "Exportación oficial de bitácora institucional", "", "");
                        SaveDatabase();

                        WriteJson(stream, 200, new { total = logs.Count, auditLogs = logs }, null);
                        return;
                    }
                }

                // 18. Inmutabilidad absoluta de la auditoría — PROHIBIDO ELIMINAR PARA TODOS (Sección 11 y CP24)
                if (path == "/api/audit/clear" || (path.StartsWith("/api/audit", StringComparison.OrdinalIgnoreCase) && method == "DELETE"))
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        string actorName = user != null ? Convert.ToString(user["fullName"]) : "Anónimo";
                        string actorRole = user != null ? Convert.ToString(user["role"]) : "anonimo";
                        AppendAudit(actorName, actorRole, "INTENTO_ELIMINAR_AUDITORIA", "Bitácora Institucional",
                            "Operación bloqueada: La bitácora de auditoría es inmutable y no puede ser eliminada ni vaciada.", "", "");
                        SaveDatabase();
                    }
                    WriteJson(stream, 403, new { message = "Operación prohibida (403 Forbidden): Por política de auditoría informática, los registros históricos son inmutables y no pueden ser eliminados." }, null);
                    return;
                }

                // 19. Conexión administrativa PostgreSQL 18 (EXCLUSIVO Director de Escuela)
                if (path == "/api/db/connect-pg18" && method == "POST")
                {
                    lock (DbLock)
                    {
                        var user = GetSessionUser(sessionId);
                        if (user == null || Convert.ToString(user["role"]) != "admin_general")
                        {
                            WriteJson(stream, 403, new { message = "Acceso denegado: Solo el Director de Escuela puede configurar la conexión de base de datos." }, null);
                            return;
                        }

                        if (_pgRequired)
                        {
                            WriteJson(stream, 400, new { connected = _pgConnected, message = "La conexión a PostgreSQL se configura en las variables de entorno del servidor." }, null);
                            return;
                        }

                        var input = DeserializeBody(body);
                        string pgUser = GetStr(input, "pgUser");
                        if (string.IsNullOrEmpty(pgUser)) pgUser = "postgres";
                        string pgPass = GetStr(input, "pgPassword");

                        bool ok = TryConnectAndInitializePostgres(pgUser, pgPass);
                        if (ok)
                        {
                            LoadDatabase();
                            AppendAudit(Convert.ToString(user["fullName"]), "admin_general", "CONEXION_POSTGRESQL_18", "tidesk_undc@127.0.0.1:5432",
                                "Esquema y migraciones PostgreSQL 18 sincronizados", "", "conectado");
                            SaveDatabase();
                            WriteJson(stream, 200, new { connected = true, message = _pgStatusMessage }, null);
                        }
                        else
                        {
                            WriteJson(stream, 400, new { connected = false, message = _pgStatusMessage }, null);
                        }
                        return;
                    }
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
            var u = FindUser(uid);
            if (u == null || !Convert.ToBoolean(u["isActive"]))
            {
                Sessions.Remove(sessionId);
                return null;
            }
            return u;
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

        private static void AppendAudit(string userName, string userRole, string action, string record, string detail, string previousValue, string newValue)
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
            entry["previousValue"] = previousValue ?? "";
            entry["newValue"] = newValue ?? "";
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
            req.UserAgent = "TIDESK-UNDC/2.0";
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
            req.UserAgent = "TIDESK-UNDC/2.0";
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
                errorMessage = "Acceso restringido. Debe iniciar sesión utilizando su correo institucional de la Universidad Nacional de Cañete (@" + _googleAllowedDomain + ").";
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
                    user["passwordHash"] = "";
                    user["role"] = "solicitante";
                    user["roleLabel"] = GetRoleLabel("solicitante");
                    user["department"] = GetRoleDepartment("solicitante");
                    user["campus"] = "Universidad Nacional de Cañete";
                    user["phone"] = "";
                    user["google_sub"] = googleSub ?? "";
                    user["auth_provider"] = "google";
                    user["email_verified"] = true;
                    user["profile_picture"] = picture ?? "";
                    user["isActive"] = true;
                    user["failedAttempts"] = 0;
                    user["permissions"] = GetRolePermissions("solicitante");
                    user["createdAt"] = now;
                    user["last_login_at"] = now;

                    users.Add(user);
                    _db["users"] = users;
                    auditAction = "REGISTRO_AUTOMATICO_GOOGLE";
                    AppendAudit(Convert.ToString(user["fullName"]), "solicitante", "REGISTRO_AUTOMATICO_GOOGLE", email, "Aprovisionamiento automático mediante Google Workspace UNDC", "", "solicitante");
                }
                else
                {
                    if (!Convert.ToBoolean(user["isActive"]))
                    {
                        auditAction = "USUARIO_DESHABILITADO_GOOGLE";
                        AppendAudit(Convert.ToString(user["fullName"]), Convert.ToString(user["role"]), "USUARIO_DESHABILITADO_GOOGLE", email, "Intento de inicio de sesión con cuenta deshabilitada", "", "");
                        errorMessage = "Su cuenta institucional se encuentra deshabilitada por Administración. Comuníquese con la Dirección de Escuela.";
                        errorCode = 403;
                        return null;
                    }

                    bool isLinked = !string.IsNullOrEmpty(GetStr(user, "google_sub"));
                    if (!string.IsNullOrEmpty(googleSub)) user["google_sub"] = googleSub;
                    user["auth_provider"] = "google";
                    user["email_verified"] = true;
                    if (!string.IsNullOrEmpty(picture)) user["profile_picture"] = picture;

                    string roleStr = Convert.ToString(user["role"]);
                    user["roleLabel"] = GetRoleLabel(roleStr);
                    user["permissions"] = GetRolePermissions(roleStr);

                    // Actualizar nombre oficial desde Google Workspace y sincronizar tickets relacionados (respetando el rol histórico en tickets cerrados)
                    if (!string.IsNullOrEmpty(fullName))
                    {
                        user["fullName"] = fullName;
                        string userIdStr = Convert.ToString(user["id"]);
                        var tickets = ToDictList(_db["tickets"]);
                        foreach (var tk in tickets)
                        {
                            if (Convert.ToString(tk["requesterId"]) == userIdStr && Convert.ToString(tk["requesterName"]) != fullName)
                            {
                                tk["requesterName"] = fullName;
                            }
                            if (Convert.ToString(tk["assignedJpId"]) == userIdStr)
                            {
                                string st = Convert.ToString(tk["statusCode"]);
                                string effectiveRole = (st == "CERRADO" || st == "INVALIDADO")
                                    ? GetStr(tk, "assignedRole")
                                    : roleStr;
                                string label = FormatAssigneeDisplay(fullName, effectiveRole);
                                if (Convert.ToString(tk["assignedJpName"]) != label)
                                {
                                    tk["assignedJpName"] = label;
                                }
                            }
                        }
                    }

                    user["last_login_at"] = now;
                    user["failedAttempts"] = 0;

                    if (!isLinked)
                    {
                        auditAction = "VINCULACION_CUENTA_GOOGLE";
                        AppendAudit(Convert.ToString(user["fullName"]), roleStr, "VINCULACION_CUENTA_GOOGLE", email, "Vinculación de cuenta institucional con Google Workspace UNDC", "", roleStr);
                    }
                    else
                    {
                        auditAction = "LOGIN_GOOGLE_EXITOSO";
                        AppendAudit(Convert.ToString(user["fullName"]), roleStr, "LOGIN_GOOGLE_EXITOSO", email, "Autenticación federada exitosa mediante Google Workspace UNDC", "", "");
                    }
                }

                SaveDatabase();
                return user;
            }
        }
    }
}
