using System.Collections.Generic;

namespace ModX.AutoSkh.Core
{
    public static class Defaults
    {
        public static List<ServerConfig> OfficialServers()
        {
            return new List<ServerConfig>
            {
                new ServerConfig { Id = "sv1", Name = "Vũ trụ 1", Host = "dragon1.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv2", Name = "Vũ trụ 2", Host = "dragon2.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv3", Name = "Vũ trụ 3", Host = "dragon3.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv4", Name = "Vũ trụ 4", Host = "dragon4.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv5", Name = "Vũ trụ 5", Host = "dragon5.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv6", Name = "Vũ trụ 6", Host = "dragon6.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv7", Name = "Vũ trụ 7", Host = "dragon7.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv8", Name = "Vũ trụ 8", Host = "dragon10.teamobi.com", Port = 14446 },
                new ServerConfig { Id = "sv9", Name = "Vũ trụ 9", Host = "dragon10.teamobi.com", Port = 14447 },
                new ServerConfig { Id = "sv10", Name = "Vũ trụ 10", Host = "dragon10.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv11", Name = "Vũ trụ 11", Host = "dragon11.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv12", Name = "Vũ trụ 12", Host = "dragon12.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "sv13", Name = "Vũ trụ 13", Host = "dragon13.teamobi.com", Port = 14446 },
                new ServerConfig { Id = "sv14", Name = "Vũ trụ 14", Host = "dragon14.teamobi.com", Port = 18001 },
                new ServerConfig { Id = "sv15", Name = "Vũ trụ 15", Host = "dragon15.teamobi.com", Port = 14445 },
                new ServerConfig { Id = "super1", Name = "Super 1", Host = "dragon11.teamobi.com", Port = 14446 },
                new ServerConfig { Id = "super2", Name = "Super 2", Host = "dragonsuper.teamobi.com", Port = 17001 },
                new ServerConfig { Id = "super3", Name = "Super 3", Host = "dragonsuper3.teamobi.com", Port = 17001 }
            };
        }

        public static List<string> AllSkhSetNames()
        {
            return new List<string>
            {
                "Songoku", "Kirin", "Thiên Xin Hăng", "Thần Vũ Trụ Kaio",
                "Ốc Tiêu", "Pikkoro Daimao", "Picolo", "Nail Chiến Binh Namếc",
                "Kakarot", "Cadic M", "Cadic", "Nappa",
                "Gohan", "Thần Hủy Diệt Champa"
            };
        }

        public static List<FarmProfile> DefaultFarmProfiles()
        {
            var p1 = new FarmProfile
            {
                Id = "prof_tdlt", Name = "TDLT — Up SKH Chuẩn",
                Description = "Sư phụ dùng TDLT + Cỏ 4 lá, tự cất mọi SKH & đồ >= 3 sao, full túi bán rác, đổi khu vắng chống KS.",
                FarmMode = "sp_tdlt", DefaultMapTD = 1, DefaultMapNM = 8, DefaultMapXD = 15,
                ZoneStrategy = "empty", MaxPlayersInZone = 3, NoExpSwitchSec = 35, NoExpRestartSec = 95,
                AutoBuyTDLT = true, TDLTItemId = 521, TDLTMinMinutes = 20, AutoBuyLuckyGrass = true, LuckyGrassQty = 1,
                AutoBuyGoldBar = true, MinGemKeep = 5, CharmDuration = "1h",
                AutoBeanHP = 25, AutoBeanMP = 20, AutoPurpleGrape = 10, AutoAskClanBean = true,
                KeepAllSKH = true, KeepSKHSets = AllSkhSetNames(), MinKeepStars = 3,
                AutoStoreHouse = true, OnBoxFull = "keep_farming", AutoSellTrash = true,
                PickItemIds = new List<int> { 77, 861 }, GameSpeed = 1.0, CharSpeed = 6, TargetFPS = 15,
                ShowMobGraphics = true, ShowCharGraphics = true, FastAttackNoAnim = true,
                AttackPaceMode = "auto", AttackSkillMode = "punch_only", AttackSkillSlots = new List<int> { 1 }, FreezeMobs = true
            };
            var p2 = p1.Clone();
            p2.Id = "prof_free"; p2.Name = "Sư Phụ Đánh Thường (Free Ngọc)";
            p2.Description = "Không tốn ngọc mua TDLT/Cỏ, tự đánh quái nhặt đồ SKH + >= 3 sao.";
            p2.FarmMode = "sp_normal"; p2.DefaultMapTD = 0; p2.DefaultMapNM = 7; p2.DefaultMapXD = 14;
            p2.MaxPlayersInZone = 4; p2.NoExpSwitchSec = 40; p2.NoExpRestartSec = 100;
            p2.AutoBuyTDLT = false; p2.TDLTMinMinutes = 0; p2.AutoBuyLuckyGrass = false; p2.AutoBuyGoldBar = false; p2.MinGemKeep = 0; p2.TargetFPS = 13;

            var p3 = p2.Clone();
            p3.Id = "prof_pet"; p3.Name = "Up Đệ Tử Săn SKH";
            p3.Description = "Bật đệ bảo vệ, tự gọi đánh khi đệ lười, đứng tọa độ cố định, ăn đậu cho đệ.";
            p3.FarmMode = "up_pet"; p3.DefaultMapTD = 1; p3.DefaultMapNM = 8; p3.DefaultMapXD = 15;
            p3.MaxPlayersInZone = 2; p3.NoExpSwitchSec = 45; p3.NoExpRestartSec = 120;
            p3.PetWiggle = true; p3.AutoBeanHP = 30; p3.AutoBeanMP = 25; p3.FastAttackNoAnim = false; p3.FreezeMobs = false; p3.TargetFPS = 15;

            var p4 = p1.Clone();
            p4.Id = "prof_ticket"; p4.Name = "Map Riêng (Vé 1823/1825)";
            p4.Description = "Tự mua vé 1823 (nếu còn mầm) & vào map riêng farm SKH không sợ KS, dư vàng mua thỏi 457.";
            p4.FarmMode = "private_ticket"; p4.DefaultMapTD = 3; p4.DefaultMapNM = 11; p4.DefaultMapXD = 17;
            p4.MaxPlayersInZone = 15; p4.NoExpSwitchSec = 0; p4.NoExpRestartSec = 100; p4.AutoBuyPrivateTicket = true;

            var p5 = p1.Clone();
            p5.Id = "prof_vps_lite"; p5.Name = "VPS 1-1 / 1-2 Siêu Nhẹ";
            p5.Description = "Tối ưu cho VPS Win 2012 R2 (1 Core / 1-2GB RAM): Treo ngầm Headless 0 cửa sổ, siêu nhẹ RAM/CPU.";
            p5.TargetFPS = 10; p5.BlackScreenVPS = true; p5.ShowMobGraphics = false; p5.ShowCharGraphics = false; p5.HeadlessMode = true;

            return new List<FarmProfile> { p1, p2, p3, p4, p5 };
        }

        public static List<TimeWindow> DefaultScheduleWindows()
        {
            return new List<TimeWindow> { new TimeWindow("04:30", "12:30"), new TimeWindow("16:30", "00:30") };
        }

        public static AppSettings DefaultSettings()
        {
            return new AppSettings
            {
                SocketPort = 20268, UIPort = 20269, GameExePath = @"game\nro-client.exe",
                MaxTabs = 5, WindowWidth = 380, WindowHeight = 240, AutoArrangeGrid = true,
                LoginDelayMinMs = 2000, LoginDelayMaxMs = 4000, MaxAccPerProxy = 2, AutoRotateProxy = true,
                StartupTimeoutSec = 45, MaxRestarts10Min = 5, MaxTabRamMB = 380,
                ScheduleEnabled = false, ScheduleWindows = DefaultScheduleWindows(),
                MaintenanceEnabled = false, MaintenanceStart = "03:30", MaintenanceEnd = "04:00",
                MaintSmartVer = 1, MaintSmartEnabled = true, MaintExitBeforeMin = 5,
                MaintReloginAfterMin = 35, MaintAutoProbeRelogin = true,
                MaintLoginOnMaint = true, MaintNotifyTelegram = true,
                TelegramEnabled = false, TelegramBotToken = "", TelegramChatId = "",
                NotifyOnSKH = true, NotifyOnFullSet = true, NotifyOnBoxFull = true, NotifyOnLowGem = true, NotifyOnProxyDie = true,
                PrivacyMode = false, CaptchaAutoSolve = true, CaptchaUrl = "", CaptchaApiKey = ""
            };
        }

        public static List<MapPreset> PresetSKHMaps()
        {
            return new List<MapPreset>
            {
                new MapPreset(-1, "Tự động theo Profile & Hành tinh", "ALL"),
                new MapPreset(0, "0 — Làng Aru (Trái Đất)", "TĐ"),
                new MapPreset(1, "1 — Đồi hoa cúc (Trái Đất)", "TĐ"),
                new MapPreset(2, "2 — Thung lũng tre (Trái Đất)", "TĐ"),
                new MapPreset(3, "3 — Rừng nấm (Trái Đất)", "TĐ"),
                new MapPreset(4, "4 — Rừng xương (Trái Đất)", "TĐ"),
                new MapPreset(7, "7 — Làng Mori (Namek)", "NM"),
                new MapPreset(8, "8 — Đồi nấm tím (Namek)", "NM"),
                new MapPreset(9, "9 — Thị trấn Moori (Namek)", "NM"),
                new MapPreset(11, "11 — Thung lũng Maima (Namek)", "NM"),
                new MapPreset(12, "12 — Vực Maima (Namek)", "NM"),
                new MapPreset(14, "14 — Làng Kakarot (Xayda)", "XD"),
                new MapPreset(15, "15 — Đồi hoang (Xayda)", "XD"),
                new MapPreset(16, "16 — Làng Plant (Xayda)", "XD"),
                new MapPreset(17, "17 — Rừng nguyên sinh (Xayda)", "XD"),
                new MapPreset(18, "18 — Rừng thông Xayda (Xayda)", "XD")
            };
        }
    }
}
