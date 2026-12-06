using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Mod.Skh
{
    /// <summary>Cấu hình FarmProfile đồng bộ 1:1 với Go QLTK Auto SKH (không dùng LitJson/reflection).</summary>
    public sealed class SkhProfile
    {
        public string Id = "default";
        public string Name = "Mặc định";
        public string FarmMode = "sp_tdlt"; // sp_tdlt | sp_normal | up_pet | private_ticket

        public int DefaultMapTD = 1;
        public int DefaultMapNM = 8;
        public int DefaultMapXD = 15;
        public string ZoneStrategy = "empty"; // empty | fixed
        public int FixedZoneID = 0;
        public int MaxPlayersInZone = 3;
        public int NoExpSwitchSec = 35;
        public int NoExpRestartSec = 95;

        public bool AutoBuyTDLT = true;
        public int TDLTItemID = 521;
        public int TDLTMinMinutes = 20;
        public bool AutoBuyLuckyGrass = false;
        public int LuckyGrassQty = 1;
        public bool AutoBuyPrivateTicket = false;
        public bool AutoBuyGoldBar = true;
        public bool AutoGetTitle = false;
        public bool PetWiggle = false;
        public int MinGemKeep = 5;
        public bool AutoBuyCharm = false;
        public string CharmDuration = "1h"; // 1h | 8h | 1m
        public List<int> CharmIDs = new List<int>();
        public int AutoBeanHP = 25;
        public int AutoBeanMP = 20;
        public int AutoPurpleGrape = 10;
        public bool AutoAskClanBean = true;
        public bool AutoUpPotential = false;
        public int TargetHP = 0;
        public int TargetKI = 0;
        public int TargetSD = 0;

        public bool KeepAllSKH = true;
        public List<string> KeepSKHSets = new List<string>();
        public int MinKeepStars = 3;
        public bool AutoStoreHouse = true;
        public string OnBoxFull = "keep_farming"; // keep_farming | mark_done_rotate | stop_at_home
        public bool AutoSellTrash = true;
        public bool PickAll = false;
        public List<int> PickItemIDs = new List<int> { 77, 861 };
        public List<int> SellItemIDs = new List<int>();
        public List<int> DropItemIDs = new List<int>();

        public double GameSpeed = 1.0;
        public int CharSpeed = 6;
        public int TargetFPS = 15;
        public bool BlackScreenVPS = false;
        public bool ShowMobGraphics = true;
        public bool ShowCharGraphics = true;
        public bool FastAttackNoAnim = true;
        public string AttackSkillMode = "punch_only"; // punch_only | melee_only | auto_all | slots
        public List<int> AttackSkillSlots = new List<int> { 1 };
        public bool TeleToMobTDLT = false;
        public bool FreezeMobs = true;
        public bool HorizontalInventory = false;
        public bool HeadlessMode = false;

        public bool IsTDLTMode => FarmMode == "sp_tdlt" || FarmMode == "private_ticket";
        public bool IsPetMode => FarmMode == "up_pet";
        public bool IsPrivateTicketMode => FarmMode == "private_ticket";

        public static SkhProfile LoadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return new SkhProfile();
            try
            {
                return FromJson(File.ReadAllText(path));
            }
            catch
            {
                return new SkhProfile();
            }
        }

        public static SkhProfile FromJson(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return new SkhProfile();
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                return FromElement(doc.RootElement);
            }
            catch
            {
                return new SkhProfile();
            }
        }

        public static SkhProfile FromElement(JsonElement e)
        {
            var p = new SkhProfile();
            if (e.ValueKind != JsonValueKind.Object) return p;

            p.Id = Str(e, "id", p.Id);
            p.Name = Str(e, "name", p.Name);
            p.FarmMode = Str(e, "farm_mode", p.FarmMode);

            p.DefaultMapTD = Int(e, "default_map_td", p.DefaultMapTD);
            p.DefaultMapNM = Int(e, "default_map_nm", p.DefaultMapNM);
            p.DefaultMapXD = Int(e, "default_map_xd", p.DefaultMapXD);
            p.ZoneStrategy = Str(e, "zone_strategy", p.ZoneStrategy);
            p.FixedZoneID = Int(e, "fixed_zone_id", p.FixedZoneID);
            p.MaxPlayersInZone = Int(e, "max_players_zone", p.MaxPlayersInZone);
            p.NoExpSwitchSec = Int(e, "no_exp_switch_sec", p.NoExpSwitchSec);
            p.NoExpRestartSec = Int(e, "no_exp_restart_sec", p.NoExpRestartSec);

            p.AutoBuyTDLT = Bool(e, "auto_buy_tdlt", p.AutoBuyTDLT);
            p.TDLTItemID = Int(e, "tdlt_item_id", p.TDLTItemID);
            p.TDLTMinMinutes = Int(e, "tdlt_min_minutes", p.TDLTMinMinutes);
            p.AutoBuyLuckyGrass = Bool(e, "auto_buy_lucky", p.AutoBuyLuckyGrass);
            p.LuckyGrassQty = Int(e, "lucky_grass_qty", p.LuckyGrassQty);
            p.AutoBuyPrivateTicket = Bool(e, "auto_buy_ticket", p.AutoBuyPrivateTicket);
            p.AutoBuyGoldBar = Bool(e, "auto_buy_goldbar", p.AutoBuyGoldBar);
            p.AutoGetTitle = Bool(e, "auto_get_title", p.AutoGetTitle);
            p.PetWiggle = Bool(e, "pet_wiggle", p.PetWiggle);
            p.MinGemKeep = Int(e, "min_gem_keep", p.MinGemKeep);
            p.AutoBuyCharm = Bool(e, "auto_buy_charm", p.AutoBuyCharm);
            p.CharmDuration = Str(e, "charm_duration", p.CharmDuration);
            p.CharmIDs = IntList(e, "charm_ids");
            p.AutoBeanHP = Int(e, "auto_bean_hp", p.AutoBeanHP);
            p.AutoBeanMP = Int(e, "auto_bean_mp", p.AutoBeanMP);
            p.AutoPurpleGrape = Int(e, "auto_purple_grape", p.AutoPurpleGrape);
            p.AutoAskClanBean = Bool(e, "auto_ask_clan_bean", p.AutoAskClanBean);
            p.AutoUpPotential = Bool(e, "auto_up_potential", p.AutoUpPotential);
            p.TargetHP = Int(e, "target_hp", p.TargetHP);
            p.TargetKI = Int(e, "target_ki", p.TargetKI);
            p.TargetSD = Int(e, "target_sd", p.TargetSD);

            p.KeepAllSKH = Bool(e, "keep_all_skh", p.KeepAllSKH);
            p.KeepSKHSets = StrList(e, "keep_skh_sets");
            p.MinKeepStars = Int(e, "min_keep_stars", p.MinKeepStars);
            p.AutoStoreHouse = Bool(e, "auto_store_house", p.AutoStoreHouse);
            p.OnBoxFull = Str(e, "on_box_full", p.OnBoxFull);
            p.AutoSellTrash = Bool(e, "auto_sell_trash", p.AutoSellTrash);
            p.PickAll = Bool(e, "pick_all", p.PickAll);
            p.PickItemIDs = IntList(e, "pick_item_ids");
            p.SellItemIDs = IntList(e, "sell_item_ids");
            p.DropItemIDs = IntList(e, "drop_item_ids");

            p.GameSpeed = Double(e, "game_speed", p.GameSpeed);
            p.CharSpeed = Int(e, "char_speed", p.CharSpeed);
            p.TargetFPS = Int(e, "target_fps", p.TargetFPS);
            p.BlackScreenVPS = Bool(e, "black_screen_vps", p.BlackScreenVPS);
            p.ShowMobGraphics = Bool(e, "show_mob_graphics", p.ShowMobGraphics);
            p.ShowCharGraphics = Bool(e, "show_char_graphics", p.ShowCharGraphics);
            p.FastAttackNoAnim = Bool(e, "fast_attack_no_anim", p.FastAttackNoAnim);
            p.AttackSkillMode = Str(e, "attack_skill_mode", p.AttackSkillMode);
            if (string.IsNullOrEmpty(p.AttackSkillMode)) p.AttackSkillMode = "punch_only";
            var slots = IntList(e, "attack_skill_slots");
            if (slots.Count > 0) p.AttackSkillSlots = slots;
            p.TeleToMobTDLT = Bool(e, "tele_to_mob_tdlt", p.TeleToMobTDLT);
            p.FreezeMobs = Bool(e, "freeze_mobs", p.FreezeMobs);
            p.HorizontalInventory = Bool(e, "horizontal_inventory", p.HorizontalInventory);
            p.HeadlessMode = Bool(e, "headless_mode", p.HeadlessMode);
            return p;
        }

        private static string Str(JsonElement e, string key, string def)
            => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? def) : def;

        private static int Int(JsonElement e, string key, int def)
        {
            if (!e.TryGetProperty(key, out var v)) return def;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) return n;
            if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int s)) return s;
            return def;
        }

        private static double Double(JsonElement e, string key, double def)
        {
            if (!e.TryGetProperty(key, out var v)) return def;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d;
            return def;
        }

        private static bool Bool(JsonElement e, string key, bool def)
        {
            if (!e.TryGetProperty(key, out var v)) return def;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            return def;
        }

        private static List<int> IntList(JsonElement e, string key)
        {
            var res = new List<int>();
            if (!e.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Array) return res;
            foreach (var it in v.EnumerateArray())
            {
                if (it.ValueKind == JsonValueKind.Number && it.TryGetInt32(out int n)) res.Add(n);
            }
            return res;
        }

        private static List<string> StrList(JsonElement e, string key)
        {
            var res = new List<string>();
            if (!e.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Array) return res;
            foreach (var it in v.EnumerateArray())
            {
                if (it.ValueKind == JsonValueKind.String)
                {
                    string s = it.GetString();
                    if (!string.IsNullOrEmpty(s)) res.Add(s);
                }
            }
            return res;
        }
    }
}
