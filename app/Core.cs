using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexRelay
{
    public class Profile
    {
        public string Id, Name, AccountKey, Created, LastUsed, Dir, AuthPath;
        public int SortOrder;
        public Dictionary<string, object> Meta;
    }

    public class QuotaWindow
    {
        public double UsedPercent;
        public string ResetAt;          // ISO 时间或 null
        public long? ResetAfterSeconds;
    }

    public class Quota
    {
        public QuotaWindow Primary, Secondary;
        public string CheckedAt;
        public bool Stale;
    }

    // 核心逻辑:账号库、接力切换、设备码授权、额度查询。
    // 所有登录文件只存在本机;额度查询只把令牌发给 chatgpt.com 官方接口,不写日志。
    public static class Core
    {
        public const string Version = "1.0";
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        // ---------- 路径 ----------
        public static string DataDir
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("CODEX_SWITCHER_DATA_DIR");
                if (!string.IsNullOrEmpty(env)) return env;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexAccountSwitcher");
            }
        }
        public static string CodexHome
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("CODEX_SWITCHER_CODEX_HOME");
                if (!string.IsNullOrEmpty(env)) return env;
                env = Environment.GetEnvironmentVariable("CODEX_HOME");
                if (!string.IsNullOrEmpty(env)) return env;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            }
        }
        public static string ProfilesDir { get { return Path.Combine(DataDir, "profiles"); } }
        public static string CurrentAuthPath { get { return Path.Combine(CodexHome, "auth.json"); } }
        static string SettingsPath { get { return Path.Combine(DataDir, "settings.json"); } }

        public static void EnsureDirs()
        {
            foreach (string d in new[] { DataDir, ProfilesDir, Path.Combine(DataDir, "backups"), CodexHome })
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
        }

        // ---------- 设置 ----------
        public class Settings
        {
            public bool AutoStart;
            public int BallX = -1, BallY = -1;
            public string ThemeMode = "system";
        }
        public static Settings ReadSettings()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var d = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                    if (d != null)
                    {
                        if (d.ContainsKey("autoStart")) s.AutoStart = Convert.ToBoolean(d["autoStart"]);
                        if (d.ContainsKey("ballX")) s.BallX = Convert.ToInt32(d["ballX"]);
                        if (d.ContainsKey("ballY")) s.BallY = Convert.ToInt32(d["ballY"]);
                        if (d.ContainsKey("themeMode")) s.ThemeMode = Convert.ToString(d["themeMode"]);
                    }
                }
            }
            catch { }
            return s;
        }
        public static void WriteSettings(Settings s)
        {
            EnsureDirs();
            var d = new Dictionary<string, object>
            {
                { "autoStart", s.AutoStart }, { "ballX", s.BallX },
                { "ballY", s.BallY }, { "themeMode", s.ThemeMode }
            };
            File.WriteAllText(SettingsPath, Json.Serialize(d), new UTF8Encoding(false));
        }
        public static void WriteErrorLog(string where, Exception ex)
        {
            try
            {
                EnsureDirs();
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + where + ": " + ex + "\r\n";
                File.AppendAllText(Path.Combine(DataDir, "error.log"), line, new UTF8Encoding(false));
            }
            catch { }
        }

        // ---------- 登录文件识别与体检 ----------
        static string Sha256Hex(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
        static Dictionary<string, object> ReadAuthJson(string path, out string raw)
        {
            raw = null;
            if (!File.Exists(path)) throw new Exception("找不到这个文件，请重新选择。");
            raw = File.ReadAllText(path, Encoding.UTF8);
            Dictionary<string, object> json;
            try { json = Json.Deserialize<Dictionary<string, object>>(raw); }
            catch { throw new Exception("这个文件不是有效的登录文件，请确认选对了文件。"); }
            if (json == null) throw new Exception("这个文件不是登录文件的格式，不能导入。");
            return json;
        }
        static string Str(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return null;
            return Convert.ToString(d[key]);
        }
        static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key)) return null;
            return d[key] as Dictionary<string, object>;
        }
        // 账号指纹:只用于识别是不是同一个账号,不保存令牌本身。口径与旧版一致。
        public static string AuthAccountKey(string path)
        {
            string raw; var json = ReadAuthJson(path, out raw);
            var tokens = Obj(json, "tokens");
            string accountId = Str(tokens, "account_id");
            if (!string.IsNullOrEmpty(accountId)) return Sha256Hex("chatgpt:" + accountId);
            string apiKey = Str(json, "OPENAI_API_KEY");
            if (!string.IsNullOrEmpty(apiKey) && apiKey.Length > 10) return Sha256Hex("apikey:" + apiKey);
            var candidates = new List<string>();
            if (tokens != null)
            {
                candidates.Add(Str(tokens, "login_owner_id"));
                candidates.Add(Str(tokens, "access_token"));
                candidates.Add(Str(tokens, "id_token"));
                candidates.Add(Str(tokens, "refresh_token"));
            }
            candidates.Add(Str(json, "account_id"));
            candidates.Add(Str(json, "access_token"));
            candidates.Add(Str(json, "id_token"));
            candidates.Add(Str(json, "refresh_token"));
            candidates.Add(apiKey);
            foreach (string c in candidates)
                if (!string.IsNullOrEmpty(c) && c.Length > 3) return Sha256Hex("auth:" + c);
            return Sha256Hex("authfile:" + raw.Trim());
        }
        // 体检:关键看有没有可续期的登录凭证。插件导出的文件缺这一项,必须重新授权修复。
        public static string AuthHealth(string path, out string message)
        {
            Dictionary<string, object> json;
            try { string raw; json = ReadAuthJson(path, out raw); }
            catch (Exception ex) { message = ex.Message; return "Invalid"; }
            string apiKey = Str(json, "OPENAI_API_KEY");
            if (!string.IsNullOrEmpty(apiKey) && apiKey.Length > 10) { message = "可用"; return "Ok"; }
            var tokens = Obj(json, "tokens");
            if (tokens != null)
            {
                string refresh = Str(tokens, "refresh_token") ?? "";
                string access = Str(tokens, "access_token") ?? "";
                if (refresh.Length > 10 && access.Length > 10) { message = "可用"; return "Ok"; }
                if (access.Length > 10) { message = "登录不完整，需要重新授权"; return "NeedsReauth"; }
            }
            message = "这个文件里没有可用的登录信息。";
            return "Invalid";
        }
        static void CopyFileAtomic(string source, string dest)
        {
            string dir = Path.GetDirectoryName(dest);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, ".tmp-" + Guid.NewGuid().ToString("N") + ".json");
            File.Copy(source, tmp, true);
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(tmp, dest);
        }

        // ---------- 账号库 ----------
        static Dictionary<string, object> ReadMeta(string profileDir)
        {
            string p = Path.Combine(profileDir, "meta.json");
            if (!File.Exists(p)) return null;
            try { return Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(p, Encoding.UTF8)); }
            catch { return null; }
        }
        static void WriteMeta(string profileDir, Dictionary<string, object> meta)
        {
            File.WriteAllText(Path.Combine(profileDir, "meta.json"), Json.Serialize(meta), new UTF8Encoding(false));
        }
        public static List<Profile> GetProfiles()
        {
            EnsureDirs();
            var list = new List<Profile>();
            foreach (string dir in Directory.GetDirectories(ProfilesDir))
            {
                var meta = ReadMeta(dir);
                string auth = Path.Combine(dir, "auth.json");
                if (meta == null || !File.Exists(auth)) continue;
                int sort = 0;
                if (meta.ContainsKey("sortOrder") && meta["sortOrder"] != null)
                    sort = Convert.ToInt32(meta["sortOrder"]);
                list.Add(new Profile
                {
                    Id = Str(meta, "id"), Name = Str(meta, "name"),
                    AccountKey = Str(meta, "accountKey"), Created = Str(meta, "created"),
                    LastUsed = Str(meta, "lastUsed") ?? "", SortOrder = sort,
                    Dir = dir, AuthPath = auth, Meta = meta
                });
            }
            list.Sort(delegate(Profile a, Profile b)
            {
                int c = a.SortOrder.CompareTo(b.SortOrder);
                return c != 0 ? c : string.Compare(a.Created, b.Created, StringComparison.Ordinal);
            });
            return list;
        }
        static void EnsureSortOrders()
        {
            var profiles = GetProfiles();
            bool needsFix = false;
            foreach (var p in profiles) if (p.SortOrder <= 0) needsFix = true;
            if (!needsFix) return;
            profiles.Sort(delegate(Profile a, Profile b) { return string.Compare(a.Created, b.Created, StringComparison.Ordinal); });
            for (int i = 0; i < profiles.Count; i++)
            {
                profiles[i].Meta["sortOrder"] = i + 1;
                WriteMeta(profiles[i].Dir, profiles[i].Meta);
            }
        }
        public static string CurrentAccountKey()
        {
            if (!File.Exists(CurrentAuthPath)) return null;
            try { return AuthAccountKey(CurrentAuthPath); } catch { return null; }
        }
        // 当前 Codex 正在用的登录是否完整;无文件返回 null
        public static string CurrentAuthHealth()
        {
            if (!File.Exists(CurrentAuthPath)) return null;
            string msg;
            return AuthHealth(CurrentAuthPath, out msg);
        }
        // 令牌被服务器明确拒绝后打的失效标记(额度查询 401/403 且令牌未过期时)
        public static bool IsAuthInvalid(Profile p)
        {
            return p != null && p.Meta != null && p.Meta.ContainsKey("authInvalid")
                && p.Meta["authInvalid"] != null && Convert.ToBoolean(p.Meta["authInvalid"]);
        }
        public static void SetAuthInvalid(Profile p, bool invalid)
        {
            try
            {
                var meta = ReadMeta(p.Dir) ?? p.Meta;
                if (invalid) meta["authInvalid"] = true; else meta.Remove("authInvalid");
                WriteMeta(p.Dir, meta);
                p.Meta = meta;
            }
            catch { }
        }
        // access_token 是否已过 JWT 过期时间;解析不了返回 false(不误判失效)
        public static bool AccessTokenExpired(string authPath)
        {
            try
            {
                string raw; var json = ReadAuthJson(authPath, out raw);
                string access = Str(Obj(json, "tokens"), "access_token");
                if (string.IsNullOrEmpty(access)) return false;
                string[] parts = access.Split('.');
                if (parts.Length < 2) return false;
                string payload = parts[1].Replace('-', '+').Replace('_', '/');
                while (payload.Length % 4 != 0) payload += "=";
                string text = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
                var claims = Json.Deserialize<Dictionary<string, object>>(text);
                if (claims == null || !claims.ContainsKey("exp") || claims["exp"] == null) return false;
                double exp = Convert.ToDouble(claims["exp"]);
                double now = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                return exp < now;
            }
            catch { return false; }
        }
        public class AddResult { public string Id, Name; public bool Updated; }
        public static AddResult AddProfile(string name, string sourceAuth)
        {
            EnsureDirs();
            if (string.IsNullOrWhiteSpace(name)) throw new Exception("账号名字不能为空。");
            string healthMsg;
            if (AuthHealth(sourceAuth, out healthMsg) != "Ok")
                throw new Exception("这个登录文件不完整（缺少可续期的凭证），已拦下、没有保存。请用设备码重新授权修复，不要直接使用这个文件。");
            string key = AuthAccountKey(sourceAuth);
            foreach (var p in GetProfiles())
            {
                if (p.AccountKey == key)
                {
                    CopyFileAtomic(sourceAuth, p.AuthPath);
                    p.Meta["name"] = name;
                    p.Meta.Remove("authInvalid");
                    WriteMeta(p.Dir, p.Meta);
                    return new AddResult { Id = p.Id, Name = name, Updated = true };
                }
            }
            EnsureSortOrders();
            int maxSort = 0;
            foreach (var p in GetProfiles()) if (p.SortOrder > maxSort) maxSort = p.SortOrder;
            string id = Guid.NewGuid().ToString("N");
            string dir = Path.Combine(ProfilesDir, id);
            Directory.CreateDirectory(dir);
            CopyFileAtomic(sourceAuth, Path.Combine(dir, "auth.json"));
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            WriteMeta(dir, new Dictionary<string, object>
            {
                { "id", id }, { "name", name }, { "accountKey", key },
                { "created", now }, { "lastUsed", "" }, { "sortOrder", maxSort + 1 }
            });
            return new AddResult { Id = id, Name = name, Updated = false };
        }
        static Profile FindProfile(string id)
        {
            foreach (var p in GetProfiles()) if (p.Id == id) return p;
            throw new Exception("找不到这个账号，可能已被删除。");
        }
        public static string RenameProfile(string id, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName)) throw new Exception("账号名字不能为空。");
            var p = FindProfile(id);
            p.Meta["name"] = newName.Trim();
            WriteMeta(p.Dir, p.Meta);
            return newName.Trim();
        }
        public static string RemoveProfile(string id)
        {
            var p = FindProfile(id);
            Directory.Delete(p.Dir, true);
            return p.Name;
        }
        public static bool MoveProfile(string id, string dir)
        {
            EnsureSortOrders();
            var profiles = GetProfiles();
            int index = -1;
            for (int i = 0; i < profiles.Count; i++) if (profiles[i].Id == id) index = i;
            if (index < 0) throw new Exception("找不到这个账号，可能已被删除。");
            int swap = dir == "Up" ? index - 1 : index + 1;
            if (swap < 0 || swap >= profiles.Count) return false;
            var a = profiles[index]; var b = profiles[swap];
            object tmp = a.Meta["sortOrder"];
            a.Meta["sortOrder"] = b.Meta["sortOrder"];
            b.Meta["sortOrder"] = tmp;
            WriteMeta(a.Dir, a.Meta); WriteMeta(b.Dir, b.Meta);
            return true;
        }
        // 把当前 Codex 正在用的登录存回账号库(续期后的新凭证不能丢)
        public static Profile SaveCurrentProfile(string fallbackName)
        {
            EnsureDirs();
            if (!File.Exists(CurrentAuthPath)) return null;
            string healthMsg;
            // 当前登录不完整(插件坏文件等):不存成健康账号,也绝不覆盖已有好存档
            if (AuthHealth(CurrentAuthPath, out healthMsg) != "Ok") return null;
            string key = AuthAccountKey(CurrentAuthPath);
            foreach (var p in GetProfiles())
            {
                if (p.AccountKey == key) { CopyFileAtomic(CurrentAuthPath, p.AuthPath); return p; }
            }
            var r = AddProfile(fallbackName ?? "当前账号", CurrentAuthPath);
            return FindProfile(r.Id);
        }
        static void BackupCurrentAuth()
        {
            if (!File.Exists(CurrentAuthPath)) return;
            string backupDir = Path.Combine(DataDir, "backups");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(CurrentAuthPath, Path.Combine(backupDir, "auth-" + stamp + ".json"), true);
            var files = new List<FileInfo>(new DirectoryInfo(backupDir).GetFiles("auth-*.json"));
            files.Sort(delegate(FileInfo a, FileInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
            for (int i = 10; i < files.Count; i++) { try { files[i].Delete(); } catch { } }
        }
        // 确保 Codex 用文件方式存登录,否则换账号不生效
        static void EnsureFileCredentialStore()
        {
            string config = Path.Combine(CodexHome, "config.toml");
            if (!File.Exists(config))
            {
                File.WriteAllText(config, "cli_auth_credentials_store = \"file\"\r\n", new UTF8Encoding(false));
                return;
            }
            string text = File.ReadAllText(config, Encoding.UTF8);
            if (Regex.IsMatch(text, @"(?m)^\s*cli_auth_credentials_store\s*="))
            {
                if (!Regex.IsMatch(text, "(?m)^\\s*cli_auth_credentials_store\\s*=\\s*\"file\""))
                {
                    text = Regex.Replace(text, @"(?m)^\s*cli_auth_credentials_store\s*=.*$",
                        "cli_auth_credentials_store = \"file\"");
                    File.WriteAllText(config, text, new UTF8Encoding(false));
                }
            }
            else
            {
                File.WriteAllText(config, "cli_auth_credentials_store = \"file\"\r\n" + text, new UTF8Encoding(false));
            }
        }

        // ---------- Codex 桌面版控制 ----------
        static string CodexPackageFamily()
        {
            try
            {
                var psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -Command \"(Get-AppxPackage -Name 'OpenAI.Codex').PackageFamilyName\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var proc = Process.Start(psi))
                {
                    string outText = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(8000);
                    outText = (outText ?? "").Trim();
                    if (outText.Length > 0) return outText.Split('\n')[0].Trim();
                }
            }
            catch { }
            return null;
        }
        public static bool CodexInstalled()
        {
            if (CodexPackageFamily() != null) return true;
            return FindCodexCli() != null;
        }
        static List<Process> CodexProcesses()
        {
            var list = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string path = p.MainModule.FileName;
                    if (path != null && path.IndexOf("\\WindowsApps\\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0)
                        list.Add(p);
                }
                catch { }
            }
            return list;
        }
        static void CloseCodex()
        {
            var procs = CodexProcesses();
            if (procs.Count == 0) return;
            foreach (var p in procs) { try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); } catch { } }
            DateTime deadline = DateTime.Now.AddSeconds(8);
            while (DateTime.Now < deadline)
            {
                if (CodexProcesses().Count == 0) return;
                Thread.Sleep(400);
            }
            foreach (var p in CodexProcesses()) { try { p.Kill(); } catch { } }
            Thread.Sleep(800);
        }
        public static void StartCodex()
        {
            string family = CodexPackageFamily();
            if (family == null) throw new Exception("没有检测到 Codex 桌面版，请先安装 Codex 再使用接力。");
            Process.Start("explorer.exe", "shell:AppsFolder\\" + family + "!App");
        }
        public class SwitchResult { public string Name; public bool AlreadyCurrent; }
        public static SwitchResult SwitchProfile(string id, bool skipClose, bool skipRestart, bool forceReapply)
        {
            EnsureDirs();
            var target = FindProfile(id);
            string targetMsg;
            if (AuthHealth(target.AuthPath, out targetMsg) != "Ok" || IsAuthInvalid(target))
                throw new Exception("「" + target.Name + "」的登录已失效或不完整，已拦下、没有切换，Codex 里现在的账号不受影响。请先点「重新授权」修复这个账号。");
            AuthAccountKey(target.AuthPath);
            string currentKey = CurrentAccountKey();
            bool same = currentKey == target.AccountKey;
            if (same && !forceReapply)
            {
                if (!skipRestart) StartCodex();
                return new SwitchResult { Name = target.Name, AlreadyCurrent = true };
            }
            // 切换前记录原账号额度快照(查不到不阻塞切换)
            if (!same) SnapshotCurrentQuota();
            if (!same) { try { SaveCurrentProfile(null); } catch { } }
            BackupCurrentAuth();
            if (!skipClose) CloseCodex();
            EnsureFileCredentialStore();
            CopyFileAtomic(target.AuthPath, CurrentAuthPath);
            target.Meta["lastUsed"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            WriteMeta(target.Dir, target.Meta);
            if (!skipRestart) { Thread.Sleep(600); StartCodex(); }
            return new SwitchResult { Name = target.Name, AlreadyCurrent = false };
        }

        // ---------- 设备码授权(官方登录,无需手机号) ----------
        public static string FindCodexCli()
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                try
                {
                    string c = Path.Combine(dir.Trim(), "codex.exe");
                    if (File.Exists(c)) return c;
                }
                catch { }
            }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (string c in new[]
            {
                Path.Combine(local, @"Microsoft\WinGet\Links\codex.exe"),
                Path.Combine(profile, @".local\bin\codex.exe"),
                Path.Combine(appData, @"npm\codex.cmd")
            }) if (File.Exists(c)) return c;
            try
            {
                string family = CodexPackageFamily();
                if (family != null)
                {
                    var psi = new ProcessStartInfo("powershell.exe",
                        "-NoProfile -Command \"(Get-AppxPackage -Name 'OpenAI.Codex').InstallLocation\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                    using (var proc = Process.Start(psi))
                    {
                        string loc = (proc.StandardOutput.ReadToEnd() ?? "").Trim();
                        proc.WaitForExit(8000);
                        if (loc.Length > 0 && Directory.Exists(loc))
                        {
                            string[] found = Directory.GetFiles(loc, "codex.exe", SearchOption.AllDirectories);
                            if (found.Length > 0) return found[0];
                        }
                    }
                }
            }
            catch { }
            return null;
        }
        public class DeviceAuthParsed { public string Url, Code; }
        public static DeviceAuthParsed ParseDeviceAuthOutput(string output)
        {
            var r = new DeviceAuthParsed();
            if (string.IsNullOrEmpty(output)) return r;
            output = Regex.Replace(output, "\x1B\\[[0-9;]*[A-Za-z]", "");
            var m = Regex.Match(output, "https?://[^\\s\"']+");
            if (m.Success) r.Url = m.Value.TrimEnd('.', ',', ')');
            m = Regex.Match(output, @"\b[A-Z0-9]{4}-[A-Z0-9]{4,6}\b");
            if (m.Success) r.Code = m.Value;
            else
            {
                m = Regex.Match(output, @"\b[A-Z0-9]{8,}\b");
                if (m.Success) r.Code = m.Value;
            }
            return r;
        }
        public class DeviceAuthSession
        {
            public Process Proc;
            public string SessionDir, HomeDir, LogPath, AuthPath;
            public DateTime StartedAt;
        }
        public static DeviceAuthSession StartDeviceAuthSession()
        {
            string cli = FindCodexCli();
            if (cli == null) throw new Exception("没有找到 Codex 程序，请先安装 Codex 桌面版。");
            string sessionDir = Path.Combine(Path.GetTempPath(), "CodexRelayAuth-" + Guid.NewGuid().ToString("N"));
            string homeDir = Path.Combine(sessionDir, "home");
            Directory.CreateDirectory(homeDir);
            string logPath = Path.Combine(sessionDir, "output.log");
            var psi = new ProcessStartInfo("cmd.exe",
                "/c \"\"" + cli + "\" login --device-auth > \"" + logPath + "\" 2>&1\"")
            { UseShellExecute = false, CreateNoWindow = true };
            psi.EnvironmentVariables["CODEX_HOME"] = homeDir;
            var proc = new Process { StartInfo = psi };
            proc.Start();
            return new DeviceAuthSession
            {
                Proc = proc, SessionDir = sessionDir, HomeDir = homeDir, LogPath = logPath,
                AuthPath = Path.Combine(homeDir, "auth.json"), StartedAt = DateTime.Now
            };
        }
        public static string DeviceAuthOutput(DeviceAuthSession s)
        {
            if (s == null || !File.Exists(s.LogPath)) return "";
            try
            {
                using (var fs = new FileStream(s.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch { return ""; }
        }
        public static void StopDeviceAuthSession(DeviceAuthSession s)
        {
            if (s == null) return;
            try
            {
                if (!s.Proc.HasExited)
                {
                    var psi = new ProcessStartInfo("taskkill.exe", "/PID " + s.Proc.Id + " /T /F")
                    { UseShellExecute = false, CreateNoWindow = true };
                    using (var p = Process.Start(psi)) p.WaitForExit(5000);
                }
            }
            catch { }
            try { Directory.Delete(s.SessionDir, true); } catch { }
        }

        // ---------- 额度查询 ----------
        // 用存档里的 access_token 只读查询官方接口;不刷新、不轮换 refresh_token,避免弄坏存档。
        // 接口未公开文档,失败/变动时静默降级为上次记录值。
        public static Quota QueryQuota(string authPath, int timeoutMs)
        {
            int httpStatus;
            return QueryQuota(authPath, timeoutMs, out httpStatus);
        }
        public static Quota QueryQuota(string authPath, int timeoutMs, out int httpStatus)
        {
            httpStatus = 0;
            try
            {
                string raw; var json = ReadAuthJson(authPath, out raw);
                var tokens = Obj(json, "tokens");
                string access = Str(tokens, "access_token");
                string accountId = Str(tokens, "account_id");
                if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(accountId)) return null;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create("https://chatgpt.com/backend-api/wham/usage");
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.Headers["Authorization"] = "Bearer " + access;
                req.Headers["ChatGPT-Account-Id"] = accountId;
                req.UserAgent = "CodexRelay/1.0";
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    body = reader.ReadToEnd();
                var data = Json.Deserialize<Dictionary<string, object>>(body);
                var limit = Obj(data, "rate_limit");
                if (limit == null) return null;
                var q = new Quota
                {
                    Primary = ParseWindow(Obj(limit, "primary_window")),
                    Secondary = ParseWindow(Obj(limit, "secondary_window")),
                    CheckedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                    Stale = false
                };
                if (q.Primary == null && q.Secondary == null) return null;
                return q;
            }
            catch (Exception ex)
            {
                string detail = ex.GetType().Name;
                var we = ex as WebException;
                if (we != null && we.Response != null)
                {
                    httpStatus = (int)((HttpWebResponse)we.Response).StatusCode;
                    detail += " HTTP " + httpStatus;
                }
                WriteErrorLog("额度查询失败 " + detail, new Exception(detail));
                return null;
            }
        }
        static QuotaWindow ParseWindow(Dictionary<string, object> w)
        {
            if (w == null || !w.ContainsKey("used_percent")) return null;
            var qw = new QuotaWindow { UsedPercent = Convert.ToDouble(w["used_percent"]) };
            if (w.ContainsKey("reset_after_seconds") && w["reset_after_seconds"] != null)
                qw.ResetAfterSeconds = Convert.ToInt64(w["reset_after_seconds"]);
            if (w.ContainsKey("reset_at") && w["reset_at"] != null)
            {
                object v = w["reset_at"];
                double epoch;
                if (double.TryParse(Convert.ToString(v), out epoch) && epoch > 1000000000)
                {
                    qw.ResetAt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                        .AddSeconds(epoch).ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss");
                }
                else qw.ResetAt = Convert.ToString(v);
            }
            if (qw.ResetAt == null && qw.ResetAfterSeconds.HasValue)
                qw.ResetAt = DateTime.Now.AddSeconds(qw.ResetAfterSeconds.Value).ToString("yyyy-MM-ddTHH:mm:ss");
            return qw;
        }
        // 把额度快照存入账号 meta,下次查不到时显示上次记录
        public static void SaveQuotaSnapshot(Profile p, Quota q)
        {
            if (p == null || q == null) return;
            try
            {
                var meta = ReadMeta(p.Dir) ?? p.Meta;
                if (q.Primary != null)
                {
                    meta["quotaPrimaryUsed"] = q.Primary.UsedPercent;
                    meta["quotaPrimaryResetAt"] = q.Primary.ResetAt;
                }
                if (q.Secondary != null)
                {
                    meta["quotaSecondaryUsed"] = q.Secondary.UsedPercent;
                    meta["quotaSecondaryResetAt"] = q.Secondary.ResetAt;
                }
                meta["quotaCheckedAt"] = q.CheckedAt;
                WriteMeta(p.Dir, meta);
                p.Meta = meta;
            }
            catch { }
        }
        public static Quota QuotaFromMeta(Profile p)
        {
            var meta = p.Meta;
            if (meta == null || !meta.ContainsKey("quotaCheckedAt")) return null;
            var q = new Quota { CheckedAt = Str(meta, "quotaCheckedAt"), Stale = true };
            DateTime checkedTime;
            if (DateTime.TryParse(q.CheckedAt, out checkedTime) &&
                (DateTime.Now - checkedTime).TotalMinutes < 15)
                q.Stale = false;
            if (meta.ContainsKey("quotaPrimaryUsed") && meta["quotaPrimaryUsed"] != null)
                q.Primary = new QuotaWindow
                {
                    UsedPercent = Convert.ToDouble(meta["quotaPrimaryUsed"]),
                    ResetAt = Str(meta, "quotaPrimaryResetAt")
                };
            if (meta.ContainsKey("quotaSecondaryUsed") && meta["quotaSecondaryUsed"] != null)
                q.Secondary = new QuotaWindow
                {
                    UsedPercent = Convert.ToDouble(meta["quotaSecondaryUsed"]),
                    ResetAt = Str(meta, "quotaSecondaryResetAt")
                };
            if (q.Primary == null && q.Secondary == null) return null;
            return q;
        }
        // 切换前记录原账号额度(尽力而为,超时不阻塞)
        static void SnapshotCurrentQuota()
        {
            try
            {
                string key = CurrentAccountKey();
                if (key == null) return;
                foreach (var p in GetProfiles())
                {
                    if (p.AccountKey != key) continue;
                    var q = QueryQuota(CurrentAuthPath, 4000);
                    if (q != null) SaveQuotaSnapshot(p, q);
                    return;
                }
            }
            catch { }
        }
        // 查询单个账号额度并存快照;查不到返回上次记录
        public static Quota RefreshQuota(Profile p, int timeoutMs)
        {
            var q = QueryQuota(p.AuthPath, timeoutMs);
            if (q != null) { SaveQuotaSnapshot(p, q); return q; }
            return QuotaFromMeta(p);
        }
    }
}
