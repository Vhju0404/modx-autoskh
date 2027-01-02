using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ModX.AutoSkh.Core
{
    public sealed class DataStore : IDisposable
    {
        private readonly object _lock = new object();
        private readonly AesGcmWin32 _vault;

        public string DataDir { get; private set; }
        public string RuntimeDir { get { return Path.Combine(DataDir, "runtime"); } }

        private List<Account> _accounts = new List<Account>();
        private List<FarmProfile> _profiles = new List<FarmProfile>();
        private List<ProxyItem> _proxies = new List<ProxyItem>();
        private List<ServerConfig> _servers = new List<ServerConfig>();
        private AppSettings _settings = Defaults.DefaultSettings();
        private List<LootHistoryEntry> _lootHistory = new List<LootHistoryEntry>();

        public DataStore(string dataDir)
        {
            DataDir = Path.GetFullPath(dataDir);
            Directory.CreateDirectory(RuntimeDir);
            string keyPath = Path.Combine(DataDir, ".vault.key");
            byte[] key = null;
            if (File.Exists(keyPath))
            {
                byte[] existing = File.ReadAllBytes(keyPath);
                if (existing.Length == 32) key = existing;
            }
            if (key == null)
            {
                key = AesGcmWin32.GenerateRandomKey32();
                JsonUtil.WriteBytesAtomic(keyPath, key);
            }
            _vault = new AesGcmWin32(key);
            LoadAll();
        }

        public string RuntimeProfilePath(string accountId)
        {
            var sb = new StringBuilder();
            string s = accountId ?? "unknown";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            return Path.Combine(RuntimeDir, "profile_" + sb + ".json");
        }

        public void LoadAll()
        {
            lock (_lock)
            {
                var svs = JsonUtil.ReadFile<List<ServerConfig>>(Path.Combine(DataDir, "servers.json"));
                if (svs == null || svs.Count == 0)
                {
                    _servers = Defaults.OfficialServers();
                    JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "servers.json"), _servers);
                }
                else
                {
                    _servers = svs;
                    if (MigrateOfficialServersLocked(_servers))
                        JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "servers.json"), _servers);
                }

                var profs = JsonUtil.ReadFile<List<FarmProfile>>(Path.Combine(DataDir, "profiles.json"));
                if (profs == null || profs.Count == 0)
                {
                    _profiles = Defaults.DefaultFarmProfiles();
                    JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "profiles.json"), _profiles);
                }
                else
                {
                    foreach (var p in profs) p.Normalize();
                    _profiles = profs;
                    if (!_profiles.Any(p => p.Id == "prof_vps_lite"))
                    {
                        _profiles.Add(Defaults.DefaultFarmProfiles().First(p => p.Id == "prof_vps_lite"));
                        JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "profiles.json"), _profiles);
                    }
                }

                var st = JsonUtil.ReadFile<AppSettings>(Path.Combine(DataDir, "settings.json"));
                if (st == null)
                {
                    _settings = Defaults.DefaultSettings();
                    JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "settings.json"), _settings);
                }
                else
                {
                    st.Normalize();
                    _settings = st;
                }

                _proxies = JsonUtil.ReadFile<List<ProxyItem>>(Path.Combine(DataDir, "proxies.json")) ?? new List<ProxyItem>();
                _lootHistory = JsonUtil.ReadFile<List<LootHistoryEntry>>(Path.Combine(DataDir, "loot_history.json")) ?? new List<LootHistoryEntry>();

                var accs = JsonUtil.ReadFile<List<Account>>(Path.Combine(DataDir, "accounts.json")) ?? new List<Account>();
                foreach (var a in accs)
                {
                    if (!string.IsNullOrEmpty(a.PasswordEnc))
                    {
                        try { a.Password = _vault.DecryptString(a.PasswordEnc); }
                        catch { a.Password = ""; }
                    }
                    else
                    {
                        a.Password = "";
                    }
                    if (string.IsNullOrEmpty(a.ZoneMode)) a.ZoneMode = "profile";
                    if (string.IsNullOrEmpty(a.ProxyId)) a.ProxyId = "auto";
                    if (string.IsNullOrEmpty(a.ProfileId)) a.ProfileId = _profiles[0].Id;
                    if (string.IsNullOrEmpty(a.ServerId)) a.ServerId = _servers[0].Id;
                }
                _accounts = accs;
            }
        }

        public List<Account> GetAccounts() { lock (_lock) { return _accounts.Select(a => a.Clone()).ToList(); } }
        public Account GetAccount(string id) { lock (_lock) { var a = _accounts.FirstOrDefault(x => x.Id == id); return a != null ? a.Clone() : null; } }
        public List<FarmProfile> GetProfiles() { lock (_lock) { return _profiles.Select(p => p.Clone()).ToList(); } }
        public FarmProfile GetProfile(string id)
        {
            lock (_lock)
            {
                var p = _profiles.FirstOrDefault(x => x.Id == id) ?? _profiles.FirstOrDefault();
                return p != null ? p.Clone() : Defaults.DefaultFarmProfiles()[0];
            }
        }
        public List<ProxyItem> GetProxies() { lock (_lock) { return _proxies.ToList(); } }
        public List<ServerConfig> GetServers() { lock (_lock) { return _servers.ToList(); } }
        public ServerConfig GetServer(string id)
        {
            lock (_lock)
            {
                return _servers.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) ?? _servers.FirstOrDefault();
            }
        }
        public AppSettings GetSettings()
        {
            lock (_lock)
            {
                return JsonUtil.Deserialize<AppSettings>(JsonUtil.Serialize(_settings));
            }
        }
        public List<LootHistoryEntry> GetLootHistory() { lock (_lock) { return _lootHistory.ToList(); } }

        public Account SaveAccount(Account acc)
        {
            lock (_lock)
            {
                var copy = acc.Clone();
                if (string.IsNullOrWhiteSpace(copy.Id))
                {
                    copy.Id = "acc_" + Guid.NewGuid().ToString("N").Substring(0, 10);
                    copy.CreatedAt = TimeUtil.NowUnixMs();
                }
                copy.Username = (copy.Username ?? "").Trim();
                copy.PasswordEnc = string.IsNullOrEmpty(copy.Password) ? "" : _vault.EncryptString(copy.Password);
                if (string.IsNullOrEmpty(copy.ZoneMode)) copy.ZoneMode = "profile";
                if (string.IsNullOrEmpty(copy.ProxyId)) copy.ProxyId = "auto";
                if (string.IsNullOrEmpty(copy.ProfileId) && _profiles.Count > 0) copy.ProfileId = _profiles[0].Id;
                if (string.IsNullOrEmpty(copy.ServerId) && _servers.Count > 0) copy.ServerId = _servers[0].Id;

                int idx = _accounts.FindIndex(a => a.Id == copy.Id);
                if (idx >= 0) _accounts[idx] = copy; else _accounts.Add(copy);
                SaveAccountsLocked();
                return copy.Clone();
            }
        }

        public void DeleteAccounts(IEnumerable<string> ids)
        {
            var set = new HashSet<string>(ids ?? Enumerable.Empty<string>());
            lock (_lock)
            {
                _accounts.RemoveAll(a => set.Contains(a.Id));
                SaveAccountsLocked();
            }
            foreach (var id in set)
            {
                try { string pf = RuntimeProfilePath(id); if (File.Exists(pf)) File.Delete(pf); } catch { }
            }
        }

        public void UpdateAccountTitle(string id, string titleName, long expiryMs)
        {
            lock (_lock)
            {
                var a = _accounts.FirstOrDefault(x => x.Id == id);
                if (a == null) return;
                bool changed = false;
                if (!string.IsNullOrEmpty(titleName) && a.TitleName != titleName) { a.TitleName = titleName; changed = true; }
                if (expiryMs > a.TitleExpiryMs) { a.TitleExpiryMs = expiryMs; changed = true; }
                if (changed) SaveAccountsLocked();
            }
        }

        public void MarkAccountDone(string id, bool done, string reason)
        {
            lock (_lock)
            {
                var a = _accounts.FirstOrDefault(x => x.Id == id);
                if (a == null) return;
                a.Done = done;
                a.DoneReason = done ? (reason ?? "") : "";
                SaveAccountsLocked();
            }
        }

        public FarmProfile SaveProfile(FarmProfile prof)
        {
            lock (_lock)
            {
                var copy = prof.Clone();
                copy.Normalize();
                if (string.IsNullOrWhiteSpace(copy.Id))
                    copy.Id = "prof_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                int idx = _profiles.FindIndex(p => p.Id == copy.Id);
                if (idx >= 0) _profiles[idx] = copy; else _profiles.Add(copy);
                JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "profiles.json"), _profiles);
                return copy.Clone();
            }
        }

        public bool DeleteProfile(string id)
        {
            lock (_lock)
            {
                if (_profiles.Count <= 1) return false;
                int removed = _profiles.RemoveAll(p => p.Id == id);
                if (removed <= 0) return false;
                string fallback = _profiles[0].Id;
                bool accDirty = false;
                foreach (var a in _accounts)
                {
                    if (a.ProfileId == id) { a.ProfileId = fallback; accDirty = true; }
                }
                JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "profiles.json"), _profiles);
                if (accDirty) SaveAccountsLocked();
                return true;
            }
        }

        public void SaveProxies(List<ProxyItem> list)
        {
            lock (_lock)
            {
                _proxies = list ?? new List<ProxyItem>();
                JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "proxies.json"), _proxies);
            }
        }

        public void SaveServers(List<ServerConfig> list)
        {
            lock (_lock)
            {
                _servers = (list != null && list.Count > 0) ? list : Defaults.OfficialServers();
                JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "servers.json"), _servers);
            }
        }

        public void SaveSettings(AppSettings st)
        {
            lock (_lock)
            {
                st.Normalize();
                _settings = st;
                JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "settings.json"), _settings);
            }
        }

        public void AppendLootHistory(LootHistoryEntry entry)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(entry.Id))
                    entry.Id = "lh_" + Guid.NewGuid().ToString("N").Substring(0, 10);
                _lootHistory.Insert(0, entry);
                if (_lootHistory.Count > 1000) _lootHistory.RemoveRange(1000, _lootHistory.Count - 1000);
                JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "loot_history.json"), _lootHistory);
            }
        }

        private static bool MigrateOfficialServersLocked(List<ServerConfig> list)
        {
            bool changed = false;
            var official = Defaults.OfficialServers();
            var byId = official.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var cur in list)
            {
                if (cur == null || string.IsNullOrEmpty(cur.Id)) continue;
                ServerConfig want;
                if (!byId.TryGetValue(cur.Id, out want)) continue;
                string h = (cur.Host ?? "").Trim().ToLowerInvariant();
                bool stale =
                    (string.Equals(cur.Id, "super1", StringComparison.OrdinalIgnoreCase) && (h == "super1.teamobi.com" || h == "" || cur.Port <= 0))
                    || (string.Equals(cur.Id, "super2", StringComparison.OrdinalIgnoreCase) && (h == "super2.teamobi.com" || h == "" || cur.Port <= 0))
                    || (string.Equals(cur.Id, "sv8", StringComparison.OrdinalIgnoreCase) && h == "dragon8.teamobi.com" && cur.Port == 14445)
                    || (string.Equals(cur.Id, "sv9", StringComparison.OrdinalIgnoreCase) && h == "dragon9.teamobi.com" && cur.Port == 14445)
                    || (string.Equals(cur.Id, "sv13", StringComparison.OrdinalIgnoreCase) && h == "dragon13.teamobi.com" && cur.Port == 14445)
                    || (string.Equals(cur.Id, "sv14", StringComparison.OrdinalIgnoreCase) && h == "dragon14.teamobi.com" && cur.Port == 14445);
                if (stale)
                {
                    cur.Host = want.Host;
                    cur.Port = want.Port;
                    if (string.IsNullOrWhiteSpace(cur.Name)) cur.Name = want.Name;
                    changed = true;
                }
            }

            foreach (var want in official)
            {
                if (!list.Any(s => string.Equals(s.Id, want.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(want);
                    changed = true;
                }
            }
            return changed;
        }

        private void SaveAccountsLocked()
        {
            JsonUtil.WriteFileAtomic(Path.Combine(DataDir, "accounts.json"), _accounts);
        }

        public void Dispose()
        {
            _vault.Dispose();
        }
    }
}
