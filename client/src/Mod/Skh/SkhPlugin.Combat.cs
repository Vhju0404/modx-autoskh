using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mod.Core;
using ModKit;

namespace Mod.Skh
{
    public sealed partial class SkhPlugin
    {
        private void TickSurvivalAndConsumables(Char me, long nowMs)
        {
            if (profile.AutoBeanHP > 0 && me.cHPFull > 0 && (me.cHP * 100 / me.cHPFull) <= profile.AutoBeanHP)
                GameOps.UseBean();
            else if (profile.AutoBeanMP > 0 && me.cMPFull > 0 && (me.cMP * 100 / me.cMPFull) <= profile.AutoBeanMP)
                GameOps.UseBean();

            if (profile.AutoPurpleGrape > 0 && me.cMaxStamina > 0 && (me.cStamina * 100 / me.cMaxStamina) <= profile.AutoPurpleGrape && nowMs - lastGrapeUseAt >= 2500L)
            {
                if (SkhShopAndTitle.HasInBag(me, 211)) { lastGrapeUseAt = nowMs; SkhShopAndTitle.UseBagItem(211); }
                else if (SkhShopAndTitle.HasInBag(me, 212)) { lastGrapeUseAt = nowMs; SkhShopAndTitle.UseBagItem(212); }
            }

            if (profile.AutoAskClanBean && me.clan != null && nowMs - lastAskClanAt >= 305000L)
            {
                lastAskClanAt = nowMs;
                Service.gI().clanMessage(1, "", -1);
            }

            if (profile.IsTDLTMode && !ItemTime.isExistItem(SkhLootFilter.IconTdlt) && GetTdltMinutes(me) > 0 && nowMs - lastTdltUseAt >= 4000L)
            {
                lastTdltUseAt = nowMs;
                UseAnyTdlt(me);
            }
            if (profile.AutoBuyLuckyGrass && !ItemTime.isExistItem(SkhLootFilter.IconClover) && SkhShopAndTitle.HasInBag(me, SkhLootFilter.ItemClover) && nowMs - lastCloverUseAt >= 4000L)
            {
                lastCloverUseAt = nowMs;
                SkhShopAndTitle.UseBagItem(SkhLootFilter.ItemClover);
            }
            if (profile.AutoUpPotential && nowMs - lastUpPotAt >= 1200L)
            {
                long tn = me.cTiemNang;
                if (profile.TargetHP > 0 && me.cHPGoc < profile.TargetHP && tn >= 10L * (2L * (me.cHPGoc + 1000) + 180) / 2)
                { lastUpPotAt = nowMs; Service.gI().upPotential(0, 10); }
                else if (profile.TargetKI > 0 && me.cMPGoc < profile.TargetKI && tn >= 10L * (2L * (me.cMPGoc + 1000) + 180) / 2)
                { lastUpPotAt = nowMs; Service.gI().upPotential(1, 10); }
                else if (profile.TargetSD > 0 && me.cDamGoc < profile.TargetSD && tn >= 10L * (2L * me.cDamGoc + 9) / 2 * System.Math.Max(1, (int)me.expForOneAdd))
                { lastUpPotAt = nowMs; Service.gI().upPotential(2, 10); }
            }
        }

        private void TickStoreAtHome(long nowMs)
        {
            if (storeStartAt == 0) storeStartAt = nowMs;
            if (nowMs - storeStartAt > 45000L) { isStoreMode = false; storeCdUntil = nowMs + 120000L; SkhShopAndTitle.CloseUi(); return; }
            if (IsInPrivateMap())
            {
                if (nowMs - lastTicketUseAt >= 3000L) { lastTicketUseAt = nowMs; SkhShopAndTitle.UseBagItem(1825); }
                fsmState = "STORE"; statusText = "Rá»i map riÃªng vá» nhÃ  cáº¥t Ä‘á»“"; return;
            }
            int home = MyHome();
            if (TileMap.mapID != home)
            {
                if (!MapRouter.Instance.IsBusy || MapRouter.Instance.TargetMapId != home) MapRouter.Instance.GoTo(home);
                fsmState = "STORE"; statusText = "Vá» nhÃ  cáº¥t Ä‘á»“ SKH/Sao"; return;
            }
            if (IsBoxFull()) { HandleBoxFull(nowMs); return; }
            if (nowMs - lastBagOpAt < 650L) return;
            var bag = Char.myCharz()?.arrItemBag;
            filter.Prune(bag);
            if (bag != null)
            {
                for (int i = bag.Length - 1; i >= 0; i--)
                {
                    Item it = bag[i];
                    if (it != null && filter.ShouldStore(it, i, profile))
                    {
                        lastBagOpAt = nowMs;
                        sbyte idx = (sbyte)(it.indexUI >= 0 ? it.indexUI : i);
                        filter.RecordStoreAttempt(it, i);
                        Service.gI().getItem(1, idx);
                        fsmState = "STORE"; statusText = "Cáº¥t rÆ°Æ¡ng: " + (it.template?.name ?? "");
                        return;
                    }
                }
            }
            isStoreMode = false;
            fsmState = "TRAVEL"; statusText = "Cáº¥t rÆ°Æ¡ng xong";
        }

        private void TickExitHome(long nowMs)
        {
            if (homeEnteredAt == 0) homeEnteredAt = nowMs;
            fsmState = "TRAVEL"; statusText = "Thu Ä‘áº­u & ra khá»i nhÃ ";
            bool hasPeas = GameScr.gI()?.magicTree != null && GameScr.gI().magicTree.currPeas > 0 && !GameScr.gI().magicTree.isUpdateTree;
            if (SkhShopAndTitle.BagFree(Char.myCharz()) > 0 && hasPeas && nowMs - lastHomeHarvestAt >= 800L)
            {
                lastHomeHarvestAt = nowMs;
                Service.gI().openMenu(4);
                Service.gI().confirmMenu(4, 0);
                if (nowMs - homeEnteredAt < 1800L) return;
            }
            if (nowMs - lastHomeExitAt >= 700L)
            {
                lastHomeExitAt = nowMs;
                Service.gI().getMapOffline();
            }
        }

        private void TickSellTrash(long nowMs)
        {
            if (sellStartAt == 0) sellStartAt = nowMs;
            if (nowMs - sellStartAt > 45000L) { isSellMode = false; sellCdUntil = nowMs + 120000L; SkhShopAndTitle.CloseUi(); return; }
            if (IsInPrivateMap())
            {
                if (nowMs - lastTicketUseAt >= 3000L) { lastTicketUseAt = nowMs; SkhShopAndTitle.UseBagItem(1825); }
                fsmState = "SELL"; statusText = "Rá»i map riÃªng bÃ¡n rÃ¡c"; return;
            }
            int sellMap = (Char.myCharz()?.cgender ?? 0) + 24;
            if (TileMap.mapID != sellMap)
            {
                if (!MapRouter.Instance.IsBusy || MapRouter.Instance.TargetMapId != sellMap) MapRouter.Instance.GoTo(sellMap);
                fsmState = "SELL"; statusText = $"Tá»›i Map {sellMap} bÃ¡n rÃ¡c"; return;
            }
            Npc npc = SkhShopAndTitle.FindNpc(16, "dende", "appule", "bunma");
            int npcId = npc?.template?.npcTemplateId ?? 16;
            Char me = Char.myCharz();
            if (npc != null && me != null && System.Math.Abs(npc.cx - me.cx) > 36)
            {
                GameOps.MoveToward(npc.cx, npc.cy, 180, snapFloor: true);
                fsmState = "SELL"; statusText = "Tá»›i NPC bÃ¡n rÃ¡c"; return;
            }
            if (GameCanvas.panel != null && GameCanvas.panel.isShow && me?.arrItemShop != null)
            {
                if (nowMs - lastBagOpAt < 650L) return;
                filter.Prune(me.arrItemBag);
                if (me.arrItemBag != null)
                {
                    for (int i = me.arrItemBag.Length - 1; i >= 0; i--)
                    {
                        Item it = me.arrItemBag[i];
                        if (it != null && filter.ShouldSell(it, i, profile))
                        {
                            lastBagOpAt = nowMs;
                            short idx = (short)(it.indexUI >= 0 ? it.indexUI : i);
                            filter.RecordSellAttempt(it, i);
                            Service.gI().saleItem(0, 1, idx);
                            Service.gI().saleItem(1, 1, idx);
                            fsmState = "SELL"; statusText = "BÃ¡n rÃ¡c: " + (it.template?.name ?? "");
                            return;
                        }
                    }
                }
                isSellMode = false;
                SkhShopAndTitle.CloseUi();
                fsmState = "TRAVEL"; statusText = "ÄÃ£ bÃ¡n sáº¡ch rÃ¡c";
                return;
            }
            if (GameCanvas.menu == null || !GameCanvas.menu.showMenu)
            {
                if (nowMs - lastBagOpAt >= 1200L) { lastBagOpAt = nowMs; Service.gI().openMenu(npcId); }
            }
            else
            {
                int idx = GameOps.FindMenuIndexContains("cuahang", "shop", "ok");
                if (idx >= 0) GameOps.SelectMenuIndex(idx);
            }
        }

        private bool TickZoneSelection(long nowMs)
        {
            if (manualZonePending)
            {
                if (manualZoneId >= 0)
                {
                    if (TileMap.zoneID == manualZoneId) { manualZonePending = false; return false; }
                    if (nowMs - lastZoneReqAt >= 4000L)
                    {
                        lastZoneReqAt = nowMs;
                        Service.gI().requestChangeZone(manualZoneId, -1);
                        manualZonePending = false;
                        lastExpMs = nowMs;
                    }
                    fsmState = "ZONE"; statusText = $"Äá»•i sang K{manualZoneId}"; return true;
                }
                manualZonePending = false;
                AskZoneList(nowMs, "QuÃ©t khu váº¯ng...");
                return true;
            }

            bool isFixed = overrideZoneMode == "fixed" || (overrideZoneMode == "profile" && profile.ZoneStrategy == "fixed");
            if (isFixed)
            {
                int fz = overrideZoneMode == "fixed" ? overrideZoneId : profile.FixedZoneID;
                if (TileMap.zoneID != fz && CanChangeZone(nowMs))
                {
                    lastZoneReqAt = nowMs;
                    Service.gI().requestChangeZone(fz, -1);
                    lastExpMs = nowMs;
                    fsmState = "ZONE"; statusText = $"VÃ o K{fz}"; return true;
                }
                return false;
            }

            int others = CountOtherPlayers();
            if (profile.MaxPlayersInZone > 0 && others >= profile.MaxPlayersInZone && CanChangeZone(nowMs))
                AskZoneList(nowMs, $"Khu Ä‘Ã´ng ({others + 1} ng) -> Ä‘á»•i khu váº¯ng");
            return false;
        }

        private void TickCombatAndPick(Char me, long nowMs, string farmNote)
        {
            fsmState = "FARM";
            statusText = farmNote;
            ModHost.HudStatus = farmNote;

            // 1. Nháº·t Ä‘á»“ SKH / trang bá»‹ / váº­t pháº©m Ä‘Æ°á»£c cáº¥u hÃ¬nh
            if (GameScr.vItemMap != null && nowMs - lastPickAt >= 450L)
            {
                for (int i = 0; i < GameScr.vItemMap.size(); i++)
                {
                    if (GameScr.vItemMap.elementAt(i) is not ItemMap im || im.template == null) continue;
                    if (im.playerId != -1 && im.playerId != me.charID) continue;
                    bool want = profile.PickAll || (im.template.type >= 0 && im.template.type <= 4) ||
                                (profile.PickItemIDs != null && profile.PickItemIDs.Contains(im.template.id));
                    if (!want) continue;
                    if (System.Math.Abs(me.cx - im.x) > 55 || System.Math.Abs(me.cy - im.y) > 55)
                        GameOps.MoveToward(im.x, im.y, 180, snapFloor: true);
                    lastPickAt = nowMs;
                    Service.gI().pickItem(im.itemMapID);
                    return;
                }
            }

            // 2. Chá»n quÃ¡i sá»‘ng gáº§n nháº¥t vÃ  Ä‘Ã¡nh
            Mob best = null;
            int bestDist = int.MaxValue;
            if (GameScr.vMob != null)
            {
                for (int i = 0; i < GameScr.vMob.size(); i++)
                {
                    if (GameScr.vMob.elementAt(i) is not Mob m || m.status == 0 || m.status == 1 || m.hp <= 0 || m.isMobMe) continue;
                    int d = System.Math.Abs(m.x - me.cx) + System.Math.Abs(m.y - me.cy);
                    if (d < bestDist) { bestDist = d; best = m; }
                }
            }
            if (best == null) return;
            targetMobName = best.getTemplate()?.name ?? $"Mob#{best.templateId}";

            bool tdltActive = ItemTime.isExistItem(SkhLootFilter.IconTdlt);
            if (!tdltActive || profile.TeleToMobTDLT)
            {
                if (System.Math.Abs(me.cx - best.x) > 48 || System.Math.Abs(me.cy - best.y) > 48)
                {
                    GameOps.MoveToward(best.x, best.y, 180, snapFloor: true);
                    return;
                }
            }

            Skill sk = SelectAttackSkill(me);
            if (sk?.template != null) activeSkillName = sk.template.name ?? "";
            if (nowMs - lastAttackAt >= 320L)
            {
                lastAttackAt = nowMs;
                if (sk?.template != null && me.myskill != sk) Service.gI().selectSkill(sk.template.id);
                var vm = new MyVector();
                vm.addElement(best);
                Service.gI().sendPlayerAttack(vm, new MyVector(), 1);
            }
        }

        private Skill SelectAttackSkill(Char me)
        {
            if (me?.vSkill == null || me.vSkill.size() == 0) return me?.myskill;
            if (profile.AttackSkillMode == "punch_only" && me.nClass?.skillTemplates != null && me.nClass.skillTemplates.Length > 0)
            {
                Skill s0 = me.getSkill(me.nClass.skillTemplates[0]);
                if (s0 != null) return s0;
            }
            for (int i = 0; i < me.vSkill.size(); i++)
            {
                if (me.vSkill.elementAt(i) is Skill s && s.template != null && (s.template.type == 1 || s.template.type == 2))
                    return s;
            }
            return me.myskill;
        }

        private void CheckNoExpWatchdog(long nowMs, bool allowZoneSwitch)
        {
            if (lastExpMs == 0) lastExpMs = nowMs;
            long idleSec = (nowMs - lastExpMs) / 1000L;
            int switchSec = profile.NoExpSwitchSec > 0 ? profile.NoExpSwitchSec : (profile.IsPrivateTicketMode && !IsInPrivateMap() ? 40 : 0);
            if (allowZoneSwitch && switchSec > 0 && !hasSwitchedNoExp && idleSec >= switchSec)
            {
                hasSwitchedNoExp = true;
                AskZoneList(nowMs, $"{idleSec}s khÃ´ng nháº£y TN -> Ä‘á»•i khu váº¯ng");
                bridge.SendEvent("stuck", $"{idleSec}s khÃ´ng nháº£y TN -> tá»± Ä‘á»•i khu váº¯ng");
                return;
            }
            int restartSec = profile.NoExpRestartSec >= 40 ? profile.NoExpRestartSec : 95;
            if (idleSec >= restartSec)
            {
                bridge.SendEvent("stuck", $"{idleSec}s khÃ´ng nháº£y TN -> thoÃ¡t tab má»Ÿ láº¡i");
                Environment.Exit(0);
            }
        }

    }
}
