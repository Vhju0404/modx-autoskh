using System;
using System.Collections.Generic;
using System.Linq;

namespace Mod.Skh
{
    public readonly struct SkhLootDto
    {
        public readonly int TemplateId;
        public readonly string Name;
        public readonly int Type;
        public readonly string Slot;
        public readonly bool IsSkh;
        public readonly string SetName;
        public readonly int Stars;
        public readonly string Location;
        public readonly string[] Options;

        public SkhLootDto(int templateId, string name, int type, string slot, bool isSkh, string setName, int stars, string location, string[] options)
        {
            TemplateId = templateId;
            Name = name ?? "";
            Type = type;
            Slot = slot ?? "";
            IsSkh = isSkh;
            SetName = setName ?? "";
            Stars = stars;
            Location = location ?? "bag";
            Options = options;
        }
    }

    /// <summary>
    /// Bộ lọc đồ SKH 14 bộ + đồ Sao 3 lớp (activeCard + Option ID 127..135/233/237/241/245/254 + 102/107)
    /// và bảo vệ tuyệt đối không bán nhầm đồ SKH/Sao/HSD/ID>=555.
    /// </summary>
    public sealed class SkhLootFilter
    {
        public const short IconTdlt = 4387;
        public const short IconClover = 13618;
        public const short IconPrivateTicket = 13948;
        public const int ItemClover = 1635;
        public const int ItemLoaLvt = 1653;
        public const int ItemTitleFastHand = 1673;
        public const int PartTitleFastHand = 254;

        private readonly Dictionary<string, int> sellFailCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> storeFailCounts = new Dictionary<string, int>();
        private string lastSellKey = "";
        private string lastStoreKey = "";

        public static string SetNameFromOptionId(int optId) => optId switch
        {
            127 => "Thiên Xin Hăng",
            128 => "Kirin",
            129 => "Songoku",
            130 => "Picolo",
            131 => "Ốc Tiêu",
            132 => "Pikkoro Daimao",
            133 => "Kakarot",
            134 => "Cadic",
            135 => "Nappa",
            233 => "Gohan",
            237 => "Nail Chiến Binh Namếc",
            241 => "Cadic M",
            245 => "Thần Vũ Trụ Kaio",
            254 => "Thần Hủy Diệt Champa",
            _ => ""
        };

        public static string MatchKnownSetName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string low = raw.ToLowerInvariant().Trim();
            if (low.Contains("daimao")) return "Pikkoro Daimao";
            if (low.Contains("picolo") || low.Contains("pikkoro")) return "Picolo";
            if (low.Contains("ốc tiêu") || low.Contains("oc tieu")) return "Ốc Tiêu";
            if (low.Contains("nail")) return "Nail Chiến Binh Namếc";
            if (low.Contains("vũ trụ kaio") || low.Contains("vu tru kaio") || low.Contains("set kaio") || low == "kaio") return "Thần Vũ Trụ Kaio";
            if (low.Contains("champa")) return "Thần Hủy Diệt Champa";
            if (low.Contains("gohan")) return "Gohan";
            if (low.Contains("cađic m") || low.Contains("cadic m") || low.Contains("ca đíc m") || low.Contains("ca dic m")) return "Cadic M";
            if (low.Contains("ca đíc") || low.Contains("cađic") || low.Contains("cadic") || low.Contains("ca dic")) return "Cadic";
            if (low.Contains("kirin")) return "Kirin";
            if (low.Contains("sôngôku") || low.Contains("songoku") || low.Contains("son goku") || low.Contains("sgk")) return "Songoku";
            if (low.Contains("thên xin") || low.Contains("thiên xin") || low.Contains("thien xin") || low.Contains("then xin") || low.Contains("txh")) return "Thiên Xin Hăng";
            if (low.Contains("kakarot") || low.Contains("ca ca rot")) return "Kakarot";
            if (low.Contains("nappa")) return "Nappa";
            return "";
        }

        public static bool IsSkh(Item item)
        {
            if (item == null || item.itemOption == null || item.template == null || item.template.type < 0 || item.template.type > 4) return false;
            for (int i = 0; i < item.itemOption.Length; i++)
            {
                var opt = item.itemOption[i];
                if (opt == null) continue;
                if (opt.activeCard != 0) return true;
                if (opt.optionTemplate == null) continue;
                if (!string.IsNullOrEmpty(SetNameFromOptionId(opt.optionTemplate.id))) return true;
                string name = opt.optionTemplate.name;
                if (!string.IsNullOrEmpty(name) && (name.StartsWith("$") || name.StartsWith("Set ", StringComparison.OrdinalIgnoreCase) ||
                    name.IndexOf("kích hoạt", StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
            }
            return !string.IsNullOrEmpty(ExtractSetName(item));
        }

        public static string ExtractSetName(Item item)
        {
            if (item == null || item.itemOption == null) return "";
            for (int i = 0; i < item.itemOption.Length; i++)
            {
                var opt = item.itemOption[i];
                if (opt?.optionTemplate != null)
                {
                    string byId = SetNameFromOptionId(opt.optionTemplate.id);
                    if (!string.IsNullOrEmpty(byId)) return byId;
                }
            }
            for (int i = 0; i < item.itemOption.Length; i++)
            {
                var opt = item.itemOption[i];
                if (opt == null) continue;
                string s = opt.getOptionString();
                if (string.IsNullOrEmpty(s)) continue;
                string known = MatchKnownSetName(s);
                if (!string.IsNullOrEmpty(known)) return known;
            }
            return "";
        }

        public static int GetStars(Item item)
        {
            if (item == null || item.itemOption == null) return 0;
            int maxStar = 0;
            for (int i = 0; i < item.itemOption.Length; i++)
            {
                var opt = item.itemOption[i];
                if (opt?.optionTemplate != null && (opt.optionTemplate.id == 107 || opt.optionTemplate.id == 102) && opt.param > maxStar)
                    maxStar = opt.param;
            }
            return maxStar;
        }

        public static bool HasExpiryOrUnsellableOption(Item item)
        {
            if (item?.itemOption == null) return false;
            for (int i = 0; i < item.itemOption.Length; i++)
            {
                var opt = item.itemOption[i];
                if (opt == null) continue;
                if (opt.optionTemplate == null || opt.optionTemplate.type == -1) return true;
                int oid = opt.optionTemplate.id;
                if (oid == 93 || oid == 63 || oid == 252 || oid == 64 || oid == 30) return true;
                if (!string.IsNullOrEmpty(opt.optionTemplate.name) && opt.optionTemplate.name.StartsWith("$")) return true;
            }
            return false;
        }

        public static bool IsWantedSkh(Item item, SkhProfile prof)
        {
            if (!IsSkh(item)) return false;
            if (prof == null || prof.KeepAllSKH || prof.KeepSKHSets == null || prof.KeepSKHSets.Count == 0) return true;
            string setName = ExtractSetName(item);
            if (string.IsNullOrEmpty(setName)) return true;
            return prof.KeepSKHSets.Any(s => string.Equals(s, setName, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsValuableKeep(Item item, SkhProfile prof)
        {
            if (item?.template == null || item.template.type < 0 || item.template.type > 4) return false;
            if (IsWantedSkh(item, prof)) return true;
            int minStars = prof != null ? prof.MinKeepStars : 3;
            return minStars > 0 && GetStars(item) >= minStars;
        }

        public static string BagKey(Item item, int fallbackIdx)
        {
            if (item?.template == null) return "";
            int idx = item.indexUI >= 0 ? item.indexUI : fallbackIdx;
            return $"{item.template.id}:{idx}:{GetStars(item)}";
        }

        public void Prune(Item[] bag)
        {
            if (bag == null) { sellFailCounts.Clear(); storeFailCounts.Clear(); return; }
            if (sellFailCounts.Count == 0 && storeFailCounts.Count == 0) return;
            var active = new HashSet<string>();
            for (int i = 0; i < bag.Length; i++)
                if (bag[i] != null) active.Add(BagKey(bag[i], i));
            foreach (var k in sellFailCounts.Keys.Where(k => !active.Contains(k)).ToList()) sellFailCounts.Remove(k);
            foreach (var k in storeFailCounts.Keys.Where(k => !active.Contains(k)).ToList()) storeFailCounts.Remove(k);
        }

        public void RecordSellAttempt(Item item, int idx)
        {
            string key = BagKey(item, idx);
            if (string.IsNullOrEmpty(key)) return;
            lastSellKey = key;
            sellFailCounts[key] = sellFailCounts.TryGetValue(key, out int c) ? c + 1 : 1;
        }

        public void MarkLastSellRejected()
        {
            if (!string.IsNullOrEmpty(lastSellKey)) sellFailCounts[lastSellKey] = 99;
        }

        public void RecordStoreAttempt(Item item, int idx)
        {
            string key = BagKey(item, idx);
            if (string.IsNullOrEmpty(key)) return;
            lastStoreKey = key;
            storeFailCounts[key] = storeFailCounts.TryGetValue(key, out int c) ? c + 1 : 1;
        }

        public void MarkLastStoreRejected()
        {
            if (!string.IsNullOrEmpty(lastStoreKey)) storeFailCounts[lastStoreKey] = 99;
        }

        public bool ShouldStore(Item item, int idx, SkhProfile prof)
        {
            if (!IsValuableKeep(item, prof)) return false;
            string key = BagKey(item, idx);
            return !(storeFailCounts.TryGetValue(key, out int fail) && fail >= 3);
        }

        public bool ShouldSell(Item item, int idx, SkhProfile prof)
        {
            if (item?.template == null || item.template.type == 99) return false;
            if (IsValuableKeep(item, prof) || ShouldStore(item, idx, prof)) return false;
            string key = BagKey(item, idx);
            if (sellFailCounts.TryGetValue(key, out int fail) && fail >= 2) return false;
            if (prof?.SellItemIDs != null && prof.SellItemIDs.Contains(item.template.id)) return true;
            if (item.template.type >= 0 && item.template.type <= 4)
            {
                if (item.template.id >= 555) return false;
                if (HasExpiryOrUnsellableOption(item)) return false;
                return true;
            }
            return false;
        }

        public static List<SkhLootDto> CollectLoot(Item[] bag, Item[] box)
        {
            var list = new List<SkhLootDto>(16);
            ScanLoot(bag, "bag", list);
            ScanLoot(box, "box", list);
            return list;
        }

        private static void ScanLoot(Item[] items, string loc, List<SkhLootDto> outList)
        {
            if (items == null) return;
            for (int i = 0; i < items.Length; i++)
            {
                Item it = items[i];
                if (it?.template == null || it.template.type < 0 || it.template.type > 4) continue;
                bool skh = IsSkh(it);
                int stars = GetStars(it);
                if (!skh && stars < 2) continue;
                string slot = it.template.type switch { 0 => "Áo", 1 => "Quần", 2 => "Găng", 3 => "Giày", _ => "Rada" };
                string setName = skh ? ExtractSetName(it) : "";
                string[] opts = null;
                if (it.itemOption != null && it.itemOption.Length > 0)
                {
                    var olist = new List<string>(it.itemOption.Length);
                    for (int j = 0; j < it.itemOption.Length; j++)
                    {
                        string s = it.itemOption[j]?.getOptionString();
                        if (!string.IsNullOrEmpty(s)) olist.Add(s);
                    }
                    opts = olist.ToArray();
                }
                outList.Add(new SkhLootDto(it.template.id, it.template.name ?? "", it.template.type, slot, skh, setName, stars, loc, opts));
            }
        }
    }
}
