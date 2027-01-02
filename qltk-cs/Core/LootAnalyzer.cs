using System;
using System.Collections.Generic;
using System.Linq;

namespace ModX.AutoSkh.Core
{
    public class SetMeta
    {
        public string Name;
        public string ShortName;
        public string Planet;
        public string[] Aliases;
        public SetMeta(string name, string shortName, string planet, params string[] aliases)
        {
            Name = name; ShortName = shortName; Planet = planet; Aliases = aliases;
        }
    }

    public class SetProgress
    {
        public string SetName;
        public string ShortName;
        public string Planet;
        public int[] Counts = new int[5];
        public string Code = "0-0-0-0-0";
        public Dictionary<string, int> Slots = new Dictionary<string, int>();
        public Dictionary<string, List<string>> SlotOwners = new Dictionary<string, List<string>>();
        public int HaveSlots;
        public List<string> MissingSlots = new List<string>();
        public int TotalItems;
        public int CompleteSets;
    }

    public class AccountLootSummary
    {
        public string AccountId;
        public string Username;
        public string ServerName;
        public string Planet;
        public int SKHCount;
        public int StarCount;
        public List<LootItem> Items = new List<LootItem>();
        public List<SetProgress> Sets = new List<SetProgress>();
    }

    public class LootReport
    {
        public List<SetProgress> GlobalSets = new List<SetProgress>();
        public List<AccountLootSummary> Accounts = new List<AccountLootSummary>();
        public int TotalSKH;
        public int TotalStars;
        public int TotalCompleteSets;
    }

    public static class LootAnalyzer
    {
        public static readonly string[] SlotOrder = { "Áo", "Quần", "Găng", "Giày", "Rada" };

        public static readonly SetMeta[] AllSKHSets =
        {
            new SetMeta("Songoku", "SGK", "TĐ", "songoku", "sôngôku", "son goku", "sgk"),
            new SetMeta("Kirin", "Kirin", "TĐ", "kirin"),
            new SetMeta("Thiên Xin Hăng", "TXH", "TĐ", "thên xin hăng", "thiên xin hăng", "thien xin hang", "then xin hang", "txh"),
            new SetMeta("Thần Vũ Trụ Kaio", "Kaio", "TĐ", "thần vũ trụ kaio", "than vu tru kaio", "vũ trụ kaio", "vu tru kaio", "kaio"),
            new SetMeta("Ốc Tiêu", "Ốc Tiêu", "NM", "ốc tiêu", "oc tieu"),
            new SetMeta("Pikkoro Daimao", "Daimao", "NM", "daimao", "pikkoro daimao", "picolo daimao"),
            new SetMeta("Picolo", "Picolo", "NM", "picolo", "pikkoro"),
            new SetMeta("Nail Chiến Binh Namếc", "Nail", "NM", "nail chiến binh", "nail chien binh", "chiến binh namếc", "chien binh namec", "nail"),
            new SetMeta("Kakarot", "Kakarot", "XD", "kakarot", "ca ca rot"),
            new SetMeta("Cadic M", "Cadic M", "XD", "cađic m", "cadic m", "ca đíc m", "ca dic m", "cađíc m"),
            new SetMeta("Cadic", "Cadic", "XD", "ca đíc", "cađic", "cadic", "ca dic"),
            new SetMeta("Nappa", "Nappa", "XD", "nappa"),
            new SetMeta("Gohan", "Gohan", "ALL", "gohan"),
            new SetMeta("Thần Hủy Diệt Champa", "Champa", "ALL", "thần hủy diệt champa", "than huy diet champa", "hủy diệt champa", "huy diet champa", "champa")
        };

        public static string NormalizeSetName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("set ")) s = s.Substring(4).Trim();
            foreach (var meta in AllSKHSets)
            {
                foreach (var alias in meta.Aliases)
                {
                    if (s.Contains(alias)) return meta.Name;
                }
            }
            return raw.Trim();
        }

        public static string SlotFromType(int itemType, string itemName)
        {
            switch (itemType)
            {
                case 0: return "Áo";
                case 1: return "Quần";
                case 2: return "Găng";
                case 3: return "Giày";
                case 4: return "Rada";
            }
            string low = (itemName ?? "").ToLowerInvariant();
            if (low.Contains("áo") || low.Contains("ao ")) return "Áo";
            if (low.Contains("quần") || low.Contains("quan ")) return "Quần";
            if (low.Contains("găng") || low.Contains("gang ")) return "Găng";
            if (low.Contains("giày") || low.Contains("giay ")) return "Giày";
            if (low.Contains("rada") || low.Contains("nhẫn") || low.Contains("ra đa")) return "Rada";
            return "Khác";
        }

        public static List<LootItem> NormalizeItems(IEnumerable<LootItem> items)
        {
            var outList = new List<LootItem>();
            if (items == null) return outList;
            foreach (var it in items)
            {
                if (it == null) continue;
                var copy = new LootItem
                {
                    TemplateId = it.TemplateId,
                    Name = it.Name ?? "",
                    Type = it.Type,
                    Slot = SlotFromType(it.Type, it.Name),
                    IsSKH = it.IsSKH || !string.IsNullOrWhiteSpace(it.SetName),
                    SetName = !string.IsNullOrWhiteSpace(it.SetName) ? NormalizeSetName(it.SetName) : "",
                    Stars = it.Stars,
                    Location = string.IsNullOrEmpty(it.Location) ? "bag" : it.Location,
                    Options = it.Options
                };
                outList.Add(copy);
            }
            return outList;
        }

        public static LootReport BuildReport(IEnumerable<AccountRowView> rows)
        {
            var globalBySet = new Dictionary<string, SetProgress>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in AllSKHSets) EnsureSet(globalBySet, m.Name);

            var accs = new List<AccountLootSummary>();
            int totalSkh = 0, totalStars = 0;

            foreach (var r in rows)
            {
                var items = NormalizeItems(r.Runtime != null ? r.Runtime.Loot : null);
                var accBySet = new Dictionary<string, SetProgress>(StringComparer.OrdinalIgnoreCase);
                string planet = r.Runtime != null ? (r.Runtime.Planet ?? "") : "";
                if (!string.IsNullOrEmpty(planet))
                {
                    foreach (var m in AllSKHSets)
                        if (m.Planet == planet || m.Planet == "ALL") EnsureSet(accBySet, m.Name);
                }

                int accSkh = 0, accStar = 0;
                foreach (var it in items)
                {
                    if (it.IsSKH && !string.IsNullOrEmpty(it.SetName))
                    {
                        accSkh++; totalSkh++;
                        AddItem(accBySet, it.SetName, it.Slot, r.Account.Username);
                        AddItem(globalBySet, it.SetName, it.Slot, r.Account.Username);
                    }
                    else if (it.Stars > 0)
                    {
                        accStar++; totalStars++;
                    }
                }
                accs.Add(new AccountLootSummary
                {
                    AccountId = r.Account.Id,
                    Username = r.Account.Username,
                    ServerName = r.ServerName,
                    Planet = planet,
                    SKHCount = accSkh,
                    StarCount = accStar,
                    Items = items,
                    Sets = FinalizeSets(accBySet, false)
                });
            }

            var globalSets = FinalizeSets(globalBySet, true);
            accs.Sort((a, b) =>
            {
                if (a.SKHCount != b.SKHCount) return b.SKHCount.CompareTo(a.SKHCount);
                if (a.StarCount != b.StarCount) return b.StarCount.CompareTo(a.StarCount);
                return string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase);
            });

            return new LootReport
            {
                GlobalSets = globalSets,
                Accounts = accs,
                TotalSKH = totalSkh,
                TotalStars = totalStars,
                TotalCompleteSets = globalSets.Sum(s => s.CompleteSets)
            };
        }

        private static SetProgress EnsureSet(Dictionary<string, SetProgress> map, string name)
        {
            SetProgress sp;
            if (!map.TryGetValue(name, out sp))
            {
                var meta = AllSKHSets.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
                sp = new SetProgress
                {
                    SetName = meta != null ? meta.Name : name,
                    ShortName = meta != null ? meta.ShortName : name,
                    Planet = meta != null ? meta.Planet : "?"
                };
                foreach (var sl in SlotOrder)
                {
                    sp.Slots[sl] = 0;
                    sp.SlotOwners[sl] = new List<string>();
                }
                map[name] = sp;
            }
            return sp;
        }

        private static void AddItem(Dictionary<string, SetProgress> map, string setName, string slot, string owner)
        {
            var sp = EnsureSet(map, setName);
            sp.TotalItems++;
            if (sp.Slots.ContainsKey(slot))
            {
                sp.Slots[slot]++;
                var owners = sp.SlotOwners[slot];
                if (!owners.Contains(owner)) owners.Add(owner);
            }
        }

        private static int CanonicalOrder(string name)
        {
            for (int i = 0; i < AllSKHSets.Length; i++)
                if (string.Equals(AllSKHSets[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return 999;
        }

        private static List<SetProgress> FinalizeSets(Dictionary<string, SetProgress> map, bool floatNonEmpty)
        {
            var list = new List<SetProgress>(map.Values);
            foreach (var sp in list)
            {
                int have = 0, minSlot = -1;
                sp.MissingSlots.Clear();
                for (int i = 0; i < SlotOrder.Length; i++)
                {
                    string sl = SlotOrder[i];
                    int cnt = sp.Slots.ContainsKey(sl) ? sp.Slots[sl] : 0;
                    sp.Counts[i] = cnt;
                    if (cnt > 0) have++; else sp.MissingSlots.Add(sl);
                    if (minSlot == -1 || cnt < minSlot) minSlot = cnt;
                }
                sp.Code = string.Format("{0}-{1}-{2}-{3}-{4}", sp.Counts[0], sp.Counts[1], sp.Counts[2], sp.Counts[3], sp.Counts[4]);
                sp.HaveSlots = have;
                sp.CompleteSets = Math.Max(0, minSlot);
            }
            list.Sort((a, b) =>
            {
                if (floatNonEmpty)
                {
                    if (a.HaveSlots != b.HaveSlots) return b.HaveSlots.CompareTo(a.HaveSlots);
                    if (a.TotalItems != b.TotalItems) return b.TotalItems.CompareTo(a.TotalItems);
                }
                int oa = CanonicalOrder(a.SetName), ob = CanonicalOrder(b.SetName);
                if (oa != ob) return oa.CompareTo(ob);
                return string.Compare(a.SetName, b.SetName, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
    }
}
