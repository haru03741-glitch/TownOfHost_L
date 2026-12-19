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

/// <summary>
/// サイレントキラー。ほかの人の姿が見えず、キルもできないインポスター。
/// 決めた秒数止まっている人 (とベントの中の人) だけが見え、キルできる。
/// 動いている人は、本人の画面だけで守護天使にして隠す (動き出しと止まった時にだけ役職を送る)。
/// 位置は本物のままなので、隠れている間のベント・はしご・キル (死体の位置) もそのまま正しく映る。
/// 本編は幽霊のペットを毎フレーム見せるので、隠す人のペットは本人の画面から外し、見せる時に付け直す。
/// 会議の前に全員を生きている時の見え方へ戻す。
/// </summary>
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
    // サイレントキラーの画面でペットを外したままの人
    readonly HashSet<byte> petless = new();
    // ペットを書き換えた人の、最後に送った通し番号 (受け手は手元より新しい番号しか受け付けない)
    readonly Dictionary<byte, byte> petSequence = new();
    // その人の見え方を送り直す時刻。PlayerInfo が届くと客の手元で生存に戻って見え、変身するとペットも着せ直されるので、
    // 隠している人は守護天使とペットなしを送り直す
    static readonly Dictionary<byte, float> redressAt = new();
    // 送り直しを済ませた時刻
    readonly Dictionary<byte, float> redressed = new();
    // 変身の演出が終わって着せ直されるまで
    const float ShiftDelay = 1.5f;
    const float RehideDelay = 0.1f;
    int hideOffset;
    float hideFrom;
    // 1 人宛てに続けて送る役職の本数を抑える
    const float SendsPerSecond = 8f;
    float tokens = SendsPerSecond;
    // 会議明けは、役職の配り直しが済んでから隠し始める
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

        // 1 周で送り切れない人数の時に、後ろの人だけ隠れないことがないよう、始める人をずらす
        var all = System.Linq.Enumerable.ToArray(Main.AllPlayerControls);
        hideOffset++;
        for (int k = 0; k < all.Length; k++)
        {
            var p = all[(k + hideOffset) % all.Length];
            if (p.PlayerId == player.PlayerId) continue;
            byte id = p.PlayerId;
            if (!p.IsAlive() || p.Data == null || p.Data.Disconnected || TempGhost.IsGhost(p))
            {
                // 死ねば本編の幽霊になるので戻さない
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

            // ホストがサイレントキラーの時は、手元で見せ隠しする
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
                // 見えている人は、ペットを書き換えたことがある時だけ今のペットにそろえる
                if (isHidden) SendLook(new() { (p, RoleTypes.GuardianAngel, "") });
                else if (petSequence.ContainsKey(id)) SendLook(new() { (p, null, PetOf(p)) });
            }
            // ほかの処理が見せた人に、外したペットを付け直す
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

    // 変身中は、変身した見た目のペット
    static string PetOf(PlayerControl target)
        => (target.CurrentOutfitType == PlayerOutfitType.Shapeshifted ? target.CurrentOutfit : target.Data.DefaultOutfit)?.PetId ?? "";

    /// <summary>サイレントキラー本人の画面の役職とペットを、1 つのパケットで送る (役職が null の人はペットだけ)</summary>
    void SendLook(List<(PlayerControl target, RoleTypes? role, string pet)> looks)
    {
        int clientId = Player.GetClientId();
        if (clientId < 0) return;
        bool petOnly = GameEndChecker.BlocksRoleSend;
        // 懐中電灯の点け直しの最中は、終わってから送る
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
        // PlayerInfo が届くと受け手の番号は本物に戻るので、本物と最後に送った番号のどちらから見ても新しい番号を使う
        // (差が 127 までなら新しいと見なされる)。離れすぎたら 3 回に分けて一周させ、本物の近くへ戻す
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
        // ベントの中の姿は本編に任せる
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
        // 大勢を一度に戻すので、1 つのパケットに束ねる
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
    // この役職がいない試合では、送り出しごとの記録をしない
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

    /// <summary>試合の終わりの送信の前に、隠している人を戻す (結果の画面にペットが出るように)</summary>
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
