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
        private void HandleInboundCommand(SkhInboundCmd cmd, long nowMs)
        {
            switch (cmd.Cmd)
            {
                case "profile_update":
                    ApplyProfile(SkhProfile.FromJson(cmd.RawDataJson));
                    break;
                case "account_update":
                    ApplyAccountUpdate(cmd.RawDataJson);
                    break;
                case "pause":
                    ModHost.SetPaused(true);
                    fsmState = "PAUSED"; statusText = "Táº¡m dá»«ng theo lá»‡nh QLTK";
                    break;
                case "resume":
                    ModHost.SetPaused(false);
                    isBoxDoneStop = false;
                    lastExpMs = nowMs;
                    break;
                case "switch_zone":
                    manualZonePending = true;
                    manualZoneId = TryGetInt(cmd.RawDataJson, "zone_id", -1);
                    break;
                case "force_store":
                    isStoreMode = true; isSellMode = false; isBoxDoneStop = false; storeStartAt = 0; storeCdUntil = 0;
                    break;
                case "force_sell":
                    isSellMode = true; sellStartAt = 0; sellCdUntil = 0;
                    break;
                case "toggle_black_screen":
                    profile.BlackScreenVPS = !profile.BlackScreenVPS;
                    EcoRender.Apply(profile.BlackScreenVPS ? EcoMode.Blackout : EcoMode.Full);
                    break;
                case "set_privacy":
                    privacyMode = TryGetBool(cmd.RawDataJson, "enabled", privacyMode);
                    break;
                case "captcha_answer":
                    string ans = TryGetStr(cmd.RawDataJson, "answer", "");
                    if (!string.IsNullOrEmpty(ans))
                    {
                        aiCaptchaAnswered = true;
                        ModHost.SubmitCaptchaAnswer(ans);
                    }
                    break;
                case "exit":
                    try { Session_ME.gI().close(); } catch { }
                    try { Session_ME2.gI().close(); } catch { }
                    Environment.Exit(0);
                    break;
            }
        }

        private void ApplyProfile(SkhProfile p)
        {
            if (p == null) return;
            profile = p;
            shop.ClearGemLocks();
            ModConfig.GameSpeed = System.Math.Clamp(p.GameSpeed, 1.0, 4.0);
            ModConfig.TargetFps = System.Math.Clamp(p.TargetFPS, 10, 60);
            if (p.BlackScreenVPS) EcoRender.Apply(EcoMode.Blackout);
        }

        private void ApplyAccountUpdate(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return;
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                var r = doc.RootElement;
                if (r.TryGetProperty("map_id", out var mp) && mp.TryGetInt32(out int mId) && mId != overrideMapId)
                { overrideMapId = mId; MapRouter.Instance.Cancel(); }
                if (r.TryGetProperty("zone_mode", out var zm) && zm.ValueKind == JsonValueKind.String)
                    overrideZoneMode = (zm.GetString() ?? "profile").Trim().ToLowerInvariant();
                if (r.TryGetProperty("zone_id", out var zid) && zid.TryGetInt32(out int z))
                    overrideZoneId = z;
            }
            catch { }
        }

        private void PushTelemetry(long nowMs)
        {
            if (!bridge.IsConnected) return;
            bool inGame = GameOps.InGame;
            Char me = inGame ? GameOps.Me : null;
            var loot = inGame && me != null ? SkhLootFilter.CollectLoot(me.arrItemBag, me.arrItemBox) : new List<SkhLootDto>(0);
            int hitsMin = 0;
            for (int i = 0; i < expHitRing.Length; i++) if (expHitRing[i] >= nowMs - 60000L) hitsMin++;

            var snap = new SkhTelemetrySnapshot
            {
                CharName = me?.cName ?? "",
                Gender = me?.cgender ?? 0,
                MapId = inGame ? TileMap.mapID : -1,
                MapName = inGame ? (TileMap.mapName ?? "") : "",
                ZoneId = inGame ? TileMap.zoneID : -1,
                ZonePlayers = inGame ? CountOtherPlayers() + 1 : 0,
                ZoneMax = 15,
                Cx = me?.cx ?? 0,
                Cy = me?.cy ?? 0,
                InPrivateMap = inGame && IsInPrivateMap(),
                TicketRemain = "",
                LastExpSec = lastExpMs > 0 ? (int)System.Math.Max(0, (nowMs - lastExpMs) / 1000L) : -1,
                HitsPerMin = hitsMin,
                TotalHits = expHitTotal,
                TargetMob = targetMobName,
                ActiveSkill = activeSkillName,
                Hp = me?.cHP ?? 0,
                HpMax = me?.cHPFull ?? 0,
                Mp = me?.cMP ?? 0,
                MpMax = me?.cMPFull ?? 0,
                Power = me?.cPower ?? 0,
                Gold = me?.xu ?? 0,
                Gem = me?.luong ?? 0,
                GemLock = me?.luongKhoa ?? 0,
                TdltMinutes = GetTdltMinutes(me),
                HasTdltActive = inGame && ItemTime.isExistItem(SkhLootFilter.IconTdlt),
                HasLuckyGrass = inGame && ItemTime.isExistItem(SkhLootFilter.IconClover),
                IsNewMember = inGame && GameScr.isNewMember == 1,
                MamRemain = FormatRemain(setDeadlineMs - nowMs),
                LuckPercent = ComputeLuckPercent(nowMs),
                LuckDetail = "",
                TitleName = shop.TitleName,
                TitleRemain = FormatRemain(shop.TitleExpiryMs - nowMs),
                TitleExpiryMs = shop.TitleExpiryMs,
                BagUsed = BagUsed(me),
                BagMax = me?.arrItemBag?.Length ?? 0,
                BoxUsed = BoxUsed(),
                BoxMax = BoxMax(),
                FsmState = fsmState,
                StatusText = statusText,
                Paused = ModConfig.Paused,
                BlackScreen = EcoRender.IsBlackout,
                ActiveProxy = ModConfig.ProxySpec,
                LootReady = inGame,
                Loot = loot
            };
            bridge.SendTelemetry(in snap);
        }

        private void HandleBoxFull(long nowMs)
        {
            isStoreMode = false; storeStartAt = 0;
            if (profile.OnBoxFull == "stop_at_home")
            {
                bridge.SendEvent("box_full", $"RÆ°Æ¡ng nhÃ  Ä‘áº§y ({BoxUsed()}/{BoxMax()})");
                isBoxDoneStop = true; fsmState = "DONE"; statusText = "Full rÆ°Æ¡ng â€” Ä‘á»©ng nhÃ  chá»";
            }
            else if (profile.OnBoxFull == "mark_done_rotate")
            {
                bridge.SendEvent("box_full", $"RÆ°Æ¡ng nhÃ  Ä‘áº§y ({BoxUsed()}/{BoxMax()})");
                Environment.Exit(0);
            }
            else { storeCdUntil = nowMs + 300000L; }
        }

        private void EnsurePetProtect()
        {
            if (profile.IsPetMode && !isPetProtect) { isPetProtect = true; Service.gI().petStatus(1); }
        }

        private void RecordExpHit(long nowMs)
        {
            lastExpMs = nowMs;
            expHitRing[expHitHead] = nowMs;
            expHitHead = (expHitHead + 1) % expHitRing.Length;
            expHitTotal++;
        }

        private void ParseSetDeadline(string text)
        {
            var m = DeadlineRx.Match(text);
            if (!m.Success) return;
            try
            {
                var dt = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                    int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), m.Groups[6].Success ? int.Parse(m.Groups[6].Value) : 0, DateTimeKind.Local);
                setDeadlineMs = new DateTimeOffset(dt).ToUnixTimeMilliseconds();
            }
            catch { }
        }

        private void AskZoneList(long nowMs, string status)
        {
            if (nowMs - lastZoneAskAt < 15000L) return;
            if (TileMap.zoneID >= 0) recentZones[TileMap.zoneID] = nowMs;
            lastZoneAskAt = nowMs;
            waitingZoneCb = true;
            fsmState = "ZONE"; statusText = status;
            Service.gI().openUIZone();
        }

        private bool CanChangeZone(long nowMs) => nowMs - mapEnteredAt >= 8000L && nowMs - lastZoneReqAt >= 12000L;

        private int PickBestEmptyZone(long nowMs, bool excludeCurrent)
        {
            var scr = GameScr.gI();
            if (scr?.zones == null || scr.numPlayer == null) return -1;
            int bestFresh = -1, minFresh = int.MaxValue, bestAny = -1, minAny = int.MaxValue;
            int len = System.Math.Min(scr.zones.Length, scr.numPlayer.Length);
            for (int i = 0; i < len; i++)
            {
                if (excludeCurrent && i == TileMap.zoneID) continue;
                int np = scr.numPlayer[i];
                int mp = (scr.maxPlayer != null && i < scr.maxPlayer.Length) ? scr.maxPlayer[i] : 15;
                if (mp > 0 && np >= mp) continue;
                if (np < minAny) { minAny = np; bestAny = i; }
                bool recent = recentZones.TryGetValue(i, out long vAt) && (nowMs - vAt < 90000L);
                if (!recent) { if (np == 0) return i; if (np < minFresh) { minFresh = np; bestFresh = i; } }
            }
            return (bestFresh >= 0 && minFresh <= minAny + 1) ? bestFresh : bestAny;
        }

        private int ResolveTargetMapId(Char me)
        {
            if (overrideMapId >= 0) return overrideMapId;
            return (me?.cgender ?? 0) switch { 1 => profile.DefaultMapNM, 2 => profile.DefaultMapXD, _ => profile.DefaultMapTD };
        }

        private bool IsFastHandTitleActive(long nowMs)
        {
            Char me = Char.myCharz();
            if (me != null && me.bag == SkhLootFilter.PartTitleFastHand) return true;
            return shop.TitleExpiryMs > nowMs;
        }

        private int ComputeLuckPercent(long nowMs)
        {
            int tot = 0;
            if (IsFastHandTitleActive(nowMs)) tot += shop.TitleLuck;
            if (ItemTime.isExistItem(SkhLootFilter.IconClover)) tot += 100;
            return tot;
        }

        private static bool IsInPrivateMap()
            => (TileMap.mapID == 3 || TileMap.mapID == 11 || TileMap.mapID == 17) && TileMap.vGo != null && TileMap.vGo.size() == 0;

        private static int MyHome() => (Char.myCharz()?.cgender ?? 0) + 21;

        private static int GetTdltMinutes(Char me)
        {
            var bag = me?.arrItemBag;
            if (bag == null) return 0;
            for (int i = 0; i < bag.Length; i++)
            {
                Item it = bag[i];
                if (it?.template != null && (it.template.id == 521 || it.template.id == 1523 || it.template.id == 1524) &&
                    it.itemOption != null && it.itemOption.Length > 0 && it.itemOption[0]?.param > 0)
                    return it.itemOption[0].param;
            }
            return 0;
        }

        private static void UseAnyTdlt(Char me)
        {
            var bag = me?.arrItemBag;
            if (bag == null) return;
            for (int i = 0; i < bag.Length; i++)
            {
                Item it = bag[i];
                if (it?.template != null && (it.template.id == 521 || it.template.id == 1523 || it.template.id == 1524) &&
                    it.itemOption != null && it.itemOption.Length > 0 && it.itemOption[0]?.param > 0)
                {
                    Service.gI().useItem(0, 1, (sbyte)(it.indexUI >= 0 ? it.indexUI : i), -1);
                    return;
                }
            }
        }

        private int CountToStore()
        {
            var bag = Char.myCharz()?.arrItemBag;
            if (bag == null) return 0;
            int n = 0;
            for (int i = 0; i < bag.Length; i++) if (bag[i] != null && filter.ShouldStore(bag[i], i, profile)) n++;
            return n;
        }

        private int CountToSell()
        {
            var bag = Char.myCharz()?.arrItemBag;
            if (bag == null) return 0;
            int n = 0;
            for (int i = 0; i < bag.Length; i++) if (bag[i] != null && filter.ShouldSell(bag[i], i, profile)) n++;
            return n;
        }

        private static bool IsBoxFull()
        {
            var box = Char.myCharz()?.arrItemBox;
            if (box == null || box.Length == 0) return false;
            for (int i = 0; i < box.Length; i++) if (box[i] == null) return false;
            return true;
        }

        private static int BagUsed(Char me)
        {
            if (me?.arrItemBag == null) return 0;
            int n = 0;
            for (int i = 0; i < me.arrItemBag.Length; i++) if (me.arrItemBag[i] != null) n++;
            return n;
        }

        private static int BoxUsed()
        {
            var box = Char.myCharz()?.arrItemBox;
            if (box == null) return 0;
            int n = 0;
            for (int i = 0; i < box.Length; i++) if (box[i] != null) n++;
            return n;
        }

        private static int BoxMax() => Char.myCharz()?.arrItemBox?.Length ?? 20;

        private static int CountOtherPlayers()
        {
            var me = Char.myCharz();
            int n = 0;
            if (GameScr.vCharInMap == null) return 0;
            for (int i = 0; i < GameScr.vCharInMap.size(); i++)
                if (GameScr.vCharInMap.elementAt(i) is Char ch && ch != me && ch.charID > 0 && ch.cHP > 0 &&
                    !string.IsNullOrEmpty(ch.cName) && !ch.cName.StartsWith("$") && !ch.cName.StartsWith("#")) n++;
            return n;
        }

        private static string FormatRemain(long ms)
        {
            if (ms <= 0) return "";
            long h = ms / 3600000L;
            if (h >= 24) return $"{h / 24}n {h % 24}g";
            if (h > 0) return $"{h}g {(ms / 60000L) % 60}p";
            return $"{System.Math.Max(1, ms / 60000L)}p";
        }

        private static int TryGetInt(string json, string key, int def)
        {
            if (string.IsNullOrWhiteSpace(json)) return def;
            try { using var d = JsonDocument.Parse(json); return d.RootElement.TryGetProperty(key, out var v) && v.TryGetInt32(out int n) ? n : def; }
            catch { return def; }
        }

        private static bool TryGetBool(string json, string key, bool def)
        {
            if (string.IsNullOrWhiteSpace(json)) return def;
            try { using var d = JsonDocument.Parse(json); if (d.RootElement.TryGetProperty(key, out var v)) return v.ValueKind == JsonValueKind.True; }
            catch { }
            return def;
        }

        private static string TryGetStr(string json, string key, string def)
        {
            if (string.IsNullOrWhiteSpace(json)) return def;
            try { using var d = JsonDocument.Parse(json); return d.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? def) : def; }
            catch { return def; }
        }
    }
}
