using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Mod.Skh
{
    /// <summary>Tự kiểm tra sạch toàn bộ lõi Mod.Skh (--selftest): FNV-1a, 14 bộ SKH, lọc sao/bảo vệ đồ, GemGate, Loopback IPC.</summary>
    public static class SkhSelfTest
    {
        public static void Run(Action<string, bool> check)
        {
            // 1. FNV-1a 64-bit signature khớp Go layout_cache.go
            string s1 = SkhBridge.ComputeSessionSig("acc_1");
            string s2 = SkhBridge.ComputeSessionSig(" acc_1 ");
            check("SkhBridge FNV-1a 64-bit sig", s1.Length == 16 && s1 == s2 && SkhBridge.ComputeServerAck("acc_1").Length == 16);

            // 2. 14 bộ SKH chuẩn Option ID
            int[] ids = { 127, 128, 129, 130, 131, 132, 133, 134, 135, 233, 237, 241, 245, 254 };
            bool all14 = true;
            for (int i = 0; i < ids.Length; i++) if (string.IsNullOrEmpty(SkhLootFilter.SetNameFromOptionId(ids[i]))) all14 = false;
            check("SkhLootFilter nhan du 14 bo SKH NRitem0", all14 && SkhLootFilter.SetNameFromOptionId(129) == "Songoku" && SkhLootFilter.SetNameFromOptionId(254) == "Thần Hủy Diệt Champa");

            // 3. Bảo vệ tuyệt đối không bán đồ SKH & >= 3 sao & ID >= 555
            var filter = new SkhLootFilter();
            var prof = new SkhProfile { KeepAllSKH = true, MinKeepStars = 3, AutoSellTrash = true };
            var skhItem = MakeItem(0, 0, new[] { (129, 0, "Set Songoku") });
            var star3Item = MakeItem(1, 0, new[] { (107, 3, "3 sao") });
            var trashItem = MakeItem(2, 0, new[] { (47, 5, "Giáp 5") });
            var highItem = MakeItem(555, 0, new[] { (47, 500, "Thần linh") });
            check("SkhLootFilter chan ban SKH/3sao/ID>=555 va ban do rac thuong",
                filter.ShouldStore(skhItem, 0, prof) && !filter.ShouldSell(skhItem, 0, prof) &&
                filter.ShouldStore(star3Item, 1, prof) && !filter.ShouldSell(star3Item, 1, prof) &&
                !filter.ShouldStore(trashItem, 2, prof) && filter.ShouldSell(trashItem, 2, prof) &&
                !filter.ShouldSell(highItem, 3, prof));

            // 4. GemGate khóa ví Xanh/Tổng & tự mở khóa khi ngọc tăng
            var shop = new SkhShopAndTitle();
            bool affordLow = shop.CanAfford("tdlt", 10, 5, 5, 5, 1000, out _, out _);
            bool affordAfterGain = shop.CanAfford("tdlt", 10, 12, 5, 5, 2000, out _, out _);
            shop.LockInsufficient("ticket", 20, true, false, 10, 50, 5, 3000);
            bool greenLocked = !shop.CanAfford("ticket", 20, 10, 50, 5, 4000, out _, out _);
            bool greenUnlock = shop.CanAfford("ticket", 20, 30, 50, 5, 5000, out _, out _);
            check("SkhShopAndTitle GemGate khoa/mo theo vi Ngoc Xanh & Tong", !affordLow && affordAfterGain && greenLocked && greenUnlock);

            // 5. SkhProfile parse JSON Go QLTK
            var parsed = SkhProfile.FromJson("{\"id\":\"p1\",\"farm_mode\":\"private_ticket\",\"min_keep_stars\":4,\"auto_buy_lucky\":true,\"charm_ids\":[213,671]}");
            check("SkhProfile JSON parse khop Go FarmProfile",
                parsed.Id == "p1" && parsed.IsPrivateTicketMode && parsed.MinKeepStars == 4 && parsed.AutoBuyLuckyGrass && parsed.CharmIDs.Count == 2);

            // 6. Loopback TCP IPC handshake + inbound command
            TestBridgeLoopback(check);
        }

        private static Item MakeItem(short tid, sbyte type, (int id, int param, string name)[] opts)
        {
            var it = new Item { template = new ItemTemplate(tid, type, 0, "Test#" + tid, "", 0, 0, 0, 0, false), indexUI = 0 };
            it.itemOption = new ItemOption[opts.Length];
            for (int i = 0; i < opts.Length; i++)
            {
                it.itemOption[i] = new ItemOption { param = opts[i].param, optionTemplate = new ItemOptionTemplate { id = opts[i].id, name = opts[i].name, type = 0 } };
            }
            return it;
        }

        private static void TestBridgeLoopback(Action<string, bool> check)
        {
            var ln = new TcpListener(IPAddress.Loopback, 0);
            ln.Start();
            int port = ((IPEndPoint)ln.LocalEndpoint).Port;
            string seenHello = "";
            var bridge = new SkhBridge();
            try
            {
                var srv = new Thread(() =>
                {
                    try
                    {
                        using var cli = ln.AcceptTcpClient();
                        using var ns = cli.GetStream();
                        using var rd = new StreamReader(ns, Encoding.UTF8);
                        using var wr = new StreamWriter(ns, new UTF8Encoding(false)) { AutoFlush = true };
                        seenHello = rd.ReadLine() ?? "";
                        wr.WriteLine("{\"cmd\":\"pause\"}");
                        Thread.Sleep(250);
                    }
                    catch { }
                }) { IsBackground = true };
                srv.Start();
                bridge.Start(port, "acc_skh_1", "u_test");
                string gotCmd = "";
                for (int i = 0; i < 40 && string.IsNullOrEmpty(gotCmd); i++)
                {
                    bridge.PumpInbound(c => gotCmd = c.Cmd);
                    Thread.Sleep(30);
                }
                check("SkhBridge Loopback hello + sig + inbound cmd",
                    seenHello.Contains("\"type\":\"hello\"") && seenHello.Contains(SkhBridge.ComputeSessionSig("acc_skh_1")) && gotCmd == "pause");
            }
            finally
            {
                bridge.Stop();
                try { ln.Stop(); } catch { }
            }
        }
    }
}
