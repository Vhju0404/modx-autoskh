using System;
using System.Collections.Generic;
using Mod.Core;
using ModKit;

namespace Mod.Skh
{
    public sealed partial class SkhShopAndTitle
    {
        private bool TickBuySantaItem(SkhProfile prof, long nowMs, SkhBridge bridge, out string status)
        {
            Char c = Char.myCharz();
            int targetItem = ActiveKind switch
            {
                "goldbar" => 457,
                "tdlt" => prof.TDLTItemID,
                "lucky" => SkhLootFilter.ItemClover,
                _ => 1825
            };
            if (ActiveKind == "goldbar" && (c == null || c.xu < 500_000_000L)) { AbortTrip("goldbar", nowMs, 60000L); status = "Xong Thá»i vÃ ng"; return false; }
            if (ActiveKind == "lucky" && (CountBagItem(c, SkhLootFilter.ItemClover) + (ItemTime.isExistItem(SkhLootFilter.IconClover) ? 1 : 0)) >= System.Math.Max(1, prof.LuckyGrassQty)) { AbortTrip("lucky", nowMs, 60000L); status = "Xong Cá» 4 lÃ¡"; return false; }
            if (ActiveKind == "ticket" && HasInBag(c, 1825)) { AbortTrip("ticket", nowMs, 60000L); status = "Xong VÃ© riÃªng tÆ°"; return false; }

            if (!GoToNpcMap(5, 39, new[] { "santa", "satan", "noel" }, nowMs, out int npcId, out status)) return true;

            if (GameCanvas.panel != null && GameCanvas.panel.isShow && c?.arrItemShop != null)
            {
                LearnFromOpenShop(prof, nowMs);
                int buyId = targetItem;
                if (ActiveKind == "ticket" && !ShopHasItem(1825) && ShopHasItem(1823)) buyId = 1823;
                if (!ShopHasItem(buyId))
                {
                    if (nowMs - npcArrivedAt > 12000L) AbortTrip(ActiveKind, nowMs, 180000L);
                    status = $"Äang Ä‘á»£i shop Santa ({buyId})";
                    return true;
                }
                int cost = quotes.TryGetValue(buyId, out var q) && q.GemPrice > 0 ? q.GemPrice : 1;
                if (ActiveKind != "goldbar" && !CanAfford(ActiveKind, cost, c.luong, c.luongKhoa, prof.MinGemKeep, nowMs, out _, out _))
                {
                    AbortTrip(ActiveKind, nowMs, 60000L);
                    return false;
                }
                if (CheckStuckClicks(ActiveKind, cost, prof, bridge, nowMs)) return false;
                if (nowMs - lastClickAt >= 1200L)
                {
                    lastClickAt = nowMs;
                    RecordClick(cost, c);
                    PendingClientInput = "1";
                    PendingClientInputAt = nowMs + 300L;
                    sbyte act = quotes.TryGetValue(buyId, out var q2) ? q2.BuyAction : (sbyte)(ActiveKind == "goldbar" ? 0 : 1);
                    Service.gI().buyItem(act, buyId, 0);
                }
                status = $"Mua {ActiveKind} [{buyId}]";
                return true;
            }
            status = "Má»Ÿ Cá»­a hÃ ng Santa";
            OpenMenuSelect(npcId, new[] { "cuahang", "shop" }, nowMs);
            return true;
        }

        private bool TickBuyCharm(SkhProfile prof, long nowMs, SkhBridge bridge, out string status)
        {
            Char c = Char.myCharz();
            int mapBua = (c != null ? c.cgender : 0) + 42;
            if (!GoToNpcMap(mapBua, 21, new[] { "hatmit" }, nowMs, out int npcId, out status)) return true;
            if (GameCanvas.panel != null && GameCanvas.panel.isShow && c?.arrItemShop != null)
            {
                LearnFromOpenShop(prof, nowMs);
                int nextId = FindNextCharmToBuy(c, prof, out int charmCost, out int minRem);
                if (nextId == -1)
                {
                    CharmVerifiedUntilMs = nowMs + (long)System.Math.Max(5, minRem - 1) * 60000L;
                    AbortTrip("charm", nowMs, 60000L);
                    status = "Äá»§ BÃ¹a Háº¡t MÃ­t";
                    return false;
                }
                if (nextId > 0)
                {
                    if (!CanAfford("charm", System.Math.Max(1, charmCost), c.luong, c.luongKhoa, prof.MinGemKeep, nowMs, out _, out _))
                    {
                        AbortTrip("charm", nowMs, 60000L);
                        return false;
                    }
                    if (CheckStuckClicks("charm", System.Math.Max(1, charmCost), prof, bridge, nowMs)) return false;
                    if (nowMs - lastClickAt >= 1200L)
                    {
                        lastClickAt = nowMs;
                        RecordClick(System.Math.Max(1, charmCost), c);
                        PendingClientInput = "1";
                        PendingClientInputAt = nowMs + 300L;
                        Service.gI().buyItem(1, nextId, 0);
                    }
                    status = $"Mua BÃ¹a [{nextId}]";
                    return true;
                }
            }
            string dur = prof.CharmDuration == "1m" ? "1thang" : (prof.CharmDuration == "8h" ? "8gio" : "1gio");
            status = "Má»Ÿ Shop BÃ¹a Háº¡t MÃ­t";
            OpenMenuSelect(npcId, new[] { dur, "cuahang", "ok" }, nowMs);
            return true;
        }

        private bool TickGetTitle(SkhProfile prof, long nowMs, SkhBridge bridge, out string status)
        {
            Char c = Char.myCharz();
            if (c != null && HasInBag(c, SkhLootFilter.ItemTitleFastHand))
            {
                CloseUi();
                if (nowMs - lastClickAt >= 1000L) { lastClickAt = nowMs; UseBagItem(SkhLootFilter.ItemTitleFastHand); }
                TitleName = "Tay nhanh hÆ¡n nÃ£o";
                TitleExpiryMs = nowMs + 7L * 86400000L;
                AbortTrip("title", nowMs, 1800000L);
                status = "ÄÃ£ Ä‘eo danh hiá»‡u [1673]";
                return false;
            }
            if (!GoToNpcMap(5, 39, new[] { "santa", "satan", "noel" }, nowMs, out int npcId, out status)) return true;

            if (titlePhase == 2)
            {
                CloseUi();
                int rem = CountBagItem(c, SkhLootFilter.ItemLoaLvt);
                if (rem <= 0) { titlePhase = 3; status = "Xong Loa -> mua DH"; return true; }
                if (nowMs - lastLoaUseAt >= 1700L)
                {
                    lastLoaUseAt = nowMs;
                    PendingClientInput = "hihi" + (titleLoaSeq++);
                    PendingClientInputAt = nowMs + 350L;
                    UseBagItem(SkhLootFilter.ItemLoaLvt);
                }
                status = $"DÃ¹ng Loa LVT (cÃ²n {rem})";
                return true;
            }
            if (titlePhase == 1)
            {
                int have = CountBagItem(c, SkhLootFilter.ItemLoaLvt);
                if (have >= titleNeedLoa) { CloseUi(); titlePhase = 2; status = "Äá»§ Loa -> dÃ¹ng Loa"; return true; }
                if (GameCanvas.panel != null && GameCanvas.panel.isShow && ShopHasItem(SkhLootFilter.ItemLoaLvt))
                {
                    if (nowMs - lastClickAt >= 1100L)
                    {
                        lastClickAt = nowMs;
                        RecordClick(15, c);
                        PendingClientInput = "1";
                        PendingClientInputAt = nowMs + 300L;
                        Service.gI().buyItem(1, SkhLootFilter.ItemLoaLvt, 0);
                    }
                    status = $"Mua Loa [{SkhLootFilter.ItemLoaLvt}] ({have}/{titleNeedLoa})";
                    return true;
                }
                OpenMenuSelect(npcId, new[] { "cuahang" }, nowMs);
                status = "Má»Ÿ Santa mua Loa";
                return true;
            }
            // Phase 0 or 3: Santa -> Danh hiá»‡u
            if (GameCanvas.panel != null && GameCanvas.panel.isShow && c?.arrItemShop != null)
            {
                if (ShopHasItem(SkhLootFilter.ItemTitleFastHand))
                {
                    if (titlePhase == 0)
                    {
                        int pct = FindTitleProgress(c);
                        if (pct >= 100) titlePhase = 3;
                        else { titleNeedLoa = System.Math.Max(1, 10 - (pct / 10)); CloseUi(); titlePhase = CountBagItem(c, SkhLootFilter.ItemLoaLvt) >= titleNeedLoa ? 2 : 1; }
                        status = $"Tiáº¿n Ä‘á»™ DH: {pct}%";
                        return true;
                    }
                    if (nowMs - lastClickAt >= 1500L)
                    {
                        lastClickAt = nowMs;
                        RecordClick(2, c);
                        PendingClientInput = "1";
                        PendingClientInputAt = nowMs + 350L;
                        Service.gI().buyItem(1, SkhLootFilter.ItemTitleFastHand, 0);
                    }
                    status = "KÃ­ch hoáº¡t danh hiá»‡u [1673]";
                    return true;
                }
            }
            OpenMenuSelect(npcId, new[] { "danhhieu" }, nowMs);
            status = "Má»Ÿ Danh hiá»‡u Santa";
            return true;
        }

        private void RecordClick(int price, Char c)
        {
            int tot = c != null ? (c.luong + c.luongKhoa) : 0;
            if (ActiveKind == "goldbar")
            {
                long xu = c != null ? c.xu : 0;
                if (buyClicks == 0 || (goldBeforeClick > 0 && xu < goldBeforeClick)) { goldBeforeClick = xu; buyClicks = 1; }
                else buyClicks++;
            }
            else
            {
                if (buyClicks == 0 || (walletBeforeClick >= 0 && tot < walletBeforeClick)) { walletBeforeClick = tot; buyClicks = 1; }
                else buyClicks++;
            }
            lastAttemptPrice = System.Math.Max(1, price);
        }

        private bool CheckStuckClicks(string kind, int price, SkhProfile prof, SkhBridge bridge, long nowMs)
        {
            if (buyClicks < 3) return false;
            Char c = Char.myCharz();
            if (kind == "goldbar")
            {
                if (c != null && goldBeforeClick > 0 && c.xu < goldBeforeClick) { buyClicks = 0; goldBeforeClick = c.xu; return false; }
                AbortTrip("goldbar", nowMs, 300000L);
                return true;
            }
            int tot = c != null ? (c.luong + c.luongKhoa) : 0;
            if (walletBeforeClick >= 0 && tot < walletBeforeClick) { buyClicks = 0; walletBeforeClick = tot; return false; }
            int g = c != null ? c.luong : 0;
            int p = c != null ? c.luongKhoa : 0;
            bool greenSuspect = (g + p - (prof?.MinGemKeep ?? 5)) >= price && (g - (prof?.MinGemKeep ?? 5)) < price;
            LockInsufficient(kind, price, greenSuspect, false, g, p, prof?.MinGemKeep ?? 5, nowMs);
            NotifyLowGem(bridge, nowMs, $"Dá»«ng mua {kind} sau 3 láº§n thá»­ -> vá» bÃ£i Ä‘Ã¡nh thÆ°á»ng");
            AbortTrip(kind, nowMs, 120000L);
            return true;
        }

        private void NotifyLowGem(SkhBridge bridge, long nowMs, string msg)
        {
            if (nowMs - lastLowGemNotifyAt >= 600000L)
            {
                lastLowGemNotifyAt = nowMs;
                bridge?.SendEvent("low_gem", msg);
            }
        }

        private void OpenMenuSelect(int npcId, string[] foldedHints, long nowMs)
        {
            if (GameCanvas.menu == null || !GameCanvas.menu.showMenu)
            {
                if (nowMs - lastMenuAt >= 1300L) { lastMenuAt = nowMs; Service.gI().openMenu(npcId); }
                return;
            }
            if (nowMs - lastMenuAt < 900L) return;
            lastMenuAt = nowMs;
            int idx = GameOps.FindMenuIndexContains(foldedHints);
            if (idx >= 0) GameOps.SelectMenuIndex(idx);
        }

        private static bool ShopHasItem(int tid)
        {
            var shops = Char.myCharz()?.arrItemShop;
            if (shops == null) return false;
            for (int t = 0; t < shops.Length; t++)
                if (shops[t] != null)
                    for (int i = 0; i < shops[t].Length; i++)
                        if (shops[t][i]?.template?.id == tid) return true;
            return false;
        }

        private static int FindNextCharmToBuy(Char c, SkhProfile prof, out int price, out int minRem)
        {
            price = 0; minRem = int.MaxValue;
            var shops = c?.arrItemShop;
            if (shops == null || shops.Length == 0 || shops[0] == null) return -2;
            bool foundCharm = false;
            for (int i = 0; i < shops[0].Length; i++)
            {
                Item it = shops[0][i];
                if (it?.template == null) continue;
                int tid = it.template.id;
                if ((tid >= 213 && tid <= 219) || tid == 671 || tid == 672) foundCharm = true;
                if (!prof.CharmIDs.Contains(tid)) continue;
                bool active = false; int rem = 0;
                if (it.itemOption != null)
                {
                    for (int j = 0; j < it.itemOption.Length; j++)
                    {
                        var o = it.itemOption[j];
                        if (o?.optionTemplate?.name != null && o.optionTemplate.name.Contains("CÃ²n"))
                        {
                            active = true;
                            int oid = o.optionTemplate.id;
                            if (oid == 63 || oid == 93) rem += System.Math.Max(1, o.param) * 1440;
                            else if (oid == 64 || oid == 252) rem += System.Math.Max(1, o.param) * 60;
                            else rem += System.Math.Max(1, o.param);
                        }
                    }
                }
                if (active) { if (rem > 0 && rem < minRem) minRem = rem; continue; }
                price = ExtractGemCost(it);
                return tid;
            }
            if (!foundCharm) return -2;
            if (minRem == int.MaxValue) minRem = 60;
            return -1;
        }

        private static int FindTitleProgress(Char c)
        {
            var shops = c?.arrItemShop;
            if (shops == null) return 0;
            if (shops.Length > 1 && shops[1] != null)
                for (int i = 0; i < shops[1].Length; i++)
                    if (shops[1][i]?.template?.id == SkhLootFilter.ItemTitleFastHand) return 100;
            if (shops.Length > 0 && shops[0] != null)
                for (int i = 0; i < shops[0].Length; i++)
                {
                    Item it = shops[0][i];
                    if (it?.template?.id != SkhLootFilter.ItemTitleFastHand || it.itemOption == null) continue;
                    for (int j = 0; j < it.itemOption.Length; j++)
                        if (it.itemOption[j]?.optionTemplate?.id == 220) return it.itemOption[j].param;
                }
            return 0;
        }

        public static void CloseUi()
        {
            try { if (GameCanvas.panel != null && GameCanvas.panel.isShow) GameCanvas.panel.hide(); } catch { }
            try { if (GameCanvas.menu != null && GameCanvas.menu.showMenu) GameCanvas.menu.doCloseMenu(); } catch { }
            try { ChatPopup.currChatPopup = null; } catch { }
        }

        public static Npc FindNpc(short fallbackId, params string[] foldedKeywords)
        {
            if (GameScr.vNpc != null && foldedKeywords != null)
            {
                for (int i = 0; i < GameScr.vNpc.size(); i++)
                {
                    if (GameScr.vNpc.elementAt(i) is Npc n && n.template != null)
                    {
                        string fn = ModConfig.Fold(n.template.name ?? "");
                        for (int k = 0; k < foldedKeywords.Length; k++)
                            if (!string.IsNullOrEmpty(foldedKeywords[k]) && fn.Contains(foldedKeywords[k], StringComparison.Ordinal))
                                return n;
                    }
                }
            }
            return GameScr.findNPCInMap(fallbackId);
        }

        public static int BagFree(Char c)
        {
            if (c?.arrItemBag == null) return 0;
            int n = 0;
            for (int i = 0; i < c.arrItemBag.Length; i++) if (c.arrItemBag[i] == null) n++;
            return n;
        }

        public static bool HasInBag(Char c, int tid)
        {
            if (c?.arrItemBag == null) return false;
            for (int i = 0; i < c.arrItemBag.Length; i++) if (c.arrItemBag[i]?.template?.id == tid) return true;
            return false;
        }

        public static int CountBagItem(Char c, int tid)
        {
            if (c?.arrItemBag == null) return 0;
            int tot = 0;
            for (int i = 0; i < c.arrItemBag.Length; i++)
                if (c.arrItemBag[i]?.template?.id == tid) tot += System.Math.Max(1, c.arrItemBag[i].quantity);
            return tot;
        }

        public static void UseBagItem(int tid)
        {
            var bag = Char.myCharz()?.arrItemBag;
            if (bag == null) return;
            for (int i = 0; i < bag.Length; i++)
            {
                if (bag[i]?.template?.id == tid)
                {
                    sbyte idx = (sbyte)(bag[i].indexUI >= 0 ? bag[i].indexUI : i);
                    Service.gI().useItem(0, 1, idx, -1);
                    return;
                }
            }
        }
    }
}
