using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using HarmonyLib;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼで、能力を持つ鬼 (シェイプシフター・ファントム) のボタンを、隠れる側のエンジニアの字と回数で書き換えさせない。
/// 本編のかくれんぼでは、EngineerRole.Initialize が誰のエンジニアでも (本人かを見ずに) 自分の画面の能力のボタンへ
/// 「隠れる」とベントの残り回数を書く (2026.12.1 の機械語)。本編のかくれんぼの鬼はボタンを使わないので困らないが、
/// 能力を持つ鬼の画面では、隠れる側の配役が届くたびに自分のボタンが「隠れる」と回数に変わり、1 回能力を使い終えるまで残る。
/// そこで開始の配役で、能力を持つ鬼の画面へは隠れる側をクルーとして送る (役職を入れ替える試合では VanillaHnsRoleSwap が同じ送り分けをする)。
/// ホストの画面は本当の役職を持つ必要があるので、手元のエンジニアの初期化の後にボタンを戻す。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsSeekerButton
{
    // 配役の間に選ばれた鬼と、その役職
    private static readonly Dictionary<byte, RoleTypes> seekers = new();
    // 配役の間に止めた隠れる側の役職。鬼が全員決まってから、見る人ごとに送る
    private static readonly List<(PlayerControl hider, RoleTypes role, bool canOverride)> pending = new();

    /// <summary>本編のかくれんぼで能力のボタンを使う役職か (鬼の変身・透明化と、死んだ隠れる側の守護天使)。</summary>
    internal static bool HasAbility(RoleTypes role) => role is RoleTypes.Shapeshifter or RoleTypes.Phantom or RoleTypes.GuardianAngel;

    private static bool IsHns => GameOptionsManager.Instance != null && GameOptionsManager.Instance.currentGameMode == GameModes.HideNSeek;

    /// <summary>役職を配る前に呼ぶ。</summary>
    internal static void Reset()
    {
        seekers.Clear();
        pending.Clear();
    }

    /// <summary>配役の終わりに呼ぶ。止めた隠れる側の役職を、能力を持つ鬼にはクルー、他の人には本当の役職として送る。</summary>
    internal static void Flush()
    {
        try
        {
            foreach (var (hider, role, canOverride) in pending)
            {
                if (hider == null || hider.Data == null) continue;
                foreach (var pc in Players.All)
                {
                    if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.AmOwner) continue;
                    var shown = seekers.TryGetValue(pc.PlayerId, out var seekerRole) && HasAbility(seekerRole) ? RoleTypes.Crewmate : role;
                    int clientId = pc.GetClientId();
                    if (clientId < 0) continue;
                    var writer = AmongUsClient.Instance.StartRpcImmediately(hider.NetId, (byte)RpcCalls.SetRole, Hazel.SendOption.Reliable, clientId);
                    writer.Write((ushort)shown);
                    writer.Write(canOverride);
                    AmongUsClient.Instance.FinishRpcImmediately(writer);
                    // 本編のかくれんぼは生きている時の見え方の表を使わないので、画面の表にだけ書く
                    Modules.RoleView.Note(pc, hider, shown, transient: true);
                }
            }
            if (pending.Count > 0) Logger.Info($"隠れる側 {pending.Count} 人の役職を、能力を持つ鬼にはクルーとして配った", nameof(VanillaHnsSeekerButton));
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsSeekerButton)); }
        finally { pending.Clear(); }
    }

    // 鬼の指名 (VanillaHnsSeekerPick)・鬼の役職の差し替え (VanillaHnsRules) の後、鬼を隠す処理 (VanillaHnsHiddenSeeker) と
    // 役職の入れ替え (VanillaHnsRoleSwap) の前に動かす
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    private static class RpcSetRolePatch
    {
        [HarmonyPriority(Priority.LowerThanNormal)]
        public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType, [HarmonyArgument(1)] bool canOverrideRole, bool __runOriginal)
        {
            // 指名で別の人へ配り直した元の呼び出し
            if (!__runOriginal) return true;
            try
            {
                if (!VanillaHnsRules.Assigning || VanillaHnsRoleSwap.Active || !VanillaHnsRules.SeekerHasAbility) return true;
                if (RoleManager.IsImpostorRole(roleType))
                {
                    seekers[__instance.PlayerId] = roleType;
                    return true;
                }
                // ホストの手元は本編の RpcSetRole と同じく、配役の canOverrideRole のまま CoSetRole で付ける
                __instance.StartCoroutine(__instance.CoSetRole(roleType, canOverrideRole));
                pending.Add((__instance, roleType, canOverrideRole));
                return false;
            }
            catch (Exception ex)
            {
                // 失敗したら本編の配り方に任せる (鬼のボタンの字が変わるだけで、試合は進む)
                Logger.Exception(ex, nameof(VanillaHnsSeekerButton));
                return true;
            }
        }
    }

    // ホストの手元: 他の人のエンジニアを付けた後、能力を持つ自分のボタンを自分の役職の物へ戻す
    [HarmonyPatch(typeof(EngineerRole), nameof(EngineerRole.Initialize))]
    private static class EngineerInitializePatch
    {
        public static void Postfix([HarmonyArgument(0)] PlayerControl player)
        {
            try
            {
                if (!player || player.AmOwner || !IsHns) return;
                var me = PlayerControl.LocalPlayer;
                var role = me ? me.Data?.Role : null;
                if (role == null || !HasAbility(role.Role) || !role.Ability || !HudManager.InstanceExists) return;
                // 能力を使っている間のボタン (戻す・現れる) はそのままにする
                if (role.TryCast<PhantomRole>() is { } phantom && (phantom.IsInvisible || phantom.IsFading)) return;
                if (me.shapeshifting || me.CurrentOutfitType == PlayerOutfitType.Shapeshifted) return;
                HudManager.Instance.AbilityButton.SetFromSettings(role.Ability);
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsSeekerButton)); }
        }
    }
}
