using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InnerNet;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Core;
using TownOfHostL.Modules.Net;

namespace TownOfHostL.Modules;

public static class ClientBodySync
{
    private const string Tag = nameof(ClientBodySync);

    private const float CheckInterval = 0.5f;
    private const float StartDelay = 0.2f;
    private const float RoundGap = 1f;
    private const float ReporterSendDelay = 0.4f;
    private const float ReporterVisibilityHold = 0.6f;
    private const float KillerHold = 0.6f;
    private const int MaxKeep = 4;
    private const float RoundTimeout = 30f;
    private const float RetireTimeout = 40f;
    private static readonly Vector2 KillerPark = new(40f, 42f);
    private static readonly Vector2 ReporterPark = new(45f, 45f);
    private const string BlankSprite = "<size=1> </size>";

    private const ushort SelfSidStep = 32;
    private const ushort OtherSidStep = 6;
    private const ushort ParentSidStep = 32;

    private const float BudgetReserve = 30f;
    private const int CnoSnapCost = 2;
    private const int MaxPacketBytes = 1000;
    private const int BaseBytes = 64;
    private const int SnapBytes = 13;
    private const int RebuildBytes = 28;
    private const int OptionsBytes = 170;
    private const float MinAbilityCooldown = 0.3f;

    private const float ViewHalfWidth = 8f;
    private const float ViewHalfHeight = 4.6f;
    private const float AlwaysSeenRange = 2.5f;
    private const float BodyHalfWidth = 0.5f;
    private const float BodySettle = 1.2f;
    private const float ZiplineTime = 8f;

    private readonly struct Keep
    {
        public readonly PlayerControl Parent;
        public readonly Vector2 Stand;
        public Keep(PlayerControl parent, Vector2 stand) { Parent = parent; Stand = stand; }
    }

    private sealed class Round
    {
        public readonly List<CustomNetObject> Killers = new();
        public CustomNetObject Reporter;
        public float SendAt = float.PositiveInfinity;
        public float Deadline;
        public bool Sent;
        public float KillersUntil;
    }

    private const float AckTimeout = 3f;

    private static readonly HashSet<int> pending = new();
    private static readonly Dictionary<uint, (int ClientId, byte PlayerId, float SentAt)> awaitingAck = new();
    private static readonly HashSet<int> ackRetried = new();
    private static readonly List<(CustomNetObject obj, float deadline)> retiring = new();
    private static readonly Dictionary<byte, float> ziplineUntil = new();
    private static Round round;
    private static float nextCheckAt;
    private static float bodyBusyAt = float.NegativeInfinity;
    private static bool ticking;
    private static string lastWhy;

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
        awaitingAck.Clear();
        ackRetried.Clear();
        retiring.Clear();
        ziplineUntil.Clear();
        round = null;
        nextCheckAt = 0f;
        bodyBusyAt = float.NegativeInfinity;
        ticking = false;
        lastWhy = null;
    }

    private static bool Enabled
        => AmongUsClient.Instance && AmongUsClient.Instance.AmHost
           && (Options.ErasedBodySyncVanilla?.GetBool() ?? true)
           && GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode is GameModes.Normal or GameModes.NormalFools;

    public static bool WillSync => Enabled && GameStates.IsInGame && ShipStatus.Instance != null;

    public static bool CannotSync(PlayerControl pc)
    {
        if (pc == null || pc.Data == null) return true;
        if (Revive.WasRevived(pc.PlayerId) || TempGhost.IsGhost(pc) || SeekerBody.IsMasked(pc.PlayerId)) return true;
        if (!pc.IsAlive())
            return pc.roleAssigned || pc.Data.Role?.Role is RoleTypes.GuardianAngel;
        return RoleBlock(pc, RoleView.Living(pc, pc)) == "role";
    }

    public static void Request(HashSet<int> skip = null)
    {
        if (!Enabled || !GameStates.IsInGame || ShipStatus.Instance == null) return;
        foreach (var pc in Main.AllPlayerControls)
            if (IsVanillaClient(pc) && (skip == null || !skip.Contains(pc.OwnerId))) pending.Add(pc.OwnerId);
        if (pending.Count == 0) return;
        nextCheckAt = Mathf.Max(nextCheckAt, Time.realtimeSinceStartup + StartDelay);
        if (ticking) return;
        ticking = true;
        ScheduleTick();
    }

    public static void OnReportDeadBody()
    {
        pending.Clear();
        awaitingAck.Clear();
        ackRetried.Clear();
        if (round != null) EndRound(Time.realtimeSinceStartup, RoundGap);
    }

    public static void OnZiplineUsed(PlayerControl pc)
    {
        if (pc == null || !AmongUsClient.Instance.AmHost) return;
        ziplineUntil[pc.PlayerId] = Time.realtimeSinceStartup + ZiplineTime;
    }

    private static bool IsVanillaClient(PlayerControl pc)
        => pc && !pc.AmOwner && !CustomNetObject.Is(pc) && pc.Data != null && !pc.Data.Disconnected
           && pc.OwnerId >= 0 && !ModClientSync.IsPeer(pc.OwnerId);

    private static void ScheduleTick()
        => new LateTask(() =>
        {
            if (!ticking) return;
            try { Step(Time.realtimeSinceStartup); }
            catch (System.Exception ex) { Logger.Exception(ex, Tag); }
            if (pending.Count == 0 && round == null && retiring.Count == 0 && awaitingAck.Count == 0)
            {
                ticking = false;
                return;
            }
            ScheduleTick();
        }, 0.1f, "");

    private static void Step(float now)
    {
        StepRetiring(now);
        StepAcks(now);
        if (round != null)
        {
            StepRound(now);
            return;
        }
        if (pending.Count == 0 || now < nextCheckAt) return;
        nextCheckAt = now + CheckInterval;
        if (!Enabled) { pending.Clear(); DeadBodyEraser.CoverUnsynced(null, force: true); return; }
        if (DissolveKill.IsBusy)
        {
            if (lastWhy != "dissolving") Logger.Info("死体の合わせ直しを、溶かしている死体が溶け切るまで待ちます", Tag);
            lastWhy = "dissolving";
            return;
        }
        string why = GlobalBlock(now);
        List<Keep> keep = null;
        if (why == null)
        {
            keep = KeepList(now, out bool blocked);
            if (blocked || keep.Count > MaxKeep) why = "bodies";
        }
        if (why == null && !SnapToBudget.HasHeadroom(SnapCount(keep.Count, false) + (keep.Count + 1) * CnoSnapCost + BudgetReserve)) why = "budget";
        if (why == null)
        {
            var sb = new System.Text.StringBuilder();
            HashSet<int> ready = null;
            foreach (var pc in Targets())
            {
                string block = ClientBlock(pc, keep);
                if (block == null) (ready ??= new()).Add(pc.OwnerId);
                else sb.Append(pc.PlayerId).Append(':').Append(block).Append(' ');
            }
            if (ready != null)
            {
                lastWhy = null;
                DeadBodyEraser.CoverUnsynced(ready);
                StartRound(keep, now);
                return;
            }
            why = sb.ToString();
        }
        DeadBodyEraser.CoverUnsynced(null);
        if (why == lastWhy) return;
        lastWhy = why;
        Logger.Info($"死体の合わせ直しを待っています ({why})", Tag);
    }

    private static string GlobalBlock(float now)
    {
        if (ShipStatus.Instance == null || !GameStates.IsInTask || !Main.IsSetRoleFinished) return "not in task";
        if (AmongUsClient.Instance.IsGameOver || GameEndChecker.EndingStarted) return "game over";
        if (GameStates.InMeetingUntilRevert) return "meeting";
        if (Revive.IsSettling) return "revive";
        if (DeadBodyMover.IsBusy) return "moving body";
        if (CustomNetObject.AwaitsShiftKeys) return "reverted shapeshift";
        if (!HudManager.InstanceExists || HudManager.Instance.MeetingPrefab == null) return "no hud";
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc && !CustomNetObject.Is(pc) && IsRiding(pc, now)) return "riding";
        return null;
    }

    private static bool IsRiding(PlayerControl pc, float now)
        => pc.onLadder || pc.inMovingPlat || pc.MyPhysics.Animations.IsPlayingAnyLadderAnimation()
           || (ziplineUntil.TryGetValue(pc.PlayerId, out float until) && now < until);

    private static List<Keep> KeepList(float now, out bool blocked)
    {
        blocked = false;
        var list = new List<Keep>();
        Vector3 offset = PlayerControl.LocalPlayer.KillAnimations[0].BodyOffset;
        foreach (var body in Object.FindObjectsOfType<DeadBody>(true))
        {
            if (body == null) continue;
            if (!body.enabled) bodyBusyAt = now;
            if (!body.gameObject.activeSelf) continue;
            var viper = body.TryCast<ViperDeadBody>();
            if (viper != null && viper.maxDissolveTime > 0f)
            {
                if (viper.dissolveCurrentTime > 0f) blocked = true;
                continue;
            }
            var parent = Utils.GetPlayerById(body.ParentId);
            if (parent == null || parent.Data == null || !parent.Data.IsDead || parent.Data.Disconnected)
            {
                blocked = true;
                continue;
            }
            list.Add(new Keep(parent, (Vector2)(body.transform.position - offset)));
        }
        if (now - bodyBusyAt < BodySettle) blocked = true;
        return list;
    }

    private static List<PlayerControl> Targets()
    {
        var list = new List<PlayerControl>();
        var still = new HashSet<int>();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!IsVanillaClient(pc) || !pending.Contains(pc.OwnerId)) continue;
            still.Add(pc.OwnerId);
            list.Add(pc);
        }
        pending.IntersectWith(still);
        return list;
    }

    private static string ClientBlock(PlayerControl pc, List<Keep> keep)
    {
        if (Revive.WasRevived(pc.PlayerId) || TempGhost.IsGhost(pc) || SeekerBody.IsMasked(pc.PlayerId)) return "revived/ghost";
        bool dead = !pc.IsAlive();
        if (dead)
        {
            if (pc.roleAssigned) return "role locked";
            if (pc.Data.Role == null || pc.Data.Role.Role is not (RoleTypes.CrewmateGhost or RoleTypes.ImpostorGhost)) return "ghost role";
            foreach (var k in keep)
                if (k.Parent.PlayerId == pc.PlayerId) return "own body";
        }
        else
        {
            string role = RoleBlock(pc, RoleView.Living(pc, pc));
            if (role != null) return role;
            if (pc.inVent || pc.walkingToVent || VentCage.IsCaged(pc) || pc.MyPhysics.Animations.IsPlayingEnterVentAnimation()) return "in vent";
        }
        if (PlayerWalker.IsWalking(pc.PlayerId)) return "walking";
        if (SeesAny(pc, keep)) return "body in view";
        if (EstimateBytes(keep.Count, dead) > MaxPacketBytes) return "too long";
        return null;
    }

    private static string RoleBlock(PlayerControl pc, RoleTypes role)
    {
        switch (role)
        {
            case RoleTypes.Crewmate:
            case RoleTypes.Noisemaker:
            case RoleTypes.Impostor:
            case RoleTypes.Viper:
            case RoleTypes.Engineer:
                break;
            case RoleTypes.Shapeshifter:
                if (pc.shapeshifting || pc.CurrentOutfitType == PlayerOutfitType.Shapeshifted
                    || (Main.CheckShapeshift.TryGetValue(pc.PlayerId, out bool shifted) && shifted)) return "shifted";
                break;
            case RoleTypes.Phantom:
                if (pc.shouldAppearInvisible || pc.invisibilityAlpha < 1f) return "vanished";
                break;
            default:
                return "role";
        }
        if (!RoleView.IsKillerRole(role) && !AbilityCooldownClock.Tracks(role)) return null;
        if (Flashlight.IsHolding(pc.PlayerId)) return "flashlight";
        if (PlayerGameOptionsSender.Of(pc.PlayerId) == null) return "no options";
        return null;
    }

    private static bool SeesAny(PlayerControl pc, List<Keep> keep)
    {
        Vector2 from = pc.GetTruePosition();
        foreach (var k in keep)
        {
            Vector2 d = k.Stand - from;
            if (Mathf.Abs(d.x) > ViewHalfWidth || Mathf.Abs(d.y) > ViewHalfHeight) continue;
            if (d.sqrMagnitude <= AlwaysSeenRange * AlwaysSeenRange) return true;
            for (int i = -1; i <= 1; i++)
            {
                Vector2 to = k.Stand + new Vector2(i * BodyHalfWidth, 0f);
                if (!PhysicsHelpers.AnythingBetween(from, to, Constants.ShadowMask, false)) return true;
            }
        }
        return false;
    }

    private static int SnapCount(int keepCount, bool withDead)
    {
        int n = keepCount;
        foreach (var pc in PositionHolders(withDead))
            if (pc && !CustomNetObject.Is(pc)) n++;
        foreach (var _ in CustomNetObject.Bodies) n++;
        return n + 1;
    }

    private static int EstimateBytes(int keepCount, bool withDead)
        => BaseBytes + OptionsBytes * 2 + SnapCount(keepCount, withDead) * SnapBytes + keepCount * RebuildBytes;

    private static IEnumerable<PlayerControl> PositionHolders(bool withDead)
    {
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (withDead || pc.IsAlive()) yield return pc;
        }
    }

    private static void StartRound(List<Keep> keep, float now)
    {
        var r = new Round { Deadline = now + RoundTimeout };
        for (int i = 0; i < keep.Count; i++)
        {
            var killer = CustomNetObject.Create(DeadBodyEraser.CoverSpriteAt(keep[i].Stand), KillerPark + new Vector2(i, 0f), bodyAtSprite: true);
            if (killer == null)
            {
                foreach (var k in r.Killers) k.Despawn();
                return;
            }
            r.Killers.Add(killer);
        }
        round = r;
    }

    private static void StepRound(float now)
    {
        var r = round;
        if (r.Sent)
        {
            if (now >= r.KillersUntil) EndRound(now, RoundGap);
            return;
        }
        if (now > r.Deadline)
        {
            Logger.Warn("死体の合わせ直しの CNO が出ないので、やり直します", Tag);
            EndRound(now, RoundGap * 2f);
            return;
        }
        if (r.Reporter == null)
        {
            foreach (var k in r.Killers)
            {
                if (k.IsGone) { EndRound(now, RoundGap); return; }
                if (!k.IsLive) return;
            }
            if (GlobalBlock(now) != null) return;
            var reporter = CustomNetObject.Create(BlankSprite, ReporterPark, bodyAtSprite: true);
            if (reporter == null) { EndRound(now, RoundGap); return; }
            reporter.DelayVisibility(ReporterVisibilityHold);
            reporter.Spawned = c =>
            {
                if (round != null && round.Reporter == c) round.SendAt = Time.realtimeSinceStartup + ReporterSendDelay;
            };
            r.Reporter = reporter;
            return;
        }
        if (r.Reporter.IsGone) { EndRound(now, RoundGap); return; }
        if (now < r.SendAt) return;
        if (Send(r, now) == 0)
        {
            EndRound(now, RoundGap * 3f);
            return;
        }
        r.Sent = true;
        r.KillersUntil = now + KillerHold;
    }

    private static void EndRound(float now, float gap)
    {
        var r = round;
        round = null;
        nextCheckAt = now + gap;
        if (r == null) return;
        foreach (var k in r.Killers) Retire(k, now);
        if (r.Reporter != null) Retire(r.Reporter, now);
    }

    private static void Retire(CustomNetObject obj, float now)
    {
        if (obj == null || obj.IsGone) return;
        if (obj.IsLive || obj.IsWaiting) { obj.Despawn(); return; }
        retiring.Add((obj, now + RetireTimeout));
    }

    private static void StepRetiring(float now)
    {
        for (int i = retiring.Count - 1; i >= 0; i--)
        {
            var (obj, deadline) = retiring[i];
            if (!obj.IsGone && !obj.IsLive && now < deadline) continue;
            obj.Despawn();
            retiring.RemoveAt(i);
        }
    }

    private static int Send(Round r, float now)
    {
        if (GlobalBlock(now) != null || r.Reporter.NetId == 0) return 0;
        var keep = KeepList(now, out bool blocked);
        if (blocked || keep.Count > r.Killers.Count) return 0;
        foreach (var k in r.Killers)
            if (!k.IsLive || k.NetId == 0) return 0;

        var client = AmongUsClient.Instance;
        DecoyClone.ReleaseAll();
        var sids = new Dictionary<uint, ushort>();
        ushort[] parentSids = null;
        int sent = 0;
        var synced = new List<PlayerControl>();
        foreach (var pc in Targets())
        {
            if (ClientBlock(pc, keep) != null) continue;
            bool dead = !pc.IsAlive();
            int cost = SnapCount(keep.Count, dead);
            if (!SnapToBudget.HasHeadroom(cost + BudgetReserve)) break;
            parentSids ??= ParentSids(keep);

            var role = dead ? RoleTypes.Crewmate : RoleView.Living(pc, pc);
            bool killer = RoleView.IsKillerRole(role);
            float ability = AbilityCooldownClock.Tracks(role) ? AbilityCooldownClock.Remaining(pc.PlayerId) : 0f;
            bool restartAbility = ability > MinAbilityCooldown;
            PlayerGameOptionsSender options = null;
            Il2CppStructArray<byte> frozen = null, current = null;
            if (killer || restartAbility)
            {
                options = PlayerGameOptionsSender.Of(pc.PlayerId);
                frozen = options?.BuildBytes(o =>
                {
                    if (killer) o.SetFloat(FloatOptionNames.KillCooldown, 0f);
                    if (restartAbility) o.SetFloat(AbilityCooldownClock.OptionOf(role), ability);
                });
                current = options?.BuildBytes();
                if (frozen == null || current == null) continue;
            }

            var m = MessageWriter.Get(SendOption.Reliable);
            int snaps, length;
            try
            {
                m.StartMessage(6);
                m.Write(client.GameId);
                m.WritePacked(pc.OwnerId);
                WriteFakeMeeting(m, r.Reporter.NetId);
                snaps = WritePositions(m, pc, sids, dead);
                if (frozen != null) PlayerGameOptionsSender.WriteOptions(m, frozen);
                WriteRpc(m, pc.NetId, RpcCalls.SetRole); // 画面の表は送った後で覚える
                m.Write((ushort)role);
                m.Write(true);
                m.EndMessage();
                if (dead)
                {
                    WriteRpc(m, pc.NetId, RpcCalls.SetRole); // 画面の表は送った後で覚える
                    m.Write((ushort)RoleView.Ghost(pc, pc));
                    m.Write(true);
                    m.EndMessage();
                }
                if (restartAbility)
                {
                    WriteRpc(m, pc.NetId, RpcCalls.ProtectPlayer);
                    m.WriteNetObject(pc);
                    m.Write(0);
                    m.EndMessage();
                }
                if (current != null) PlayerGameOptionsSender.WriteOptions(m, current);
                for (int i = 0; i < keep.Count; i++)
                    DeadBodyMover.WriteRecreate(m, keep[i].Parent, keep[i].Stand, parentSids[i], r.Killers[i].NetId);
                m.EndMessage();
                length = m.Length;
                if (length > MaxPacketBytes)
                {
                    Logger.Warn($"{pc.PlayerId} への死体の合わせ直しの包みが長すぎるので送りません ({length} バイト)", Tag);
                    continue;
                }
                client.SendOrDisconnect(m);
            }
            catch (System.Exception ex)
            {
                Logger.Exception(ex, Tag);
                break;
            }
            finally
            {
                m.Recycle();
            }
            for (int i = 0; i < snaps + keep.Count; i++) SnapToBudget.Record();
            if (current != null) options.NoteSent(current);

            RoleView.Note(pc, pc, role, transient: true, keepsCooldown: true);
            if (dead) RoleView.Note(pc, pc, RoleView.Ghost(pc, pc), transient: true, keepsCooldown: true);
            synced.Add(pc);
            pending.Remove(pc.OwnerId);
            awaitingAck[pc.NetTransform.NetId] = (pc.OwnerId, pc.PlayerId, now);
            DeadBodyEraser.HideCoversFrom(pc.OwnerId);
            DeadBodyMover.HideCoversFrom(pc.OwnerId);
            sent++;
            Logger.Info($"{pc.PlayerId} の画面の死体を合わせ直しました ({(dead ? $"死者・{RoleView.Ghost(pc, pc)}" : role.ToString())}・能力のクール {ability:0.0}・残す死体 {keep.Count}・位置 {snaps}・{length} バイト)", Tag);
        }
        if (sent == 0) Logger.Info("死体の合わせ直しは、送れるプレイヤーがいなかったので次へ回します", Tag);
        else SendSeatFix(synced);
        return sent;
    }

    private static void SendSeatFix(List<PlayerControl> synced)
    {
        var client = AmongUsClient.Instance;
        var syncedClients = new HashSet<int>();
        foreach (var pc in synced) syncedClients.Add(pc.OwnerId);
        int fixedClients = 0;
        foreach (var target in Main.AllPlayerControls)
        {
            if (!target || target.AmOwner || CustomNetObject.Is(target) || target.Data == null || target.Data.Disconnected) continue;
            if (target.OwnerId < 0 || syncedClients.Contains(target.OwnerId)) continue;
            if (!SnapToBudget.HasHeadroom(synced.Count + BudgetReserve))
            {
                Logger.Warn("SnapTo の財布が足りないので、会議の席の位置の戻しを送れませんでした", Tag);
                break;
            }
            var m = MessageWriter.Get(SendOption.Reliable);
            try
            {
                m.StartMessage(6);
                m.Write(client.GameId);
                m.WritePacked(target.OwnerId);
                foreach (var pc in synced)
                {
                    if (!pc) continue;
                    var nt = pc.NetTransform;
                    WriteSnapTo(m, nt, DecoyClone.LatestPosition(pc), nt.lastSequenceId);
                }
                m.EndMessage();
                client.SendOrDisconnect(m);
            }
            finally
            {
                m.Recycle();
            }
            for (int i = 0; i < synced.Count; i++) SnapToBudget.Record();
            fixedClients++;
        }
        if (fixedClients > 0) Logger.Info($"合わせ直さなかった {fixedClients} 人の画面へ、会議の席の位置の戻しを送りました ({synced.Count} 人分)", Tag);
    }

    private static void StepAcks(float now)
    {
        if (awaitingAck.Count == 0) return;
        List<uint> expired = null;
        foreach (var (netId, a) in awaitingAck)
            if (now - a.SentAt > AckTimeout) (expired ??= new()).Add(netId);
        if (expired == null) return;
        foreach (var netId in expired)
        {
            var a = awaitingAck[netId];
            awaitingAck.Remove(netId);
            var pc = Utils.GetPlayerById(a.PlayerId);
            if (pc == null || pc.OwnerId != a.ClientId || !IsVanillaClient(pc))
            {
                Logger.Info($"{a.PlayerId} への死体の合わせ直しは届いた印が来ないまま、抜けたか握手したので捨てます", Tag);
                continue;
            }
            DeadBodyEraser.ForgetSynced(a.ClientId);
            if (ackRetried.Add(a.ClientId))
            {
                Logger.Warn($"{a.PlayerId} への死体の合わせ直しが届いた印が {AckTimeout:0} 秒たっても来ないので、合わせ直し待ちへ戻します", Tag);
                pending.Add(a.ClientId);
            }
            else
            {
                Logger.Warn($"{a.PlayerId} への死体の合わせ直しが続けて届かないので、送り直さずに覆いで隠します", Tag);
                DeadBodyEraser.CoverUnsynced(null, force: true);
            }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(CustomNetworkTransform), nameof(CustomNetworkTransform.HandleRpc))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class AckPatch
    {
        public static void Prefix(CustomNetworkTransform __instance, byte callId)
        {
            if (callId != (byte)RpcCalls.SnapTo || awaitingAck.Count == 0 || !__instance) return;
            if (!awaitingAck.Remove(__instance.NetId, out var a)) return;
            ackRetried.Remove(a.ClientId);
            Logger.Info($"{a.PlayerId} への死体の合わせ直しが届きました ({Time.realtimeSinceStartup - a.SentAt:0.00} 秒)", Tag);
        }
    }

    private static ushort[] ParentSids(List<Keep> keep)
    {
        var sids = new ushort[keep.Count];
        for (int i = 0; i < keep.Count; i++)
        {
            var nt = keep[i].Parent.NetTransform;
            ushort sid = (ushort)(nt.lastSequenceId + (i == 0 || keep[i - 1].Parent != keep[i].Parent ? ParentSidStep : 1));
            nt.lastSequenceId = sid;
            sids[i] = sid;
        }
        return sids;
    }

    private static void WriteFakeMeeting(MessageWriter m, uint reporterNetId)
    {
        var client = AmongUsClient.Instance;
        uint hudId = client.NetIdCnt;
        client.NetIdCnt = hudId + 1U;
        m.StartMessage(4);
        m.WritePacked(HudManager.Instance.MeetingPrefab.SpawnId);
        m.WritePacked(-2);
        m.Write((byte)SpawnFlags.None);
        m.WritePacked(1);
        m.WritePacked(hudId);
        m.StartMessage(1);
        m.WritePacked(0);
        m.EndMessage();
        m.EndMessage();
        WriteRpc(m, reporterNetId, RpcCalls.StartMeeting);
        m.Write(byte.MaxValue);
        m.EndMessage();
        m.StartMessage(5);
        m.WritePacked(hudId);
        m.EndMessage();
    }

    private static int WritePositions(MessageWriter m, PlayerControl self, Dictionary<uint, ushort> sids, bool withDead)
    {
        int n = 0;
        foreach (var pc in PositionHolders(withDead))
        {
            if (!pc || CustomNetObject.Is(pc)) continue;
            var nt = pc.NetTransform;
            Vector2 pos = DecoyClone.LatestPosition(pc);
            ushort sid;
            if (pc == self)
            {
                sid = (ushort)(nt.lastSequenceId + SelfSidStep);
                nt.lastSequenceId = sid;
            }
            else sid = RoundSid(nt, sids);
            WriteSnapTo(m, nt, pos, sid);
            n++;
        }
        int clientId = self.OwnerId;
        foreach (var obj in CustomNetObject.Bodies)
        {
            if (obj.IsHiddenFrom(clientId)) continue;
            var nt = obj.NetTransform;
            Vector2 pos = nt.transform.position;
            WriteSnapTo(m, nt, pos, RoundSid(nt, sids));
            n++;
        }
        return n;
    }

    private static ushort RoundSid(CustomNetworkTransform nt, Dictionary<uint, ushort> sids)
    {
        if (sids.TryGetValue(nt.NetId, out ushort sid)) return sid;
        sid = (ushort)(nt.lastSequenceId + OtherSidStep);
        nt.lastSequenceId = sid;
        sids[nt.NetId] = sid;
        return sid;
    }

    private static void WriteSnapTo(MessageWriter m, CustomNetworkTransform nt, Vector2 pos, ushort sid)
    {
        WriteRpc(m, nt.NetId, RpcCalls.SnapTo);
        NetHelpers.WriteVector2(pos, m);
        m.Write(sid);
        m.EndMessage();
    }

    private static void WriteRpc(MessageWriter m, uint netId, RpcCalls call)
    {
        m.StartMessage(2);
        m.WritePacked(netId);
        m.Write((byte)call);
    }
}
