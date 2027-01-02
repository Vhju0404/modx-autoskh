using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using ModX.AutoSkh.Engine;

namespace ModX.AutoSkh.Core
{
    public static class SelfTest
    {
        public static int Run(string realDataDirForReadOnlyVaultCheck)
        {
            try
            {
                // 1. BrandSig cross-language parity with Rust nro-swarm (`b77f1176ac54316b`)
                string sig = BrandSig.ComputeSessionSig("acc_test");
                if (sig != "b77f1176ac54316b")
                    throw new Exception("BrandSig mismatch: got " + sig + " expected b77f1176ac54316b");

                // 2. Win32 CNG AES-256-GCM roundtrip
                byte[] k = AesGcmWin32.GenerateRandomKey32();
                using (var gcm = new AesGcmWin32(k))
                {
                    string enc = gcm.EncryptString("MatKhauSieuBiMat@2026!");
                    string dec = gcm.DecryptString(enc);
                    if (dec != "MatKhauSieuBiMat@2026!") throw new Exception("AES-GCM roundtrip mismatch");
                }

                // 3. Read-only Go .vault.key + accounts.json compatibility verification (if dataDir exists)
                int decryptedRealAccs = 0;
                if (!string.IsNullOrEmpty(realDataDirForReadOnlyVaultCheck)
                    && File.Exists(Path.Combine(realDataDirForReadOnlyVaultCheck, ".vault.key"))
                    && File.Exists(Path.Combine(realDataDirForReadOnlyVaultCheck, "accounts.json")))
                {
                    byte[] realKey = File.ReadAllBytes(Path.Combine(realDataDirForReadOnlyVaultCheck, ".vault.key"));
                    var realAccs = JsonUtil.ReadFile<List<Account>>(Path.Combine(realDataDirForReadOnlyVaultCheck, "accounts.json"));
                    using (var gcm = new AesGcmWin32(realKey))
                    {
                        foreach (var a in realAccs ?? new List<Account>())
                        {
                            if (!string.IsNullOrEmpty(a.PasswordEnc))
                            {
                                string pt = gcm.DecryptString(a.PasswordEnc);
                                if (string.IsNullOrEmpty(pt)) throw new Exception("Empty decrypt for " + a.Username);
                                decryptedRealAccs++;
                            }
                        }
                    }
                }

                // 4. Temp DataStore CRUD + Vault persistence
                string tmpDir = Path.Combine(Path.GetTempPath(), "skh_cs_selftest_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    using (var ds = new DataStore(tmpDir))
                    {
                        if (ds.GetServers().Count < 17) throw new Exception("Expected >= 17 servers");
                        if (ds.GetProfiles().Count < 5) throw new Exception("Expected >= 5 profiles");
                        var saved = ds.SaveAccount(new Account { Username = "User1565010510", Password = "", ServerId = "super3" });
                        var saved2 = ds.SaveAccount(new Account { Username = "test@mail.com", Password = "p@ssword123", ServerId = "sv1" });
                        ds.LoadAll();
                        if (ds.GetAccount(saved.Id).Password != "") throw new Exception("Guest blank password failed");
                        if (ds.GetAccount(saved2.Id).Password != "p@ssword123") throw new Exception("Encrypted password reload failed");
                    }
                }
                finally { try { Directory.Delete(tmpDir, true); } catch { } }

                // 5. LootAnalyzer 14 SKH sets + 0-0-0-0-0 code
                var sampleRows = new List<AccountRowView>
                {
                    new AccountRowView
                    {
                        Account = new Account { Id = "a1", Username = "u1" },
                        ServerName = "Super 3",
                        Runtime = new AccountRuntime
                        {
                            Planet = "TĐ",
                            Loot = new List<LootItem>
                            {
                                new LootItem { TemplateId = 0, Name = "Áo vải", Type = 0, IsSKH = true, SetName = "Set Songoku", Stars = 0 },
                                new LootItem { TemplateId = 6, Name = "Quần vải", Type = 1, IsSKH = true, SetName = "Songoku", Stars = 0 },
                                new LootItem { TemplateId = 21, Name = "Găng", Type = 2, IsSKH = true, SetName = "Songoku", Stars = 0 },
                                new LootItem { TemplateId = 27, Name = "Giày", Type = 3, IsSKH = true, SetName = "Songoku", Stars = 0 },
                                new LootItem { TemplateId = 12, Name = "Rada", Type = 4, IsSKH = true, SetName = "Songoku", Stars = 0 },
                                new LootItem { TemplateId = 1, Name = "Áo 3s", Type = 0, IsSKH = false, Stars = 3 }
                            }
                        }
                    }
                };
                var report = LootAnalyzer.BuildReport(sampleRows);
                if (report.GlobalSets.Count != 14) throw new Exception("Expected 14 SKH sets");
                if (report.TotalCompleteSets != 1 || report.TotalSKH != 5 || report.TotalStars != 1)
                    throw new Exception("LootAnalyzer counts wrong");

                // 6. ProxyUtil parser (all formats including reversed user:pass:ip:port & socks5)
                ProxyItem px; bool exp; string perr;
                if (!ProxyUtil.TryParseLine("1.2.3.4:8080:usr:pwd", "http", out px, out exp, out perr) || px.Host != "1.2.3.4" || px.Port != 8080 || px.Username != "usr")
                    throw new Exception("Proxy parse ip:port:u:p failed");
                if (!ProxyUtil.TryParseLine("socks5://u:p@5.6.7.8:1080", "http", out px, out exp, out perr) || px.Type != "socks5" || !exp)
                    throw new Exception("Proxy parse socks5 URI failed");
                if (!ProxyUtil.TryParseLine("myuser:mypass:9.8.7.6:9090", "http", out px, out exp, out perr) || px.Host != "9.8.7.6" || px.Username != "myuser")
                    throw new Exception("Proxy parse reversed u:p:ip:port failed");

                // 7. UTC+7 schedule & midnight wrap
                if (!FleetManager.IsTimeInWindow(23 * 60 + 30, "16:30", "00:30")) throw new Exception("Midnight wrap 23:30 failed");
                if (!FleetManager.IsTimeInWindow(0 * 60 + 15, "16:30", "00:30")) throw new Exception("Midnight wrap 00:15 failed");
                if (FleetManager.IsTimeInWindow(2 * 60, "16:30", "00:30")) throw new Exception("Midnight wrap 02:00 false positive");

                // 8. CaptchaClient answer parser
                string ans, cerr;
                if (!CaptchaClient.ParseAnswer("true|AB12C", out ans, out cerr) || ans != "AB12C") throw new Exception("Captcha true| parse failed");
                if (!CaptchaClient.ParseAnswer("{\"ok\":true,\"captcha\":\"9X7K2\"}", out ans, out cerr) || ans != "9X7K2") throw new Exception("Captcha JSON parse failed");
                if (CaptchaClient.ParseAnswer("{\"ok\":false,\"error\":\"bad\"}", out ans, out cerr)) throw new Exception("Captcha ok:false must fail");

                // 9. SocketHub live loopback NDJSON roundtrip
                int testPort = 29468;
                var gotHello = new ManualResetEventSlim(false);
                using (var hub = new SocketHub(testPort))
                {
                    hub.ValidateHello = (id, u, pid, s) => BrandSig.VerifySessionSig(id, s);
                    hub.OnHello = (id, u, pid, s) => gotHello.Set();
                    hub.Start();
                    using (var cli = new TcpClient("127.0.0.1", testPort))
                    using (var sw = new StreamWriter(cli.GetStream(), JsonUtil.Utf8NoBom) { AutoFlush = true })
                    using (var sr = new StreamReader(cli.GetStream(), JsonUtil.Utf8NoBom))
                    {
                        sw.WriteLine(JsonUtil.SerializeDynamic(new Dictionary<string, object>
                        {
                            { "type", "hello" }, { "account_id", "acc_test" }, { "username", "u1" }, { "pid", 1234 }, { "sig", sig }
                        }));
                        if (!gotHello.Wait(2000)) throw new Exception("SocketHub hello timeout");
                        hub.SendTo("acc_test", "pause", null);
                        string rx = sr.ReadLine();
                        if (rx == null || !rx.Contains("\"pause\"")) throw new Exception("SocketHub outbound cmd failed");
                    }
                }

                // 10. MaintenanceGuard per-server isolation, countdown exit, manual-acc remember & -27 resume
                if (MaintenanceGuard.ShiftHhMmEarlier("00:02", 5) != "23:57")
                    throw new Exception("ShiftHhMmEarlier midnight wrap failed");
                int cdSecs; string cdTxt;
                if (!MaintenanceGuard.ParseCountdownPayload("240|Server sẽ bảo trì sau 4 phút", out cdSecs, out cdTxt) || cdSecs != 240)
                    throw new Exception("ParseCountdownPayload failed");
                var mg = new MaintenanceGuard();
                var mst = Defaults.DefaultSettings();
                bool logN; string pReason;
                if (!mg.OnCountdown("sv7", "Vũ trụ 7", "dragon7.teamobi.com", 14445, 240, "4p", mst, 10_000, out logN, out pReason))
                    throw new Exception("Countdown <= 5m must trigger proactive exit");
                mg.RememberAccountsForServer("sv7", new[] { new MaintResumeItem { AccountId = "acc_manual_1", Headless = false } });
                if (!mg.IsServerInMaintenance("sv7") || mg.IsServerInMaintenance("super3"))
                    throw new Exception("Per-server maintenance isolation broken (SV7 affected Super3)");
                mg.QueueAccount("acc_queued_2", "sv7", "Vũ trụ 7", "dragon7.teamobi.com", 14445, true);
                if (mg.QueuedAccountCount() != 2)
                    throw new Exception("MaintLoginOnMaint queue count mismatch");
                var tickProbe = mg.Tick(mst, 35_000, 600);
                if (tickProbe.ProbesToRun.Count != 1 || tickProbe.ProbesToRun[0].Host != "dragon7.teamobi.com")
                    throw new Exception("Expected -27 probe for SV7 after 25s");
                string resumeLog;
                var resumed = mg.OnProbeCompleted("sv7", true, out resumeLog);
                if (resumed.Count != 2 || mg.IsServerInMaintenance("sv7"))
                    throw new Exception("Expected 2 accounts auto-resumed on -27 OK");

                // 11. UpdaterClient SemVer + portal bootstrap parser
                if (UpdaterClient.CompareSemver("v2.7.1", "2.7.0") <= 0 || UpdaterClient.CompareSemver("v2.7.0", "v2.7.0-beta") <= 0)
                    throw new Exception("UpdaterClient SemVer compare failed");
                string utag, uurl;
                string sampleBoot = "{\"tools\":[{\"id\":\"auto-skh\",\"latestVersion\":\"v2.7.0\",\"latestAsset\":{\"downloadUrl\":\"/dl/auto-skh\"}}]}";
                if (!UpdaterClient.TryParsePortalBootstrap(sampleBoot, out utag, out uurl) || utag != "v2.7.0" || uurl != "https://antibug.online/dl/auto-skh")
                    throw new Exception("UpdaterClient bootstrap parse failed");

                // 12. Official Super 1/2/3 endpoints & legacy servers.json auto-migration
                string migDir = Path.Combine(Path.GetTempPath(), "skh_cs_mig_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Directory.CreateDirectory(migDir);
                    File.WriteAllText(Path.Combine(migDir, "servers.json"),
                        "[{\"id\":\"sv8\",\"name\":\"Vũ trụ 8\",\"host\":\"dragon8.teamobi.com\",\"port\":14445},"
                        + "{\"id\":\"sv9\",\"name\":\"Vũ trụ 9\",\"host\":\"dragon9.teamobi.com\",\"port\":14445},"
                        + "{\"id\":\"sv13\",\"name\":\"Vũ trụ 13\",\"host\":\"dragon13.teamobi.com\",\"port\":14445},"
                        + "{\"id\":\"sv14\",\"name\":\"Vũ trụ 14\",\"host\":\"dragon14.teamobi.com\",\"port\":14445},"
                        + "{\"id\":\"super1\",\"name\":\"Super 1\",\"host\":\"super1.teamobi.com\",\"port\":14445},"
                        + "{\"id\":\"super2\",\"name\":\"Super 2\",\"host\":\"super2.teamobi.com\",\"port\":14445}]",
                        JsonUtil.Utf8NoBom);
                    using (var mds = new DataStore(migDir))
                    {
                        var sp1 = mds.GetServer("super1");
                        var sp2 = mds.GetServer("super2");
                        var sp3 = mds.GetServer("super3");
                        var sv8 = mds.GetServer("sv8");
                        var sv14 = mds.GetServer("sv14");
                        if (sp1 == null || sp1.Host != "dragon11.teamobi.com" || sp1.Port != 14446)
                            throw new Exception("Super 1 migration failed: " + (sp1 != null ? sp1.Host + ":" + sp1.Port : "null"));
                        if (sp2 == null || sp2.Host != "dragonsuper.teamobi.com" || sp2.Port != 17001)
                            throw new Exception("Super 2 migration failed: " + (sp2 != null ? sp2.Host + ":" + sp2.Port : "null"));
                        if (sp3 == null || sp3.Host != "dragonsuper3.teamobi.com" || sp3.Port != 17001)
                            throw new Exception("Super 3 missing after migration");
                        if (sv8 == null || sv8.Host != "dragon10.teamobi.com" || sv8.Port != 14446)
                            throw new Exception("SV8 migration failed");
                        if (sv14 == null || sv14.Host != "dragon14.teamobi.com" || sv14.Port != 18001)
                            throw new Exception("SV14 migration failed");
                    }
                }
                finally { try { Directory.Delete(migDir, true); } catch { } }

                Console.WriteLine("CS_QLTK_SELFTEST: PASS sig=" + sig + " vault_decrypted=" + decryptedRealAccs + " sets=14 hub=OK maint=OK updater=OK servers=OK");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("CS_QLTK_SELFTEST: FAIL " + ex.Message);
                return 1;
            }
        }
    }
}
