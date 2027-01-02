using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace ModX.AutoSkh.Core
{
    [DataContract]
    public class ServerConfig
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "host")] public string Host { get; set; }
        [DataMember(Name = "port")] public int Port { get; set; }
    }

    [DataContract]
    public class Account
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "tag")] public string Tag { get; set; }
        [DataMember(Name = "username")] public string Username { get; set; }
        [IgnoreDataMember] public string Password { get; set; }
        [DataMember(Name = "password_enc", EmitDefaultValue = false)] public string PasswordEnc { get; set; }
        [DataMember(Name = "server_id")] public string ServerId { get; set; }
        [DataMember(Name = "profile_id")] public string ProfileId { get; set; }
        [DataMember(Name = "map_id")] public int MapId { get; set; }
        [DataMember(Name = "zone_mode")] public string ZoneMode { get; set; }
        [DataMember(Name = "zone_id")] public int ZoneId { get; set; }
        [DataMember(Name = "coord_x")] public int CoordX { get; set; }
        [DataMember(Name = "coord_y")] public int CoordY { get; set; }
        [DataMember(Name = "proxy_id")] public string ProxyId { get; set; }
        [DataMember(Name = "custom_proxy", EmitDefaultValue = false)] public string CustomProxy { get; set; }
        [DataMember(Name = "title_name", EmitDefaultValue = false)] public string TitleName { get; set; }
        [DataMember(Name = "title_expiry_ms", EmitDefaultValue = false)] public long TitleExpiryMs { get; set; }
        [DataMember(Name = "done")] public bool Done { get; set; }
        [DataMember(Name = "done_reason")] public string DoneReason { get; set; }
        [DataMember(Name = "note")] public string Note { get; set; }
        [DataMember(Name = "created_at")] public long CreatedAt { get; set; }

        public Account()
        {
            Id = ""; Tag = ""; Username = ""; Password = ""; PasswordEnc = "";
            ServerId = "sv1"; ProfileId = "prof_tdlt"; MapId = -1; ZoneMode = "profile";
            ProxyId = "auto"; CustomProxy = ""; TitleName = ""; DoneReason = ""; Note = "";
        }

        public Account Clone()
        {
            return (Account)MemberwiseClone();
        }
    }

    [DataContract]
    public class FarmProfile
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "description")] public string Description { get; set; }
        [DataMember(Name = "farm_mode")] public string FarmMode { get; set; }

        [DataMember(Name = "default_map_td")] public int DefaultMapTD { get; set; }
        [DataMember(Name = "default_map_nm")] public int DefaultMapNM { get; set; }
        [DataMember(Name = "default_map_xd")] public int DefaultMapXD { get; set; }
        [DataMember(Name = "zone_strategy")] public string ZoneStrategy { get; set; }
        [DataMember(Name = "fixed_zone_id")] public int FixedZoneId { get; set; }
        [DataMember(Name = "max_players_zone")] public int MaxPlayersInZone { get; set; }
        [DataMember(Name = "no_exp_switch_sec")] public int NoExpSwitchSec { get; set; }
        [DataMember(Name = "no_exp_restart_sec")] public int NoExpRestartSec { get; set; }

        [DataMember(Name = "auto_buy_tdlt")] public bool AutoBuyTDLT { get; set; }
        [DataMember(Name = "tdlt_item_id")] public int TDLTItemId { get; set; }
        [DataMember(Name = "tdlt_min_minutes")] public int TDLTMinMinutes { get; set; }
        [DataMember(Name = "auto_buy_lucky")] public bool AutoBuyLuckyGrass { get; set; }
        [DataMember(Name = "lucky_grass_qty")] public int LuckyGrassQty { get; set; }
        [DataMember(Name = "auto_buy_ticket")] public bool AutoBuyPrivateTicket { get; set; }
        [DataMember(Name = "auto_buy_goldbar")] public bool AutoBuyGoldBar { get; set; }
        [DataMember(Name = "auto_get_title")] public bool AutoGetTitle { get; set; }
        [DataMember(Name = "pet_wiggle")] public bool PetWiggle { get; set; }
        [DataMember(Name = "min_gem_keep")] public int MinGemKeep { get; set; }
        [DataMember(Name = "auto_buy_charm")] public bool AutoBuyCharm { get; set; }
        [DataMember(Name = "charm_duration")] public string CharmDuration { get; set; }
        [DataMember(Name = "charm_ids")] public List<int> CharmIds { get; set; }
        [DataMember(Name = "auto_bean_hp")] public int AutoBeanHP { get; set; }
        [DataMember(Name = "auto_bean_mp")] public int AutoBeanMP { get; set; }
        [DataMember(Name = "auto_purple_grape")] public int AutoPurpleGrape { get; set; }
        [DataMember(Name = "auto_ask_clan_bean")] public bool AutoAskClanBean { get; set; }
        [DataMember(Name = "auto_up_potential")] public bool AutoUpPotential { get; set; }
        [DataMember(Name = "target_hp")] public int TargetHP { get; set; }
        [DataMember(Name = "target_ki")] public int TargetKI { get; set; }
        [DataMember(Name = "target_sd")] public int TargetSD { get; set; }

        [DataMember(Name = "keep_all_skh")] public bool KeepAllSKH { get; set; }
        [DataMember(Name = "keep_skh_sets")] public List<string> KeepSKHSets { get; set; }
        [DataMember(Name = "min_keep_stars")] public int MinKeepStars { get; set; }
        [DataMember(Name = "auto_store_house")] public bool AutoStoreHouse { get; set; }
        [DataMember(Name = "on_box_full")] public string OnBoxFull { get; set; }
        [DataMember(Name = "auto_sell_trash")] public bool AutoSellTrash { get; set; }
        [DataMember(Name = "pick_all")] public bool PickAll { get; set; }
        [DataMember(Name = "pick_item_ids")] public List<int> PickItemIds { get; set; }
        [DataMember(Name = "sell_item_ids")] public List<int> SellItemIds { get; set; }
        [DataMember(Name = "drop_item_ids")] public List<int> DropItemIds { get; set; }

        [DataMember(Name = "game_speed")] public double GameSpeed { get; set; }
        [DataMember(Name = "char_speed")] public int CharSpeed { get; set; }
        [DataMember(Name = "target_fps")] public int TargetFPS { get; set; }
        [DataMember(Name = "black_screen_vps")] public bool BlackScreenVPS { get; set; }
        [DataMember(Name = "show_mob_graphics")] public bool ShowMobGraphics { get; set; }
        [DataMember(Name = "show_char_graphics")] public bool ShowCharGraphics { get; set; }
        [DataMember(Name = "fast_attack_no_anim")] public bool FastAttackNoAnim { get; set; }
        [DataMember(Name = "attack_pace_mode")] public string AttackPaceMode { get; set; }
        [DataMember(Name = "attack_skill_mode")] public string AttackSkillMode { get; set; }
        [DataMember(Name = "attack_skill_slots")] public List<int> AttackSkillSlots { get; set; }
        [DataMember(Name = "tele_to_mob_tdlt")] public bool TeleToMobTDLT { get; set; }
        [DataMember(Name = "freeze_mobs")] public bool FreezeMobs { get; set; }
        [DataMember(Name = "horizontal_inventory")] public bool HorizontalInventory { get; set; }
        [DataMember(Name = "headless_mode")] public bool HeadlessMode { get; set; }

        public FarmProfile()
        {
            Normalize();
        }

        public void Normalize()
        {
            if (string.IsNullOrEmpty(FarmMode)) FarmMode = "sp_tdlt";
            if (string.IsNullOrEmpty(ZoneStrategy)) ZoneStrategy = "empty";
            if (string.IsNullOrEmpty(CharmDuration)) CharmDuration = "1h";
            if (string.IsNullOrEmpty(OnBoxFull)) OnBoxFull = "keep_farming";
            if (string.IsNullOrEmpty(AttackPaceMode)) AttackPaceMode = "auto";
            if (string.IsNullOrEmpty(AttackSkillMode)) AttackSkillMode = "punch_only";
            if (TDLTItemId <= 0) TDLTItemId = 521;
            if (GameSpeed < 1.0 || GameSpeed > 3.0) GameSpeed = 1.0;
            if (CharSpeed < 4 || CharSpeed > 15) CharSpeed = 6;
            if (TargetFPS < 8 || TargetFPS > 60) TargetFPS = 15;
            if (CharmIds == null) CharmIds = new List<int>();
            if (KeepSKHSets == null) KeepSKHSets = new List<string>();
            if (PickItemIds == null) PickItemIds = new List<int>();
            if (SellItemIds == null) SellItemIds = new List<int>();
            if (DropItemIds == null) DropItemIds = new List<int>();
            if (AttackSkillSlots == null) AttackSkillSlots = new List<int> { 1 };
        }

        public FarmProfile Clone()
        {
            var c = (FarmProfile)MemberwiseClone();
            c.CharmIds = CharmIds != null ? new List<int>(CharmIds) : new List<int>();
            c.KeepSKHSets = KeepSKHSets != null ? new List<string>(KeepSKHSets) : new List<string>();
            c.PickItemIds = PickItemIds != null ? new List<int>(PickItemIds) : new List<int>();
            c.SellItemIds = SellItemIds != null ? new List<int>(SellItemIds) : new List<int>();
            c.DropItemIds = DropItemIds != null ? new List<int>(DropItemIds) : new List<int>();
            c.AttackSkillSlots = AttackSkillSlots != null ? new List<int>(AttackSkillSlots) : new List<int> { 1 };
            return c;
        }
    }

    [DataContract]
    public class ProxyItem
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "raw")] public string Raw { get; set; }
        [DataMember(Name = "type")] public string Type { get; set; }
        [DataMember(Name = "host")] public string Host { get; set; }
        [DataMember(Name = "port")] public int Port { get; set; }
        [DataMember(Name = "username")] public string Username { get; set; }
        [DataMember(Name = "password")] public string Password { get; set; }
        [DataMember(Name = "status")] public string Status { get; set; }
        [DataMember(Name = "ping_ms")] public long PingMs { get; set; }
        [DataMember(Name = "last_check_at")] public long LastCheckAt { get; set; }

        public ProxyItem()
        {
            Id = ""; Raw = ""; Type = "http"; Host = ""; Username = ""; Password = ""; Status = "unknown";
        }
    }

    [DataContract]
    public class LootItem
    {
        [DataMember(Name = "template_id")] public int TemplateId { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "type")] public int Type { get; set; }
        [DataMember(Name = "slot")] public string Slot { get; set; }
        [DataMember(Name = "is_skh")] public bool IsSKH { get; set; }
        [DataMember(Name = "set_name")] public string SetName { get; set; }
        [DataMember(Name = "stars")] public int Stars { get; set; }
        [DataMember(Name = "location")] public string Location { get; set; }
        [DataMember(Name = "options", EmitDefaultValue = false)] public List<string> Options { get; set; }

        public LootItem() { Name = ""; Slot = ""; SetName = ""; Location = "bag"; }
    }

    [DataContract]
    public class LootHistoryEntry
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "account_id")] public string AccountId { get; set; }
        [DataMember(Name = "username")] public string Username { get; set; }
        [DataMember(Name = "server_name")] public string ServerName { get; set; }
        [DataMember(Name = "item")] public LootItem Item { get; set; }
        [DataMember(Name = "found_at")] public long FoundAt { get; set; }
    }

    [DataContract]
    public class TimeWindow
    {
        [DataMember(Name = "start")] public string Start { get; set; }
        [DataMember(Name = "end")] public string End { get; set; }
        public TimeWindow() { Start = "04:30"; End = "12:30"; }
        public TimeWindow(string start, string end) { Start = start; End = end; }
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember(Name = "socket_port")] public int SocketPort { get; set; }
        [DataMember(Name = "ui_port")] public int UIPort { get; set; }
        [DataMember(Name = "game_exe_path")] public string GameExePath { get; set; }
        [DataMember(Name = "max_tabs")] public int MaxTabs { get; set; }
        [DataMember(Name = "window_width")] public int WindowWidth { get; set; }
        [DataMember(Name = "window_height")] public int WindowHeight { get; set; }
        [DataMember(Name = "auto_arrange_grid")] public bool AutoArrangeGrid { get; set; }
        [DataMember(Name = "login_delay_min_ms")] public int LoginDelayMinMs { get; set; }
        [DataMember(Name = "login_delay_max_ms")] public int LoginDelayMaxMs { get; set; }
        [DataMember(Name = "max_acc_per_proxy")] public int MaxAccPerProxy { get; set; }
        [DataMember(Name = "auto_rotate_proxy")] public bool AutoRotateProxy { get; set; }
        [DataMember(Name = "startup_timeout_sec")] public int StartupTimeoutSec { get; set; }
        [DataMember(Name = "max_restarts_10min")] public int MaxRestarts10Min { get; set; }
        [DataMember(Name = "max_tab_ram_mb")] public int MaxTabRamMB { get; set; }

        [DataMember(Name = "schedule_enabled")] public bool ScheduleEnabled { get; set; }
        [DataMember(Name = "schedule_windows")] public List<TimeWindow> ScheduleWindows { get; set; }

        [DataMember(Name = "maintenance_enabled")] public bool MaintenanceEnabled { get; set; }
        [DataMember(Name = "maintenance_start")] public string MaintenanceStart { get; set; }
        [DataMember(Name = "maintenance_end")] public string MaintenanceEnd { get; set; }
        [DataMember(Name = "maint_smart_ver")] public int MaintSmartVer { get; set; }
        [DataMember(Name = "maint_smart_enabled")] public bool MaintSmartEnabled { get; set; }
        [DataMember(Name = "maint_exit_before_min")] public int MaintExitBeforeMin { get; set; }
        [DataMember(Name = "maint_relogin_after_min")] public int MaintReloginAfterMin { get; set; }
        [DataMember(Name = "maint_auto_probe_relogin")] public bool MaintAutoProbeRelogin { get; set; }
        [DataMember(Name = "maint_login_on_maint")] public bool MaintLoginOnMaint { get; set; }
        [DataMember(Name = "maint_notify_telegram")] public bool MaintNotifyTelegram { get; set; }

        [DataMember(Name = "telegram_enabled")] public bool TelegramEnabled { get; set; }
        [DataMember(Name = "telegram_bot_token")] public string TelegramBotToken { get; set; }
        [DataMember(Name = "telegram_chat_id")] public string TelegramChatId { get; set; }
        [DataMember(Name = "notify_on_skh")] public bool NotifyOnSKH { get; set; }
        [DataMember(Name = "notify_on_full_set")] public bool NotifyOnFullSet { get; set; }
        [DataMember(Name = "notify_on_box_full")] public bool NotifyOnBoxFull { get; set; }
        [DataMember(Name = "notify_on_low_gem")] public bool NotifyOnLowGem { get; set; }
        [DataMember(Name = "notify_on_proxy_die")] public bool NotifyOnProxyDie { get; set; }
        [DataMember(Name = "privacy_mode")] public bool PrivacyMode { get; set; }

        [DataMember(Name = "captcha_auto_solve")] public bool CaptchaAutoSolve { get; set; }
        [DataMember(Name = "captcha_url")] public string CaptchaUrl { get; set; }
        [DataMember(Name = "captcha_api_key")] public string CaptchaApiKey { get; set; }

        public void Normalize()
        {
            if (SocketPort <= 0 || SocketPort > 65535) SocketPort = 20268;
            if (UIPort <= 0 || UIPort > 65535) UIPort = 20269;
            if (string.IsNullOrWhiteSpace(GameExePath)) GameExePath = @"game\nro-client.exe";
            if (MaxTabs <= 0) MaxTabs = 5;
            if (WindowWidth < 240) WindowWidth = 380;
            if (WindowHeight < 160) WindowHeight = 240;
            if (LoginDelayMinMs < 500) LoginDelayMinMs = 2000;
            if (LoginDelayMaxMs < LoginDelayMinMs) LoginDelayMaxMs = LoginDelayMinMs + 1500;
            if (MaxAccPerProxy <= 0) MaxAccPerProxy = 2;
            if (StartupTimeoutSec < 15) StartupTimeoutSec = 45;
            if (MaxRestarts10Min <= 0) MaxRestarts10Min = 5;
            if (string.IsNullOrWhiteSpace(MaintenanceStart)) MaintenanceStart = "03:30";
            if (string.IsNullOrWhiteSpace(MaintenanceEnd)) MaintenanceEnd = "04:00";
            if (MaintSmartVer < 1)
            {
                MaintSmartVer = 1;
                MaintSmartEnabled = true;
                MaintExitBeforeMin = 5;
                MaintReloginAfterMin = 35;
                MaintAutoProbeRelogin = true;
                MaintLoginOnMaint = true;
                MaintNotifyTelegram = true;
            }
            if (MaintExitBeforeMin < 1 || MaintExitBeforeMin > 30) MaintExitBeforeMin = 5;
            if (MaintReloginAfterMin < 5 || MaintReloginAfterMin > 180) MaintReloginAfterMin = 35;
            if (ScheduleWindows == null) ScheduleWindows = Defaults.DefaultScheduleWindows();
            if (TelegramBotToken == null) TelegramBotToken = "";
            if (TelegramChatId == null) TelegramChatId = "";
            if (CaptchaUrl == null) CaptchaUrl = "";
            if (CaptchaApiKey == null) CaptchaApiKey = "";
        }
    }

    public class AccountRuntime
    {
        public string AccountId = "";
        public bool Running;
        public bool Connected;
        public bool Paused;
        public int Pid;
        public IntPtr Hwnd = IntPtr.Zero;
        public string CharName = "";
        public string Planet = "";
        public int Gender;
        public int MapId = -1;
        public string MapName = "";
        public int ZoneId = -1;
        public int ZonePlayers;
        public int ZoneMax = 15;
        public int CX;
        public int CY;
        public bool InPrivateMap;
        public string TicketRemain = "";
        public int LastExpSec = -1;
        public int HitsPerMin;
        public long TotalHits;
        public string TargetMob = "";
        public string ActiveSkill = "";
        public long HP;
        public long HPMax;
        public long MP;
        public long MPMax;
        public long Power;
        public long Gold;
        public int Gem;
        public int GemLock;
        public int TDLTMinutes;
        public bool HasTDLTActive;
        public bool HasLuckyGrass;
        public bool IsNewMember;
        public string MamRemain = "";
        public int LuckPercent;
        public string LuckDetail = "";
        public string TitleName = "";
        public string TitleRemain = "";
        public long TitleExpiryMs;
        public int BagUsed;
        public int BagMax;
        public int BoxUsed;
        public int BoxMax;
        public string FsmState = "IDLE";
        public string StatusText = "";
        public string ActiveProxy = "";
        public bool BlackScreen;
        public bool Headless;
        public List<LootItem> Loot = new List<LootItem>();
        public int SKHCount;
        public int StarCount;
        public long StartedAt;
        public long LastHeartbeat;
        public int RestartCount;
        public int RamMB;
        public string LastError = "";
        public List<string> RecentEvents = new List<string>();
        public long HighRamSinceMs;
        public long LastTrimMs;
        public bool DesiredRun;
        public bool Launching;
        public long SessionGen;
    }

    public class AccountRowView
    {
        public Account Account;
        public AccountRuntime Runtime;
        public string ServerName;
        public string ProfileName;
        public string ProxyLabel;
        public string ProxyStatus;
    }

    public class LogEntry
    {
        public string Time;
        public string Level;
        public string Account;
        public string Message;
        public long Timestamp;
    }

    public class MapPreset
    {
        public int Id;
        public string Name;
        public string Planet;
        public MapPreset(int id, string name, string planet) { Id = id; Name = name; Planet = planet; }
        public override string ToString() { return Name; }
    }

    public static class TimeUtil
    {
        public static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static DateTime NowVietnam()
        {
            return DateTime.UtcNow.AddHours(7);
        }

        public static string FormatShort(long n)
        {
            double abs = Math.Abs((double)n);
            string sign = n < 0 ? "-" : "";
            if (abs >= 1e9) return sign + (abs / 1e9).ToString("0.00") + "B";
            if (abs >= 1e6) return sign + (abs / 1e6).ToString("0.00") + "M";
            if (abs >= 1e3) return sign + (abs / 1e3).ToString("0.0") + "K";
            return n.ToString();
        }
    }
}
