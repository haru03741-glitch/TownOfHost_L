using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class SilentKiller : RoleBase, IImpostor
{
    // 役職の元: TownOfHost_Pko
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(SilentKiller),
            player => new SilentKiller(player),
            CustomRoles.SilentKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 19500,
            SetupOptionItem,
            "skl",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public SilentKiller(PlayerControl player)
    : base(RoleInfo, player)
    {
        StopTime = OptStopTime.GetFloat();
    }

    static OptionItem KillCoolDown;
    static OptionItem OptStopTime;
    static OptionItem OptFlash;
    static OptionItem OptCanSeeNakama;
    static OptionItem OptCanSabotage;
    static OptionItem OptCanReactor;
    static OptionItem OptCanElec;
    enum OptionName
    {
        SilentKillerStopTime,
        SilentKillerKillFlash,
        SilentKillerCanSeeNakama,
        SilentKillerCanSabotage,
        SilentKillerCanReactor,
        SilentKillerCanElec,
    }
    private static void SetupOptionItem()
    {
        KillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptStopTime = FloatOptionItem.Create(RoleInfo, OptionName.SilentKillerStopTime, new(0.5f, 60f, 0.5f), 1f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptFlash = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerKillFlash, false, false);
        OptCanSeeNakama = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanSeeNakama, false, false);
        OptCanSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanSabotage, false, false);
        OptCanReactor = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanReactor, false, false, OptCanSabotage);
        OptCanElec = BooleanOptionItem.Create(RoleInfo, OptionName.SilentKillerCanElec, false, false, OptCanSabotage);
        RoleAddAddons.Create(RoleInfo);
    }

    public float CalculateKillCooldown() => KillCoolDown.GetFloat();
    public bool CanUseSabotageButton() => OptCanSabotage.GetBool();

    readonly float StopTime;
    readonly Dictionary<byte, Vector2> RealPos = new();
    readonly Dictionary<byte, float> StopTimer = new();
    readonly Dictionary<byte, bool> LocalVisible = new();
    // サイレントキラーの画面で隠している人と、隠す前の見え方 (暗転対策の身代わりのこともある)
    readonly Dictionary<byte, RoleTypes> hidden = new();
    readonly HashSet<byte> petless = new();
    readonly Dictionary<byte, byte> petSequence = new();
    static readonly Dictionary<byte, float> redressAt = new();
    readonly Dictionary<byte, float> redressed = new();
    const float ShiftDelay = 1.5f;
    const float RehideDelay = 0.1f;
    int hideOffset;
    float hideFrom;
    const float SendsPerSecond = 8f;
    float tokens = SendsPerSecond;
    const float AfterMeetingDelay = 3f;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (OptFlash.GetBool()) Utils.AllPlayerKillFlash();
    }
    public override bool OnSabotage(PlayerControl player, SystemTypes systemType)
    {
        if (player.PlayerId != Player.PlayerId) return true;
        if (!OptCanSabotage.GetBool()) return false;
        if (systemType is SystemTypes.Reactor or SystemTypes.Laboratory or SystemTypes.HeliSabotage)
            return OptCanReactor.GetBool();
        if (systemType is SystemTypes.Electrical or SystemTypes.MushroomMixupSabotage)
            return OptCanElec.GetBool();
        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!player.IsAlive())
        {
            if (RealPos.Count > 0) RestoreAll();
            return;
        }
        if (!GameStates.IsInTask || GameStates.Intro || GameEndChecker.EndingStarted) return;

        tokens = Mathf.Min(SendsPerSecond, tokens + Time.fixedDeltaTime * SendsPerSecond);
        bool canHide = Player.AmOwner || (!AntiBlackout.IsRevertPending && !Revive.IsSettling && Time.time >= hideFrom);

        var all = System.Linq.Enumerable.ToArray(Main.AllPlayerControls);
        hideOffset++;
        for (int k = 0; k < all.Length; k++)
        {
            var p = all[(k + hideOffset) % all.Length];
            if (p.PlayerId == player.PlayerId) continue;
            byte id = p.PlayerId;
            if (!p.IsAlive() || p.Data == null || p.Data.Disconnected || TempGhost.IsGhost(p))
            {
                hidden.Remove(id);
                petless.Remove(id);
                continue;
            }
            if (OptCanSeeNakama.GetBool() && p.GetCustomRole().IsImpostor()) continue;

            var cur = (Vector2)p.transform.position;
            StopTimer.TryGetValue(id, out var timer);
            if (RealPos.TryGetValue(id, out var last) && Vector2.Distance(last, cur) < 0.01f) timer += Time.fixedDeltaTime;
            else timer = 0f;
            RealPos[id] = cur;
            StopTimer[id] = timer;
            bool visible = timer >= StopTime || p.inVent;

            if (Player.AmOwner)
            {
                SetLocalVisible(p, visible);
                continue;
            }
            // ほかの処理 (暗転対策など) がこの人の役職を送り直していたら、もう見えている
            if (hidden.ContainsKey(id) && RoleView.TryGetOnScreen(Player, p, out var now) && now != RoleTypes.GuardianAngel) hidden.Remove(id);
            bool isHidden = hidden.ContainsKey(id);
            if (tokens >= 1f && (!isHidden || !visible) && redressAt.TryGetValue(id, out float at) && Time.time >= at
                && (!redressed.TryGetValue(id, out float done) || done < at))
            {
                redressed[id] = at;
                if (isHidden) SendLook(new() { (p, RoleTypes.GuardianAngel, "") });
                else if (petSequence.ContainsKey(id)) SendLook(new() { (p, null, PetOf(p)) });
            }
            if (visible && !isHidden && tokens >= 1f && petless.Contains(id)) SendLook(new() { (p, null, PetOf(p)) });
            if (!canHide || visible != isHidden || tokens < 1f) continue;
            if (visible)
            {
                hidden.Remove(id, out var before);
                SendLook(new() { (p, before, PetOf(p)) });
            }
            else
            {
                hidden[id] = RoleView.TryGetOnScreen(Player, p, out var before) ? before : RoleView.Living(p, Player);
                SendLook(new() { (p, RoleTypes.GuardianAngel, "") });
            }
        }
    }

    static string PetOf(PlayerControl target)
        => (target.CurrentOutfitType == PlayerOutfitType.Shapeshifted ? target.CurrentOutfit : target.Data.DefaultOutfit)?.PetId ?? "";

    void SendLook(List<(PlayerControl target, RoleTypes? role, string pet)> looks)
    {
        int clientId = Player.GetClientId();
        if (clientId < 0) return;
        bool petOnly = GameEndChecker.BlocksRoleSend;
        if (!petOnly && Flashlight.IsHolding(Player.PlayerId))
        {
            Flashlight.RunAfterHold(Player.PlayerId, () => { if (Player != null) SendLook(looks); });
            return;
        }
        tokens -= looks.Count;
        var sender = CustomRpcSender.Create("SilentKiller", SendOption.Reliable);
        sender.StartMessage(clientId);
        foreach (var (target, role, pet) in looks)
        {
            if (target == null || target.Data == null || target.Data.Disconnected) continue;
            if (role.HasValue && !petOnly) sender.WriteSetRole(target, Player, role.Value, transient: true);
            WritePet(sender, target, pet);
        }
        sender.EndMessage();
        sender.SendMessage();
    }

    void WritePet(CustomRpcSender sender, PlayerControl target, string pet)
    {
        byte id = target.PlayerId;
        if (pet == "") petless.Add(id); else petless.Remove(id);
        byte real = target.Data.DefaultOutfit.PetSequenceId;
        if (!petSequence.TryGetValue(id, out byte last)) last = real;
        byte end = (byte)(last + 1);
        if ((byte)(last - real) >= 100)
        {
            end = (byte)(real + 10);
            Write((byte)(end + 56));
            Write((byte)(end + 156));
        }
        Write(end);
        petSequence[id] = end;

        void Write(byte sequence) => sender.StartRpc(target.NetId, (byte)RpcCalls.SetPetStr).Write(pet).Write(sequence).EndRpc();
    }

    void SetLocalVisible(PlayerControl target, bool visible)
    {
        if (LocalVisible.TryGetValue(target.PlayerId, out var now) && now == visible) return;
        LocalVisible[target.PlayerId] = visible;
        if (!target.inVent) target.Visible = visible;
    }

    void RestoreAll()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var back = new List<(PlayerControl, RoleTypes?, string)>();
        foreach (var p in Main.AllPlayerControls)
        {
            byte id = p.PlayerId;
            if (id == Player.PlayerId || !p.IsAlive() || p.Data == null) continue;
            if (Player.AmOwner)
            {
                p.Visible = !p.inVent;
                continue;
            }
            RoleTypes? role = hidden.TryGetValue(id, out var before) && (!RoleView.TryGetOnScreen(Player, p, out var now) || now == RoleTypes.GuardianAngel) ? before : null;
            if (role.HasValue || petless.Contains(id)) back.Add((p, role, PetOf(p)));
        }
        if (back.Count > 0 && GameStates.IsInGame) SendLook(back);
        petless.Clear();
        hidden.Clear();
        RealPos.Clear();
        StopTimer.Clear();
        LocalVisible.Clear();
    }
    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        redressAt.Clear();
        active = 0;
    }
    public override void Add() => active++;
    static int active;

    [HarmonyLib.HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class InfoSentPatch
    {
        public static void Postfix(NetworkedPlayerInfo __instance, bool __result)
        {
            if (active > 0 && __result) redressAt[__instance.PlayerId] = Time.time + RehideDelay;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Shapeshift))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class ShiftedPatch
    {
        public static void Postfix(PlayerControl __instance, bool animate)
        {
            if (active > 0) redressAt[__instance.PlayerId] = Time.time + (animate ? ShiftDelay : RehideDelay);
        }
    }

    public static void RestoreForGameEnd()
    {
        if (active == 0) return;
        foreach (var pc in Main.AllPlayerControls)
            if (pc.GetRoleClass() is SilentKiller role) role.RestoreAll();
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => RestoreAll();
    public override void AfterMeetingTasks() => hideFrom = Time.time + AfterMeetingDelay;
    public override void OnSpawn(bool initialState = false) => hideFrom = Time.time + AfterMeetingDelay;
    public override void OnStartMeeting() => RestoreAll();
    public override void OnDestroy() => RestoreAll();
}
