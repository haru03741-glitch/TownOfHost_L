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
    private static float startedAt;

    [GameModuleInitializer]
    public static void Init()
    {
        pending.Clear();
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

    /// <summary>本人の画面をクルーメイトにして、イントロの終わりまで置く</summary>
    public static void Begin(PlayerControl pc)
    {
        if (pending.Count == 0)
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
        // 一時の見え方。会議明けの配り直しなどが本当の基底として覚えないようにする
        pc.RpcSetRoleDesync(RoleTypes.Crewmate, pc.GetClientId(), transient: true);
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
    public static void ReleaseAll(bool cooldownsFollow)
    {
        if (pending.Count == 0) return;
        var ids = new List<byte>(pending);
        pending.Clear();
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
        foreach (var id in ids)
        {
            // 1 人分の失敗で残りの人への送りを止めない
            try { Release(Utils.GetPlayerById(id), cooldownsFollow); }
            catch (Exception ex) { Logger.Exception(ex, nameof(IntroSelfRole)); }
        }
    }

    private static void Release(PlayerControl pc, bool cooldownsFollow)
    {
        // 死んだ人は幽霊の役職のままにする。役職が替わった人も今の役職の基底にする
        if (pc == null || !pc.IsAlive() || pc.GetClientId() < 0) return;
        // 客は役職を作る時 (RoleBehaviour.Initialize) に初回のキルクール (10 秒) を入れるが、PlayerControl.SetKillTimer は
        // 差し替わる前の Data.Role がキルを持たないと何もしない。クルーメイトから 1 回で替えるとクール 0 でキルできるので、2 回送る
        var role = RoleView.SelfRole(pc);
        pc.RpcSetRoleDesync(role, pc.GetClientId());
        pc.RpcSetRoleDesync(role, pc.GetClientId());
        if (cooldownsFollow) return;

        // エアシップで湧く前の人のクールは、湧いた時に直る
        if (GameMap.IsAirship && PlayerState.GetByPlayerId(pc.PlayerId)?.HasSpawned != true) return;
        pc.RpcResetAbilityCooldown();
        if (!Options.FixFirstKillCooldown.GetBool()) return;
        _ = new LateTask(() =>
        {
            if (pc == null || !GameStates.IsInTask || !pc.IsAlive()) return;
            pc.SetKillCooldown(Main.AllPlayerKillCooldown[pc.PlayerId] - 2f);
        }, 2f, "IntroSelfRole.KillCooldown");
    }
}
