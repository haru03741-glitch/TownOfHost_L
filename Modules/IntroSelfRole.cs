using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 基底がインポスターのクルーとマッドメイト (シェリフなど) のイントロを、MOD なしのクライアントの画面でもクルーにする (ホストのみ)。
///
/// 本編のイントロが自分の役職を読むのは、並べる人を選ぶ時 (IntroCutscene.CoBegin)・陣営の画面 (ShowTeam)・
/// 役職の画面の頭 (ShowRole) だけで、出した後は読み直さない。そこで役職の画面が出終わるまで本人の画面をクルーメイトにしておき、
/// イントロの終わりに本当の基底を送る。
///
/// 本当の基底を送ると、客の手元で役職が作り直され、能力のクールが 0 になる。
/// 初回のクールの直しは、必ずこの送りの後に掛ける。
/// </summary>
public static class IntroSelfRole
{
    // 役職を送ってから客の役職の画面が終わるまでが約 8.5 秒。ホストが GM の時はホストのイントロが先に終わるので、ここまで待つ
    private const float MinHold = 9f;
    // ホストのイントロの終わりが来なかった時に送る秒数
    private const float Cap = 15f;

    private static readonly HashSet<byte> pending = new();
    // pending のうち、本人の画面をクルーメイトにして始めた人
    private static readonly HashSet<byte> crew = new();
    // 本当の基底を送った後のクールの直しまで、ここで済ませた人
    private static readonly HashSet<byte> cooled = new();
    private static float startedAt;

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
        crew.Clear();
        cooled.Clear();
        startedAt = 0f;
    }

    /// <summary>
    /// 本編の見え方ではインポスターだが、イントロはクルーにする人。
    /// 基底がエンジニアなどの人は、今の基底のままでクルーのイントロになるので入れない
    /// </summary>
    public static bool AppliesTo(PlayerControl pc)
    {
        var role = pc.GetCustomRole();
        return role.GetRoleInfo()?.IsDesyncImpostor == true && (role.IsCrewmate() || role.IsMadmate())
            && RoleView.IsKillerRole(RoleView.SelfRole(pc));
    }

    public static bool IsPending(PlayerControl pc) => pc != null && pending.Contains(pc.PlayerId);

    /// <summary>初回のクールの直しを、イントロの終わりの全員分とは別に掛ける (掛けた) 人か</summary>
    public static bool HasOwnCooldowns(PlayerControl pc) => pc != null && (pending.Contains(pc.PlayerId) || cooled.Contains(pc.PlayerId));

    /// <summary>まだ本当の基底を送っていない人のうち、イントロをクルーメイトで見せている人か</summary>
    public static bool ShowsCrew(PlayerControl pc) => IsPending(pc) && crew.Contains(pc.PlayerId);

    /// <summary>イントロは普段どおりに見せ、その後の 3 枚目 (IntroRolePage) の終わりまで本当の基底を待たせる。出せない人なら何もしない</summary>
    public static void HoldForPage(PlayerControl pc)
    {
        if (!IntroRolePage.ForEveryone || !IntroRolePage.Plan(pc, keepsRole: true)) return;
        // startedAt は、クルーメイトで始めた人 (Begin) の時計なので触らない
        pending.Add(pc.PlayerId);
    }

    /// <summary>本人の画面をクルーメイトにして、イントロの終わりまで置く</summary>
    public static void Begin(PlayerControl pc)
    {
        if (crew.Count == 0)
        {
            startedAt = Time.realtimeSinceStartup;
            float mark = startedAt;
            _ = new LateTask(() =>
            {
                // 次の試合の分には触らない
                if (startedAt == mark) ReleaseAll(false);
            }, Cap, "IntroSelfRole.Cap");
        }
        pending.Add(pc.PlayerId);
        crew.Add(pc.PlayerId);
        // 一時の見え方。会議明けの配り直しなどが本当の基底として覚えないようにする
        pc.RpcSetRoleDesync(RoleTypes.Crewmate, pc.GetClientId(), transient: true);
        IntroRolePage.Plan(pc, keepsRole: false);
    }

    /// <summary>ホストのイントロが終わった</summary>
    public static void OnHostIntroEnd()
    {
        if (pending.Count == 0) return;
        float wait = startedAt + MinHold - Time.realtimeSinceStartup;
        if (wait <= 0f)
        {
            // 初回のクールの直しは、この後でホストが全員にまとめて掛ける
            ReleaseAll(true);
            return;
        }
        float mark = startedAt;
        _ = new LateTask(() =>
        {
            if (startedAt == mark) ReleaseAll(false);
        }, wait, "IntroSelfRole.Release");
    }

    /// <summary>まだの人へ本当の基底を送る。cooldownsFollow: 初回のクールの直しがこの後に全員へ掛かる</summary>
    /// <param name="withPages">3 枚目 (IntroRolePage) を予定している人にも、待たずに送る</param>
    public static void ReleaseAll(bool cooldownsFollow, bool withPages = false)
    {
        if (pending.Count == 0) return;
        var ids = new List<byte>();
        foreach (var id in pending)
            if (withPages || !IntroRolePage.IsPlanned(id)) ids.Add(id);
        foreach (var id in ids) pending.Remove(id);
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        foreach (var id in ids)
        {
            // 1 人分の失敗で残りの人への送りを止めない
            try { Release(id, cooldownsFollow); }
            catch (Exception ex) { Logger.Exception(ex, nameof(IntroSelfRole)); }
        }
    }

    /// <summary>3 枚目 (IntroRolePage) が終わった人へ本当の基底を送る</summary>
    public static void ReleaseOne(byte playerId)
    {
        if (!pending.Remove(playerId)) return;
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        try { Release(playerId, false); }
        catch (Exception ex) { Logger.Exception(ex, nameof(IntroSelfRole)); }
    }

    private static void Release(byte playerId, bool cooldownsFollow)
    {
        var pc = Utils.GetPlayerById(playerId);
        // 死んだ人は幽霊の役職のままにする。役職が替わった人も今の役職の基底にする
        // 試合の終わりの勝敗用の役職を送った後は、上書きしない
        if (pc == null || !pc.IsAlive() || pc.GetClientId() < 0 || GameEndChecker.BlocksRoleSend)
        {
            IntroRolePage.Cancel(playerId);
            return;
        }
        // 客は役職を作る時 (RoleBehaviour.Initialize) に初回のキルクール (10 秒) を入れるが、PlayerControl.SetKillTimer は
        // 差し替わる前の Data.Role がキルを持たないと何もしない。クルーメイトから 1 回で替えるとクール 0 でキルできるので、2 回送る
        var role = RoleView.SelfRole(pc);
        if (!IntroRolePage.End(pc, role))
        {
            pc.RpcSetRoleDesync(role, pc.GetClientId());
            pc.RpcSetRoleDesync(role, pc.GetClientId());
        }
        if (cooldownsFollow) return;

        TaskTurnChat.Reopen(pc);

        cooled.Add(playerId);
        // エアシップで湧く前の人のクールは、湧いた時に直る
        if (GameMap.IsAirship && PlayerState.GetByPlayerId(pc.PlayerId)?.HasSpawned != true) return;
        pc.RpcResetAbilityCooldown(channel: ExtendedPlayerControl.IntroCooldownChannel);
        if (!Options.FixFirstKillCooldown.GetBool()) return;
        _ = new LateTask(() =>
        {
            if (pc == null || !GameStates.IsInTask || !pc.IsAlive()) return;
            pc.SetKillCooldown(Main.AllPlayerKillCooldown[pc.PlayerId] - 2f, channel: ExtendedPlayerControl.IntroCooldownChannel);
        }, 2f, "IntroSelfRole.KillCooldown");
    }
}
