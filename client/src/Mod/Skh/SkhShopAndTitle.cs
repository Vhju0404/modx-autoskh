using System;
using System.Collections.Generic;
using Mod.Core;
using ModKit;

namespace Mod.Skh
{
    public enum GemWalletMode { TotalGem = 0, GreenOnly = 1, PinkOnly = 2 }

    public struct ShopQuote
    {
        public int GemPrice;
        public int DurationMinutes;
        public sbyte BuyAction;
        public GemWalletMode Wallet;
        public long UpdatedAtMs;
    }

    /// <summary>
    /// Quáº£n lÃ½ vÃ­ ngá»c thÃ´ng minh (GemGate Xanh/Há»“ng/Tá»•ng), ghi nhá»› giÃ¡ shop tháº­t vÃ  cÃ¡c chuyáº¿n mua
    /// Thá»i vÃ ng (457), TDLT (521/1523/1524), Cá» 4 lÃ¡ (1635), VÃ© riÃªng tÆ° (1825/1823), Danh hiá»‡u (1653â†’1673), BÃ¹a Háº¡t MÃ­t.
    /// </summary>
    public sealed partial class SkhShopAndTitle
    {
        private struct GemLock
        {
            public int NeedRawWallet;
            public int Price;
            public GemWalletMode Wallet;
            public long LockedUntilMs;
        }

        private readonly Dictionary<int, ShopQuote> quotes = new Dictionary<int, ShopQuote>();
        private readonly Dictionary<string, int> kindPrices = new Dictionary<string, int>();
        private readonly Dictionary<string, GemWalletMode> kindWallets = new Dictionary<string, GemWalletMode>();
        private readonly Dictionary<string, GemLock> gemLocks = new Dictionary<string, GemLock>();
        private readonly Dictionary<string, long> cooldownUntil = new Dictionary<string, long>();

        public string ActiveKind { get; private set; } = "";
        public string PendingClientInput { get; set; } = "";
        public long PendingClientInputAt { get; set; }
        public long CharmVerifiedUntilMs { get; set; }
        public long TitleExpiryMs { get; set; }
        public string TitleName { get; set; } = "";
        public int TitleLuck { get; set; } = 20;

        private long tripStartAt;
        private long npcArrivedAt;
        private long lastClickAt;
        private long lastMenuAt;
        private int buyClicks;
        private int walletBeforeClick = -1;
        private int lastAttemptPrice = 1;
        private long goldBeforeClick = -1;
        private int titlePhase;
        private int titleNeedLoa = 10;
        private int titleLoaSeq = 1;
        private long lastLoaUseAt;
        private long lastLowGemNotifyAt;

        public void ResetAll()
        {
            ActiveKind = "";
            tripStartAt = 0;
            npcArrivedAt = 0;
            buyClicks = 0;
            walletBeforeClick = -1;
            goldBeforeClick = -1;
            PendingClientInput = "";
            titlePhase = 0;
        }

        public void ClearGemLocks() => gemLocks.Clear();

        public bool IsOnCooldown(string kind, long nowMs)
            => cooldownUntil.TryGetValue(kind, out long u) && nowMs < u;

        public bool CanAfford(string kind, int fallbackPrice, int greenGem, int pinkGem, int minKeep, long nowMs, out int spendable, out int need)
        {
            need = System.Math.Max(1, kindPrices.TryGetValue(kind, out int p) && p > 0 ? p : fallbackPrice);
            int keep = System.Math.Max(0, minKeep);
            GemWalletMode mode = kindWallets.TryGetValue(kind, out var m) ? m : GemWalletMode.TotalGem;

            if (gemLocks.TryGetValue(kind, out var lk))
            {
                if (nowMs < lk.LockedUntilMs)
                {
                    int w = RawWallet(lk.Wallet, greenGem, pinkGem);
                    if (w < lk.NeedRawWallet)
                    {
                        spendable = System.Math.Max(0, w - keep);
                        if (lk.Price > 0) need = lk.Price;
                        return false;
                    }
                }
                gemLocks.Remove(kind);
            }

            int raw = RawWallet(mode, greenGem, pinkGem);
            spendable = System.Math.Max(0, raw - keep);
            if (spendable < need)
            {
                LockInsufficient(kind, need, false, false, greenGem, pinkGem, minKeep, nowMs);
                return false;
            }
            return true;
        }

        public void LockInsufficient(string kind, int neededPrice, bool greenOnly, bool pinkOnly, int greenGem, int pinkGem, int minKeep, long nowMs)
        {
            if (string.IsNullOrEmpty(kind)) return;
            if (neededPrice > 0) kindPrices[kind] = neededPrice;
            if (greenOnly) kindWallets[kind] = GemWalletMode.GreenOnly;
            else if (pinkOnly) kindWallets[kind] = GemWalletMode.PinkOnly;

            GemWalletMode mode = kindWallets.TryGetValue(kind, out var m) ? m : GemWalletMode.TotalGem;
            int raw = RawWallet(mode, greenGem, pinkGem);
            int keep = System.Math.Max(0, minKeep);
            gemLocks[kind] = new GemLock
            {
                NeedRawWallet = System.Math.Max(raw + 1, System.Math.Max(1, neededPrice) + keep),
                Price = neededPrice,
                Wallet = mode,
                LockedUntilMs = nowMs + 1800000L
            };
        }

        public static int RawWallet(GemWalletMode mode, int greenGem, int pinkGem) => mode switch
        {
            GemWalletMode.GreenOnly => System.Math.Max(0, greenGem),
            GemWalletMode.PinkOnly => System.Math.Max(0, pinkGem),
            _ => System.Math.Max(0, greenGem) + System.Math.Max(0, pinkGem)
        };

        public static int ExtractGemCost(Item it)
        {
            if (it == null) return 0;
            if (it.isBuySpec && it.buySpec > 0) return it.buySpec;
            if (it.buyGold > 0) return it.buyGold;
            if (it.buyRuby > 0) return it.buyRuby;
            return 0;
        }

        public void LearnFromOpenShop(SkhProfile prof, long nowMs)
        {
            var shops = Char.myCharz()?.arrItemShop;
            if (shops == null) return;
            for (int t = 0; t < shops.Length; t++)
            {
                if (shops[t] == null) continue;
                for (int i = 0; i < shops[t].Length; i++)
                {
                    Item it = shops[t][i];
                    if (it?.template == null) continue;
                    int cost = ExtractGemCost(it);
                    if (cost <= 0 && it.buyCoin <= 0) continue;
                    sbyte act = 1;
                    GemWalletMode wm = quotes.TryGetValue(it.template.id, out var prev) ? prev.Wallet : GemWalletMode.TotalGem;
                    if (it.isBuySpec && it.buySpec > 0)
                    {
                        act = 3;
                        if (it.iconSpec == 861 || it.iconSpec == 7743 || it.iconSpec == 4028) wm = GemWalletMode.PinkOnly;
                    }
                    else if (it.buyGold <= 0 && it.buyCoin > 0) act = 0;
                    quotes[it.template.id] = new ShopQuote { GemPrice = cost, BuyAction = act, Wallet = wm, UpdatedAtMs = nowMs };

                    if (cost > 0)
                    {
                        int tid = it.template.id;
                        if (prof != null && tid == prof.TDLTItemID) kindPrices["tdlt"] = cost;
                        else if (tid == SkhLootFilter.ItemClover) kindPrices["lucky"] = cost;
                        else if (tid == 1825 || tid == 1823) kindPrices["ticket"] = cost;
                    }
                }
            }
        }

        public bool OnServerShopText(string raw, SkhProfile prof, SkhBridge bridge, long nowMs)
        {
            if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(ActiveKind)) return false;
            string low = ModConfig.Fold(raw);
            if (ActiveKind == "goldbar" && (low.Contains("khongduvang") || low.Contains("thieuvang")))
            {
                AbortTrip("goldbar", nowMs, 300000L);
                return true;
            }
            if (low.Contains("1otrong") || low.Contains("trangdaday") || low.Contains("hanhtrangdaday"))
            {
                AbortTrip(ActiveKind, nowMs, 120000L);
                return true;
            }
            if (low.Contains("khongdungoc") || low.Contains("thieungoc") || low.Contains("conthieu") || low.Contains("khongduhongngoc"))
            {
                Char c = Char.myCharz();
                int g = c != null ? c.luong : 0;
                int p = c != null ? c.luongKhoa : 0;
                int keep = prof != null ? prof.MinGemKeep : 5;
                bool pinkOnly = low.Contains("hongngoc") || low.Contains("ruby");
                bool greenOnly = low.Contains("ngocxanh") || (!pinkOnly && (g + p - keep) >= lastAttemptPrice && (g - keep) < lastAttemptPrice);
                LockInsufficient(ActiveKind, lastAttemptPrice, greenOnly, pinkOnly, g, p, keep, nowMs);
                NotifyLowGem(bridge, nowMs, $"Thiáº¿u ngá»c mua {ActiveKind} (cáº§n {lastAttemptPrice}) -> vá» bÃ£i Ä‘Ã¡nh thÆ°á»ng");
                AbortTrip(ActiveKind, nowMs, 60000L);
                return true;
            }
            return false;
        }

        public string EvaluateTrigger(SkhProfile prof, long nowMs, bool inPrivateMap, bool isNewMember, int tdltMin, bool tdltActive,
            bool hasCloverActive, int cloverBagQty, bool hasPrivateTicket, bool hasTitleActive, SkhBridge bridge)
        {
            if (!string.IsNullOrEmpty(ActiveKind)) return ActiveKind;
            Char c = Char.myCharz();
            if (c == null || prof == null) return "";
            int g = c.luong;
            int p = c.luongKhoa;

            if (prof.AutoBuyGoldBar && !IsOnCooldown("goldbar", nowMs) && c.xu >= 1_500_000_000L && (BagFree(c) >= 1 || HasInBag(c, 457)))
                return BeginTrip("goldbar", nowMs);

            if (prof.IsPrivateTicketMode && prof.AutoBuyPrivateTicket && isNewMember && !inPrivateMap && !hasPrivateTicket && !IsOnCooldown("ticket", nowMs))
            {
                int fb = kindPrices.ContainsKey("ticket") ? kindPrices["ticket"] : 15;
                if (CanAfford("ticket", fb, g, p, prof.MinGemKeep, nowMs, out _, out _))
                    return BeginTrip("ticket", nowMs);
            }

            if (prof.IsTDLTMode && prof.AutoBuyTDLT && !tdltActive && tdltMin <= 0 && !IsOnCooldown("tdlt", nowMs))
            {
                int fb = prof.TDLTItemID == 521 ? 1 : (prof.TDLTItemID == 1523 ? 9 : 22);
                if (CanAfford("tdlt", fb, g, p, prof.MinGemKeep, nowMs, out _, out _))
                    return BeginTrip("tdlt", nowMs);
            }

            if (prof.AutoBuyLuckyGrass && !hasCloverActive && cloverBagQty <= 0 && !IsOnCooldown("lucky", nowMs))
            {
                if (CanAfford("lucky", 10, g, p, prof.MinGemKeep, nowMs, out _, out _))
                    return BeginTrip("lucky", nowMs);
            }

            if (prof.AutoGetTitle && !hasTitleActive && !HasInBag(c, SkhLootFilter.ItemTitleFastHand) && !IsOnCooldown("title", nowMs))
            {
                if (CanAfford("title", 2, g, p, prof.MinGemKeep, nowMs, out _, out _))
                    return BeginTrip("title", nowMs);
            }

            if (prof.AutoBuyCharm && prof.CharmIDs != null && prof.CharmIDs.Count > 0 && nowMs >= CharmVerifiedUntilMs && !IsOnCooldown("charm", nowMs))
            {
                int fb = prof.CharmDuration == "1m" ? 20 : (prof.CharmDuration == "8h" ? 8 : 2);
                if (CanAfford("charm", fb, g, p, prof.MinGemKeep, nowMs, out _, out _))
                    return BeginTrip("charm", nowMs);
            }

            return "";
        }

        public bool TickActiveTrip(SkhProfile prof, long nowMs, bool inPrivateMap, SkhBridge bridge, out string statusText)
        {
            statusText = "";
            if (string.IsNullOrEmpty(ActiveKind)) return false;
            long maxTrip = ActiveKind == "title" ? 150000L : 65000L;
            long maxAtNpc = ActiveKind == "title" ? 110000L : 25000L;
            if (nowMs - tripStartAt > maxTrip || (npcArrivedAt > 0 && nowMs - npcArrivedAt > maxAtNpc))
            {
                AbortTrip(ActiveKind, nowMs, ActiveKind == "title" ? 600000L : 60000L);
                return false;
            }
            if (inPrivateMap)
            {
                statusText = "Rá»i map riÃªng Ä‘i mua Ä‘á»“";
                if (nowMs - lastClickAt >= 3000L) { lastClickAt = nowMs; UseBagItem(1825); }
                return true;
            }

            if (ActiveKind == "charm") return TickBuyCharm(prof, nowMs, bridge, out statusText);
            if (ActiveKind == "title") return TickGetTitle(prof, nowMs, bridge, out statusText);
            return TickBuySantaItem(prof, nowMs, bridge, out statusText);
        }

        private string BeginTrip(string kind, long nowMs)
        {
            ActiveKind = kind;
            tripStartAt = nowMs;
            npcArrivedAt = 0;
            buyClicks = 0;
            walletBeforeClick = -1;
            goldBeforeClick = -1;
            titlePhase = 0;
            titleNeedLoa = 10;
            titleLoaSeq = 1;
            CloseUi();
            return kind;
        }

        public void AbortTrip(string kind, long nowMs, long cdMs)
        {
            if (!string.IsNullOrEmpty(kind)) cooldownUntil[kind] = nowMs + cdMs;
            ActiveKind = "";
            tripStartAt = 0;
            npcArrivedAt = 0;
            buyClicks = 0;
            PendingClientInput = "";
            CloseUi();
        }

        private bool GoToNpcMap(int mapId, short fallbackNpcId, string[] nameHints, long nowMs, out int npcId, out string status)
        {
            npcId = fallbackNpcId;
            status = "";
            if (TileMap.mapID != mapId)
            {
                status = $"Xmap tá»›i Map {mapId} ({ActiveKind})";
                if (!MapRouter.Instance.IsBusy || MapRouter.Instance.TargetMapId != mapId) MapRouter.Instance.GoTo(mapId);
                return false;
            }
            Npc npc = FindNpc(fallbackNpcId, nameHints);
            if (npc != null)
            {
                npcId = npc.template?.npcTemplateId ?? fallbackNpcId;
                Char me = Char.myCharz();
                if (me != null)
                {
                    me.npcFocus = npc;
                    if (System.Math.Abs(npc.cx - me.cx) > 36)
                    {
                        GameOps.MoveToward(npc.cx, npc.cy, 180, snapFloor: true);
                        status = $"Tá»›i NPC {npc.template?.name ?? npcId.ToString()}";
                        return false;
                    }
                }
            }
            if (npcArrivedAt == 0) npcArrivedAt = nowMs;
            return true;
        }

    }
}
