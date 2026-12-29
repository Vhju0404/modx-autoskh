using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mod.Core;
using ModKit;

namespace Mod.Skh
{
    /// <summary>
    /// Plugin clean-room Auto Up Set KÃ­ch Hoáº¡t (SKH) cháº¡y trÃªn ná»n NRO v250 (.NET 10 Win32).
    /// PhÃ¢n táº§ng ControlLease: Critical > Survival > Navigation > Task, khÃ´ng xung Ä‘á»™t vá»›i MapRouter/SurvivalGuard.
    /// </summary>
    public sealed partial class SkhPlugin : ModPluginBase
    {
        public static readonly SkhPlugin Instance = new SkhPlugin();
        private const string LeaseTask = "skh.task";
        private static readonly Regex DeadlineRx = new Regex(@"(\d{4})/(\d{1,2})/(\d{1,2})[^0-9]+(\d{1,2}):(\d{2})(?::(\d{2}))?");

        private readonly SkhBridge bridge = new SkhBridge();
        private readonly SkhLootFilter filter = new SkhLootFilter();
        private readonly SkhShopAndTitle shop = new SkhShopAndTitle();
        private readonly Dictionary<int, long> recentZones = new Dictionary<int, long>();
        private readonly long[] expHitRing = new long[128];

        private SkhProfile profile = new SkhProfile();
        private int overrideMapId = -1;
        private string overrideZoneMode = "profile";
        private int overrideZoneId;
        private int expHitHead;
        private int expHitTotal;
        private long lastExpMs;
        private long lastPowerSeen;
        private long mapEnteredAt;
        private int lastTrackedMap = -1;
        private long deadSinceAt;
        private long lastReturnDeadAt;
        private long lastBagOpAt;
        private long lastAttackAt;
        private long lastPickAt;
        private long lastZoneReqAt;
        private long lastZoneAskAt;
        private long lastAskClanAt;
        private long lastUpPotAt;
        private long lastTdltUseAt;
        private long lastCloverUseAt;
        private long lastGrapeUseAt;
        private long lastTicketUseAt;
        private long lastTelemetryAt;
        private long homeEnteredAt;
        private long lastHomeHarvestAt;
        private long lastHomeExitAt;
        private long storeStartAt;
        private long storeCdUntil;
        private long sellStartAt;
        private long sellCdUntil;
        private long setDeadlineMs;
        private bool isStoreMode;
        private bool isSellMode;
        private bool isBoxDoneStop;
        private bool notifiedBoxFull;
        private bool isPetProtect;
        private bool waitingZoneCb;
        private bool manualZonePending;
        private int manualZoneId = -1;
        private bool hasSwitchedNoExp;
        private string fsmState = "LOGIN";
        private string statusText = "Äang khá»Ÿi Ä‘á»™ng...";
        private string targetMobName = "";
        private string activeSkillName = "";
        private string pendingCaptchaReqId = "";
        private bool aiCaptchaAnswered;
        private bool privacyMode;

        public override string Name => "Mod.Skh";

        public override void OnInit(Win32Host host)
        {
            string pFile = ModConfig.GetExtra("profileFile");
            if (!string.IsNullOrEmpty(pFile)) ApplyProfile(SkhProfile.LoadFromFile(pFile));
            overrideMapId = ModConfig.ParseInt(ModConfig.GetExtra("mapId"), -1);
            overrideZoneMode = ModConfig.GetExtra("zoneMode", "profile");
            overrideZoneId = ModConfig.ParseInt(ModConfig.GetExtra("zoneId"), 0);
            if (long.TryParse(ModConfig.GetExtra("titleExpiry"), out long expMs) && expMs > 0) shop.TitleExpiryMs = expMs;

            if (ModConfig.IpcPort > 0 && ModConfig.GetExtraBool("customIpc", false))
                bridge.Start(ModConfig.IpcPort, ModConfig.AccountId, ModConfig.Username);
        }

        public override void OnShutdown() => bridge.Stop();

        public override void OnDisconnected(bool isMainSession)
        {
            if (!isMainSession) return;
            aiCaptchaAnswered = false;
            shop.ResetAll();
            isStoreMode = false;
            isSellMode = false;
            isPetProtect = false;
            waitingZoneCb = false;
            deadSinceAt = 0;
            fsmState = "LOGIN";
            statusText = "Máº¥t káº¿t ná»‘i â€” Ä‘ang vÃ o láº¡i...";
        }

        public override void OnMapLoaded(int mapId, int zoneId)
        {
            long now = Environment.TickCount64;
            lastTrackedMap = mapId;
            mapEnteredAt = now;
            waitingZoneCb = false;
            hasSwitchedNoExp = false;
            recentZones.Clear();
            homeEnteredAt = mapId == MyHome() ? now : 0;
            lastExpMs = now;
        }

        public override void OnZoneListReceived()
        {
            if (!waitingZoneCb) return;
            waitingZoneCb = false;
            long now = Environment.TickCount64;
            if (now - mapEnteredAt < 8000L || now - lastZoneReqAt < 10000L) return;
            int best = PickBestEmptyZone(now, excludeCurrent: true);
            if (best >= 0 && best != TileMap.zoneID)
            {
                lastZoneReqAt = now;
                Service.gI().requestChangeZone(best, -1);
                lastExpMs = now;
                fsmState = "ZONE";
                statusText = $"Äá»•i sang khu váº¯ng K{best}";
            }
        }

        public override void OnShopReceived(sbyte shopType)
        {
            shop.LearnFromOpenShop(profile, Environment.TickCount64);
        }

        public override void OnCaptchaImage(byte[] pngBytes, string challenge)
        {
            aiCaptchaAnswered = false;
            if (bridge.IsConnected && pngBytes != null && pngBytes.Length > 0)
                pendingCaptchaReqId = bridge.SendCaptcha(pngBytes, challenge ?? "");
        }

        public override void OnCaptchaExploded()
        {
            if (aiCaptchaAnswered)
            {
                aiCaptchaAnswered = false;
                if (bridge != null && bridge.IsConnected)
                    bridge.SendEvent("captcha_result", "ok");
            }
        }

        public override void OnClientInput(string title, TField[] fields)
        {
            if (fields == null || fields.Length == 0 || string.IsNullOrEmpty(shop.PendingClientInput)) return;
            long now = Environment.TickCount64;
            if (now < shop.PendingClientInputAt) return;
            fields[0].setText(shop.PendingClientInput);
            shop.PendingClientInput = "";
            Service.gI().sendClientInput(fields);
        }

        public override void OnServerInfo(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            long now = Environment.TickCount64;
            shop.OnServerShopText(text, profile, bridge, now);
            string low = ModConfig.Fold(text);

            if (low.Contains("tiemnang") || low.Contains("potential") || low.Contains("gioihansucmanh"))
                RecordExpHit(now);
            if (low.Contains("kichhoat")) ParseSetDeadline(text);
            if (low.Contains("1otrong") || low.Contains("trangdaday") || low.Contains("hanhtrangdaday"))
            {
                if (profile.AutoStoreHouse && CountToStore() > 0 && !IsBoxFull()) isStoreMode = true;
                else if (profile.AutoSellTrash && CountToSell() > 0) isSellMode = true;
            }
            if (low.Contains("khongtheban")) filter.MarkLastSellRejected();
            else if (isStoreMode && (low.Contains("ruongdaday") || low.Contains("ruongdodaday") || low.Contains("ruongkhongcon")))
                HandleBoxFull(now);
            else if (isStoreMode && low.Contains("khongthecat")) filter.MarkLastStoreRejected();

            if (low.Contains("danhhieudangduocsudung") || low.Contains("sudungdanhhieu") || low.Contains("nhandanhhieu"))
            {
                shop.TitleName = "Tay nhanh hÆ¡n nÃ£o";
                shop.TitleExpiryMs = now + 7L * 86400000L;
                if (shop.ActiveKind == "title")
                {
                    bridge.SendEvent("title_acquired", "ÄÃ£ xÃ¡c nháº­n danh hiá»‡u Tay nhanh hÆ¡n nÃ£o (+20% MM)");
                    shop.AbortTrip("title", now, 1800000L);
                }
            }
        }

        public override void OnDialog(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            shop.OnServerShopText(text, profile, bridge, Environment.TickCount64);
        }

        public override void OnTick(int frameTick, long nowMs)
        {
            bridge.PumpInbound(cmd => HandleInboundCommand(cmd, nowMs));

            if (nowMs - lastTelemetryAt >= 2000L)
            {
                lastTelemetryAt = nowMs;
                PushTelemetry(nowMs);
            }

            if (ModConfig.Paused) { fsmState = "PAUSED"; statusText = "ÄÃ£ táº¡m dá»«ng"; return; }
            if (!GameOps.InGame)
            {
                fsmState = "LOGIN";
                statusText = ModHost.HudStatus;
                return;
            }

            Char me = GameOps.Me;
            if (me == null) return;
            if (me.cPower > lastPowerSeen)
            {
                if (lastPowerSeen > 0) RecordExpHit(nowMs);
                lastPowerSeen = me.cPower;
            }
            if (TileMap.mapID != lastTrackedMap) OnMapLoaded(TileMap.mapID, TileMap.zoneID);

            if (isBoxDoneStop)
            {
                if (profile.OnBoxFull != "stop_at_home" || !IsBoxFull()) isBoxDoneStop = false;
                else { fsmState = "DONE"; statusText = "Full rÆ°Æ¡ng â€” Ä‘á»©ng nhÃ  chá»"; return; }
            }

            TickSurvivalAndConsumables(me, nowMs);
            if (me.meDead || me.cHP <= 0)
            {
                if (deadSinceAt == 0) deadSinceAt = nowMs;
                else if (nowMs - deadSinceAt > 25000L)
                {
                    bridge.SendEvent("stuck", "Cháº¿t káº¹t > 25s -> thoÃ¡t tab má»Ÿ láº¡i");
                    Environment.Exit(0);
                    return;
                }
                fsmState = "DEAD";
                statusText = "Cháº¿t â€” Ä‘ang vá» nhÃ ";
                if (nowMs - lastReturnDeadAt >= 2000L) { lastReturnDeadAt = nowMs; Service.gI().returnTownFromDead(); }
                return;
            }
            deadSinceAt = 0;

            if (!ControlLease.TryAcquire(LeaseTask, LeaseTier.Task, 1500, nowMs)) return;

            // P2: Store SKH/Star at Home
            if (profile.AutoStoreHouse && nowMs >= storeCdUntil && CountToStore() > 0)
            {
                if (!IsBoxFull() || profile.OnBoxFull == "mark_done_rotate" || profile.OnBoxFull == "stop_at_home")
                    isStoreMode = true;
                else if (!notifiedBoxFull)
                {
                    notifiedBoxFull = true;
                    bridge.SendEvent("info", $"RÆ°Æ¡ng nhÃ  Ä‘áº§y ({BoxUsed()}/{BoxMax()}) â€” tiáº¿p tá»¥c Ä‘Ã¡nh (hÃ nh trang áº©n)");
                }
            }
            if (isStoreMode) { TickStoreAtHome(nowMs); return; }
            storeStartAt = 0;

            if (TileMap.mapID == MyHome()) { TickExitHome(nowMs); return; }

            // P3: Sell trash at space station
            if (profile.AutoSellTrash && nowMs >= sellCdUntil && SkhShopAndTitle.BagFree(me) <= 1 && CountToSell() > 0)
                isSellMode = true;
            if (isSellMode) { TickSellTrash(nowMs); return; }
            sellStartAt = 0;

            // P4: Auto buy trips (GoldBar / TDLT / LuckyGrass / PrivateTicket / Title / Charm)
            bool inPriv = IsInPrivateMap();
            bool hasTitle = IsFastHandTitleActive(nowMs);
            shop.EvaluateTrigger(profile, nowMs, inPriv, GameScr.isNewMember == 1, GetTdltMinutes(me),
                ItemTime.isExistItem(SkhLootFilter.IconTdlt), ItemTime.isExistItem(SkhLootFilter.IconClover),
                SkhShopAndTitle.CountBagItem(me, SkhLootFilter.ItemClover), SkhShopAndTitle.HasInBag(me, 1825), hasTitle, bridge);
            if (shop.TickActiveTrip(profile, nowMs, inPriv, bridge, out string buyStatus))
            {
                fsmState = "BUFF";
                statusText = buyStatus;
                ModHost.HudStatus = buyStatus;
                return;
            }

            // P5: Private ticket mode [1825]
            if (profile.IsPrivateTicketMode)
            {
                if (inPriv)
                {
                    EnsurePetProtect();
                    TickCombatAndPick(me, nowMs, "Farm SKH (Map riÃªng)");
                    CheckNoExpWatchdog(nowMs, allowZoneSwitch: false);
                    return;
                }
                if (GameScr.isNewMember == 1 && SkhShopAndTitle.HasInBag(me, 1825))
                {
                    if (MapRouter.Instance.IsBusy) MapRouter.Instance.Cancel();
                    SkhShopAndTitle.CloseUi();
                    if (nowMs - lastTicketUseAt >= 5000L)
                    {
                        lastTicketUseAt = nowMs;
                        SkhShopAndTitle.UseBagItem(1825);
                    }
                    fsmState = "TRAVEL";
                    statusText = "DÃ¹ng VÃ© riÃªng tÆ° [1825]";
                    return;
                }
            }

            // P6: Travel to target farm map
            int dstMap = ResolveTargetMapId(me);
            if (TileMap.mapID != dstMap)
            {
                isPetProtect = false;
                if (!MapRouter.Instance.IsBusy || MapRouter.Instance.TargetMapId != dstMap)
                    MapRouter.Instance.GoTo(dstMap);
                fsmState = "TRAVEL";
                statusText = $"Xmap tá»›i Map {dstMap}";
                return;
            }

            EnsurePetProtect();

            // P7: Zone selection
            if (TickZoneSelection(nowMs)) return;

            // P8: Combat + Pick + Watchdog
            string modeNote = (profile.IsTDLTMode && !ItemTime.isExistItem(SkhLootFilter.IconTdlt))
                ? $"Farm K{TileMap.zoneID} (ÄÃ¡nh thÆ°á»ng)" : $"Farm K{TileMap.zoneID}";
            TickCombatAndPick(me, nowMs, modeNote);
            CheckNoExpWatchdog(nowMs, allowZoneSwitch: true);
        }

    }
}
